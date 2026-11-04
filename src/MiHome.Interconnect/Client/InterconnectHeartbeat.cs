namespace MiHome.Interconnect.Client;

/// <summary>互联链路健康度。</summary>
public enum LinkHealth
{
    /// <summary>还没探过。</summary>
    Unknown,

    /// <summary>最近一次心跳成功。</summary>
    Healthy,

    /// <summary>有失败但还没到阈值（抖动）。</summary>
    Degraded,

    /// <summary>连续失败达到阈值：链路已死，需要重连。</summary>
    Lost,
}

/// <summary>一次心跳快照（不可变，便于直接绑界面）。</summary>
public sealed record LinkHealthSnapshot(
    LinkHealth Health,
    int ConsecutiveFailures,
    DateTimeOffset? LastSuccessAt,
    string? LastError)
{
    public static LinkHealthSnapshot Unknown { get; } = new(LinkHealth.Unknown, 0, null, null);

    public bool IsHealthy => Health == LinkHealth.Healthy;

    public bool IsLost => Health == LinkHealth.Lost;

    public string StatusText => Health switch
    {
        LinkHealth.Healthy => "链路正常",
        LinkHealth.Degraded => $"链路抖动（连续 {ConsecutiveFailures} 次心跳失败）",
        LinkHealth.Lost => "链路无响应，需要重新连接",
        _ => "链路状态未知",
    };
}

/// <summary>
/// 用 <c>interconnect.ping</c> 做链路探活。
/// <para>
/// 为什么需要：管道连着的宿主可能"人还在、链路已死"（对端崩溃、被单实例挤掉、网络模块挂了），
/// 此时 RPC 调用只会各自超时，日志里就是一堆零散的 timeout，看不出是"链路整体失效"。
/// 有了心跳就能一次性判定，并把原因收敛到一处。
/// </para>
/// </summary>
public sealed class InterconnectHeartbeat : IAsyncDisposable
{
    private readonly Func<CancellationToken, Task> _probe;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _probeTimeout;
    private readonly int _failureThreshold;
    private readonly object _gate = new();

    private CancellationTokenSource? _cts;
    private Task? _loop;
    private LinkHealthSnapshot _state = LinkHealthSnapshot.Unknown;

    public InterconnectHeartbeat(
        Func<CancellationToken, Task> probe,
        TimeSpan? interval = null,
        TimeSpan? probeTimeout = null,
        int failureThreshold = 3)
    {
        _probe = probe;
        _interval = interval ?? TimeSpan.FromSeconds(15);
        _probeTimeout = probeTimeout ?? TimeSpan.FromSeconds(5);
        _failureThreshold = Math.Max(1, failureThreshold);
    }

    /// <summary>当前快照。</summary>
    public LinkHealthSnapshot State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <summary>状态变化（只在真正变化时触发）。</summary>
    public event Action<LinkHealthSnapshot>? Changed;

    public void Start()
    {
        if (_loop is not null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        _loop = LoopAsync(_cts.Token);
    }

    public async Task StopAsync()
    {
        var cts = _cts;
        var loop = _loop;
        _cts = null;
        _loop = null;
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
            if (loop is not null)
            {
                await loop.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // 停止时取消属正常。
        }
        finally
        {
            cts.Dispose();
        }
    }

    /// <summary>探一次（测试可直接调用；循环里也走它）。</summary>
    public async Task ProbeOnceAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_probeTimeout);
            await _probe(timeout.Token).ConfigureAwait(false);
            Publish(success: true, error: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Publish(success: false, error: ex.Message);
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        // 先立刻探一次，界面不用等一个周期才从「未知」变实际状态。
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await ProbeOnceAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                await Task.Delay(_interval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void Publish(bool success, string? error)
    {
        LinkHealthSnapshot next;
        var changed = false;

        lock (_gate)
        {
            var previous = _state;
            if (success)
            {
                next = new LinkHealthSnapshot(
                    LinkHealth.Healthy,
                    0,
                    DateTimeOffset.Now,
                    null);
            }
            else
            {
                var failures = previous.ConsecutiveFailures + 1;
                next = new LinkHealthSnapshot(
                    failures >= _failureThreshold ? LinkHealth.Lost : LinkHealth.Degraded,
                    failures,
                    previous.LastSuccessAt,
                    error);
            }

            changed = next.Health != previous.Health || next.ConsecutiveFailures != previous.ConsecutiveFailures;
            _state = next;
        }

        if (changed)
        {
            Changed?.Invoke(next);
        }
    }
}
