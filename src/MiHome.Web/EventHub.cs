using System.Threading.Channels;
using MiHome.Channels;

namespace MiHome.Web;

/// <summary>
/// 进程内事件总线：接收各通道推送的设备事件，广播给 SSE 订阅者，并保留最近若干条供页面首次加载。
/// </summary>
public sealed class EventHub
{
    private const int RecentLimit = 500;

    private readonly LinkedList<EventDto> _recent = new();
    private readonly List<Subscriber> _subscribers = new();
    private readonly object _gate = new();
    private long _sequence;

    /// <summary>设备名称解析器（did → 展示名）。</summary>
    public Func<string, string?>? DeviceNameResolver { get; set; }

    /// <summary>属性名称解析器（did, siid, piid → 属性名 + 标签）。</summary>
    public Func<string, int, int, (string? Name, string? Label)>? PropertyResolver { get; set; }

    /// <summary>发布一条设备事件。</summary>
    public EventDto Publish(DeviceEvent e)
    {
        var (property, label) = e.Kind == DeviceEventKind.PropertyChanged
            ? PropertyResolver?.Invoke(e.Did, e.Siid, e.Piid) ?? (null, null)
            : (null, null);

        var dto = new EventDto(
            Interlocked.Increment(ref _sequence),
            e.Did,
            DeviceNameResolver?.Invoke(e.Did),
            e.Kind.ToString(),
            e.Siid,
            e.Piid,
            property,
            label,
            e.Value,
            e.Arguments,
            e.Timestamp,
            null);

        return Append(dto);
    }

    /// <summary>发布一条平台自身的消息（规则执行等）。</summary>
    public EventDto PublishNotice(string kind, string message, string? did = null)
    {
        var dto = new EventDto(
            Interlocked.Increment(ref _sequence),
            did ?? string.Empty,
            did is null ? null : DeviceNameResolver?.Invoke(did),
            kind,
            0,
            0,
            null,
            null,
            null,
            null,
            DateTimeOffset.Now,
            message);

        return Append(dto);
    }

    /// <summary>最近事件（按时间正序）。</summary>
    public IReadOnlyList<EventDto> Recent(int limit = 50)
    {
        lock (_gate)
        {
            var take = Math.Clamp(limit, 1, RecentLimit);
            return _recent.Skip(Math.Max(0, _recent.Count - take)).ToArray();
        }
    }

    /// <summary>订阅事件流；释放返回值即取消订阅。</summary>
    public IDisposable Subscribe(Func<EventDto, CancellationToken, Task> onNext)
    {
        var subscriber = new Subscriber(onNext);
        lock (_gate)
        {
            _subscribers.Add(subscriber);
        }

        return new Subscription(this, subscriber);
    }

    private EventDto Append(EventDto dto)
    {
        Subscriber[] targets;
        lock (_gate)
        {
            _recent.AddLast(dto);
            while (_recent.Count > RecentLimit)
            {
                _recent.RemoveFirst();
            }

            targets = _subscribers.ToArray();
        }

        foreach (var subscriber in targets)
        {
            subscriber.Channel.Writer.TryWrite(dto);
        }

        return dto;
    }

    private void Remove(Subscriber subscriber)
    {
        lock (_gate)
        {
            _subscribers.Remove(subscriber);
        }

        subscriber.Channel.Writer.TryComplete();
    }

    private sealed class Subscriber
    {
        public Subscriber(Func<EventDto, CancellationToken, Task> onNext)
        {
            Channel = System.Threading.Channels.Channel.CreateBounded<EventDto>(
                new BoundedChannelOptions(256)
                {
                    FullMode = BoundedChannelFullMode.DropOldest,
                    SingleReader = true,
                });
            _ = Task.Run(async () =>
            {
                await foreach (var item in Channel.Reader.ReadAllAsync())
                {
                    try
                    {
                        await onNext(item, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch
                    {
                        // 单个订阅者异常不应影响其它订阅者
                    }
                }
            });
        }

        public Channel<EventDto> Channel { get; }
    }

    private sealed class Subscription : IDisposable
    {
        private readonly EventHub _hub;
        private Subscriber? _subscriber;

        public Subscription(EventHub hub, Subscriber subscriber)
        {
            _hub = hub;
            _subscriber = subscriber;
        }

        public void Dispose()
        {
            var subscriber = Interlocked.Exchange(ref _subscriber, null);
            if (subscriber is not null)
            {
                _hub.Remove(subscriber);
            }
        }
    }
}
