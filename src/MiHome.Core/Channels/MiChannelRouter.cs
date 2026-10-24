using System.Net.Sockets;
using MiHome.Cloud.Models;
using MiHome.Local;

namespace MiHome.Channels;

/// <summary>
/// 通道路由器：为每台设备挑选可用通道，失败时自动降级。
/// </summary>
/// <remarks>
/// 通道按 <see cref="ChannelKind"/> 的数值升序排列，即中枢网关 → 局域网 miIO → 云 MQTT → 云 HTTP。
/// 某条通道对某台设备失败后进入 <see cref="FailoverCooldown"/> 冷却期，期间优先用其它通道；
/// 若全部通道都在冷却，仍会按顺序重试，避免设备永久不可用。
/// </remarks>
public sealed class MiChannelRouter
{
    private readonly List<IDeviceChannel> _channels = new();
    private readonly List<IDeviceEventSource> _eventSources = new();
    private readonly Dictionary<(string Did, ChannelKind Kind), DateTimeOffset> _cooldown = new();
    private readonly Dictionary<string, ChannelKind> _pinned = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ChannelKind> _lastUsed = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <summary>通道失败后的冷却时长，默认 60 秒。</summary>
    public TimeSpan FailoverCooldown { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>调试日志回调。</summary>
    public Action<string>? Log { get; set; }

    /// <summary>已注册的通道（按优先级排列）。</summary>
    public IReadOnlyList<IDeviceChannel> Channels
    {
        get
        {
            lock (_gate)
            {
                return _channels.ToArray();
            }
        }
    }

    /// <summary>注册通道，返回自身以便链式调用。</summary>
    public MiChannelRouter Add(IDeviceChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);

        lock (_gate)
        {
            if (_channels.Any(c => c.Kind == channel.Kind))
            {
                throw new ArgumentException($"通道 {channel.Kind} 已注册", nameof(channel));
            }

            _channels.Add(channel);
            _channels.Sort((a, b) => a.Kind.CompareTo(b.Kind));
        }

        return this;
    }

    /// <summary>已注册的事件源（按优先级排列）。</summary>
    public IReadOnlyList<IDeviceEventSource> EventSources
    {
        get
        {
            lock (_gate)
            {
                return _eventSources.ToArray();
            }
        }
    }

    /// <summary>
    /// 注册事件源（云 MQTT、中枢网关等只推送不承载读写的通道）。
    /// 与 <see cref="Add"/> 互不影响，同一种 <see cref="ChannelKind"/> 只能有一个事件源。
    /// </summary>
    public MiChannelRouter AddEventSource(IDeviceEventSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        lock (_gate)
        {
            if (_eventSources.Any(s => s.Kind == source.Kind))
            {
                throw new ArgumentException($"事件源 {source.Kind} 已注册", nameof(source));
            }

            _eventSources.Add(source);
            _eventSources.Sort((a, b) => a.Kind.CompareTo(b.Kind));
        }

        return this;
    }

    /// <summary>把设备固定到某条通道（该通道不可用时仍会降级）。</summary>
    public MiChannelRouter Pin(string did, ChannelKind kind)
    {
        ArgumentNullException.ThrowIfNull(did);

        lock (_gate)
        {
            _pinned[did] = kind;
        }

        return this;
    }

    /// <summary>取消固定。</summary>
    public bool Unpin(string did)
    {
        lock (_gate)
        {
            return _pinned.Remove(did);
        }
    }

    /// <summary>最近一次成功使用的通道。</summary>
    public ChannelKind? LastChannel(string did)
    {
        lock (_gate)
        {
            return _lastUsed.TryGetValue(did, out var kind) ? kind : null;
        }
    }

    /// <summary>当前可服务该设备的通道（已排除冷却中的通道；全部冷却时返回全部）。</summary>
    public IReadOnlyList<IDeviceChannel> AvailableChannels(string did)
    {
        lock (_gate)
        {
            return Candidates(did, DateTimeOffset.UtcNow);
        }
    }

    /// <summary>清空失败冷却记录（<paramref name="did"/> 为 <c>null</c> 时清空全部）。</summary>
    public void Reset(string? did = null)
    {
        lock (_gate)
        {
            if (did is null)
            {
                _cooldown.Clear();
                _lastUsed.Clear();
                return;
            }

            foreach (var key in _cooldown.Keys.Where(k => k.Did == did).ToList())
            {
                _cooldown.Remove(key);
            }

            _lastUsed.Remove(did);
        }
    }

