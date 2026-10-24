namespace MiHome.Channels;

/// <summary>
/// 线程安全的推送流：手写的最小 <see cref="IObservable{T}"/> 实现，避免引入 System.Reactive。
/// </summary>
/// <remarks>
/// 单个订阅者抛异常不会影响其他订阅者，也不会中断推送循环；异常通过 <see cref="ObserverError"/> 回调上报。
/// </remarks>
public sealed class EventStream<T> : IObservable<T>
{
    private readonly List<IObserver<T>> _observers = new();
    private readonly object _gate = new();
    private bool _completed;

    /// <summary>订阅者抛出的异常（默认忽略）。</summary>
    public Action<Exception>? ObserverError { get; set; }

    /// <summary>当前订阅者数量。</summary>
    public int ObserverCount
    {
        get
        {
            lock (_gate)
            {
                return _observers.Count;
            }
        }
    }

    /// <inheritdoc />
    public IDisposable Subscribe(IObserver<T> observer)
    {
        ArgumentNullException.ThrowIfNull(observer);

        lock (_gate)
        {
            if (_completed)
            {
                observer.OnCompleted();
                return EmptySubscription.Instance;
            }

            _observers.Add(observer);
        }

        return new Subscription(this, observer);
    }

    /// <summary>推送一条消息。</summary>
    public void Publish(T value)
    {
        IObserver<T>[] snapshot;
        lock (_gate)
        {
            if (_completed)
            {
                return;
            }

            snapshot = _observers.ToArray();
        }

        foreach (var observer in snapshot)
        {
            try
            {
                observer.OnNext(value);
            }
            catch (Exception ex)
            {
                ObserverError?.Invoke(ex);
            }
        }
    }

    /// <summary>结束推送。</summary>
    public void Complete()
    {
        IObserver<T>[] snapshot;
        lock (_gate)
        {
            if (_completed)
            {
                return;
            }

            _completed = true;
            snapshot = _observers.ToArray();
            _observers.Clear();
        }

        foreach (var observer in snapshot)
        {
            observer.OnCompleted();
        }
    }

    /// <summary>以异常结束推送。</summary>
    public void Fail(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);

        IObserver<T>[] snapshot;
        lock (_gate)
        {
            if (_completed)
            {
                return;
            }

            _completed = true;
            snapshot = _observers.ToArray();
            _observers.Clear();
        }

        foreach (var observer in snapshot)
        {
            observer.OnError(error);
        }
    }

    private bool Remove(IObserver<T> observer)
    {
        lock (_gate)
        {
            return _observers.Remove(observer);
        }
    }

    private sealed class Subscription : IDisposable
    {
        private EventStream<T>? _stream;
        private IObserver<T>? _observer;

        public Subscription(EventStream<T> stream, IObserver<T> observer)
        {
            _stream = stream;
            _observer = observer;
        }

        public void Dispose()
        {
            var stream = Interlocked.Exchange(ref _stream, null);
            var observer = Interlocked.Exchange(ref _observer, null);
            if (stream is not null && observer is not null)
            {
                stream.Remove(observer);
            }
        }
    }

    private sealed class EmptySubscription : IDisposable
    {
        public static readonly EmptySubscription Instance = new();

        public void Dispose()
        {
        }
    }
}

/// <summary>
/// 观察者代理：把回调包装成 <see cref="IObserver{T}"/>，便于用 lambda 订阅。
/// </summary>
public sealed class CallbackObserver<T> : IObserver<T>
{
    private readonly Action<T> _onNext;
    private readonly Action<Exception>? _onError;
    private readonly Action? _onCompleted;

    public CallbackObserver(Action<T> onNext, Action<Exception>? onError = null, Action? onCompleted = null)
    {
        _onNext = onNext ?? throw new ArgumentNullException(nameof(onNext));
        _onError = onError;
        _onCompleted = onCompleted;
    }

    /// <inheritdoc />
    public void OnNext(T value) => _onNext(value);

    /// <inheritdoc />
    public void OnError(Exception error) => _onError?.Invoke(error);

    /// <inheritdoc />
    public void OnCompleted() => _onCompleted?.Invoke();
}

/// <summary>
/// 事件源：只负责推送，不参与控制指令的通道选路（控制仍走 <see cref="IDeviceChannel"/>）。
/// </summary>
/// <remarks>
/// 这样拆分是因为云 MQTT 只能订阅，不能承载 <c>get/set/action</c> 的请求-响应；
/// 若把它也做成 <see cref="IDeviceChannel"/>，路由会在每次读写时先试它一次再降级，纯属浪费。
/// </remarks>
public interface IDeviceEventSource
{
    /// <summary>对应的通道类型。</summary>
    ChannelKind Kind { get; }

    /// <summary>名称（用于日志）。</summary>
    string Name { get; }

    /// <summary>事件流。</summary>
    IObservable<DeviceEvent> Events { get; }

    /// <summary>是否服务该设备。</summary>
    bool Supports(string did);

    /// <summary>开始订阅该设备的事件（幂等）。</summary>
    Task SubscribeAsync(string did, CancellationToken cancellationToken = default);
}