    /// <summary>读取属性：按 did 分组选通道，结果按请求顺序返回。</summary>
    public async Task<List<PropertyResult>> GetPropertiesAsync(
        IReadOnlyList<PropertyRequest> requests,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        if (requests.Count == 0)
        {
            return new List<PropertyResult>();
        }

        var collected = new List<PropertyResult>(requests.Count);
        foreach (var group in requests.GroupBy(r => r.Did, StringComparer.Ordinal))
        {
            var batch = group.ToList();
            var results = await ExecuteAsync(
                    group.Key,
                    channel => channel.GetPropertiesAsync(batch, cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
            collected.AddRange(results);
        }

        var ordered = new List<PropertyResult>(requests.Count);
        foreach (var request in requests)
        {
            var match = collected.FirstOrDefault(r =>
                string.Equals(r.Did ?? request.Did, request.Did, StringComparison.Ordinal)
                && r.Siid == request.Siid
                && r.Piid == request.Piid);
            if (match is not null)
            {
                ordered.Add(match);
            }
        }

        return ordered;
    }

    /// <summary>写入属性：按 did 分组选通道。</summary>
    public async Task<List<ActionResult>> SetPropertiesAsync(
        IReadOnlyList<PropertyWrite> writes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writes);
        if (writes.Count == 0)
        {
            return new List<ActionResult>();
        }

        var collected = new List<ActionResult>(writes.Count);
        foreach (var group in writes.GroupBy(w => w.Did, StringComparer.Ordinal))
        {
            var batch = group.ToList();
            var results = await ExecuteAsync(
                    group.Key,
                    channel => channel.SetPropertiesAsync(batch, cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
            collected.AddRange(results);
        }

        return collected;
    }

    /// <summary>执行动作。</summary>
    public Task<ActionResult> RunActionAsync(
        string did,
        int siid,
        int aiid,
        IReadOnlyList<object?>? arguments = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync(
            did,
            channel => channel.RunActionAsync(did, siid, aiid, arguments, cancellationToken),
            cancellationToken);

    /// <summary>取该设备的推送事件流（没有支持推送的通道时为 <c>null</c>）。</summary>
    public IObservable<DeviceEvent>? Events(string did)
    {
        lock (_gate)
        {
            var source = _eventSources.FirstOrDefault(s => s.Supports(did));
            if (source is not null)
            {
                return source.Events;
            }

            return _channels.FirstOrDefault(c => c.CanHandle(did) && c.Events is not null)?.Events;
        }
    }

    /// <summary>
    /// 取该设备的事件流，并确保事件源已开始订阅（幂等）。
    /// 没有可用事件源时返回 <c>null</c>。
    /// </summary>
    public async Task<IObservable<DeviceEvent>?> EventsAsync(
        string did,
        CancellationToken cancellationToken = default)
    {
        IDeviceEventSource? source;
        lock (_gate)
        {
            source = _eventSources.FirstOrDefault(s => s.Supports(did));
        }

        if (source is null)
        {
            return Events(did);
        }

        await source.SubscribeAsync(did, cancellationToken).ConfigureAwait(false);
        return source.Events;
    }

    private async Task<T> ExecuteAsync<T>(
        string did,
        Func<IDeviceChannel, Task<T>> action,
        CancellationToken cancellationToken)
    {
        var candidates = AvailableChannels(did);
        if (candidates.Count == 0)
        {
            throw new ChannelUnavailableException(ChannelKind.CloudHttp, $"设备 {did} 没有可用通道");
        }

        Exception? lastError = null;
        foreach (var channel in candidates)
        {
            try
            {
                var result = await action(channel).ConfigureAwait(false);
                RecordSuccess(did, channel.Kind);
                return result;
            }
            catch (Exception ex) when (IsFailoverError(ex, cancellationToken))
            {
                lastError = ex;
                RecordFailure(did, channel.Kind);
                Log?.Invoke($"{did} | {channel.Name} 不可用，切换下一通道：{ex.Message}");
            }
        }

        throw new ChannelUnavailableException(candidates[0].Kind, $"设备 {did} 的所有通道均不可用：{lastError?.Message}", lastError);
    }

    private IReadOnlyList<IDeviceChannel> Candidates(string did, DateTimeOffset now)
    {
        var ordered = _channels
            .OrderBy(c => _pinned.TryGetValue(did, out var pinned) && c.Kind == pinned ? 0 : 1)
            .ThenBy(c => c.Kind)
            .Where(c => c.CanHandle(did))
            .ToList();

        var alive = ordered
            .Where(c => !_cooldown.TryGetValue((did, c.Kind), out var until) || until <= now)
            .ToList();

        return alive.Count > 0 ? alive : ordered;
    }

    private void RecordSuccess(string did, ChannelKind kind)
    {
        lock (_gate)
        {
            _cooldown.Remove((did, kind));
            _lastUsed[did] = kind;
        }
    }

    private void RecordFailure(string did, ChannelKind kind)
    {
        lock (_gate)
        {
            _cooldown[(did, kind)] = DateTimeOffset.UtcNow + FailoverCooldown;
            if (_lastUsed.TryGetValue(did, out var last) && last == kind)
            {
                _lastUsed.Remove(did);
            }
        }
    }

    /// <summary>哪些异常应触发切换通道：只有「这条通道走不通」，业务错误（如属性不支持）不切换。</summary>
    internal static bool IsFailoverError(Exception exception, CancellationToken cancellationToken)
        => exception switch
        {
            ChannelUnavailableException => true,
            MiioException { IsOffline: true } => true,
            HttpRequestException => true,
            SocketException => true,
            IOException => true,
            OperationCanceledException => !cancellationToken.IsCancellationRequested,
            _ => false,
        };
}
