namespace MiHome.Interconnect.Hosting;

/// <summary>账号状态来源。</summary>
public enum MiAccountSource
{
    /// <summary>米家云账号（扫码登录 / 退出，<c>MijiaApiClient</c>）。</summary>
    Mijia,

    /// <summary>设备互联账号（<c>interconnect.login</c> / <c>interconnect.logout</c>）。</summary>
    Interconnect,
}

/// <summary>
/// 账号统一门面：把米家账号与互联账号两路登录态收敛成一个"本机是否已登录"的判断，
/// 只有整体状态变化时才通过 <see cref="MiServicePipeClient"/> 通知系统 MiService。
/// </summary>
/// <remarks>
/// 之所以要收敛：账号有两个入口（米家扫码、互联登录），但系统侧只认一个 app 的登录态。
/// 任何一路登录就算已登录，全部退出才发 <c>logout_req</c>；同一状态重复上报会被去重，
/// 管道重连后自动补发一次当前状态（幂等）。
/// <para>
/// 反向也成立：<c>login_rsp</c> / <c>logout_rsp</c> 若是**别的进程**触发的（小米账号中心、商店等），
/// 门面通过 <see cref="ExternalNotificationReceived"/> 通知上层同步账号态；自己发出的请求在
/// <see cref="EchoWindow"/> 内收到的应答按回声忽略，避免自触发死循环（对应原版 <c>VC</c> 标志）。
/// </para>
/// </remarks>
public sealed class MiServiceAccountBridge : IAsyncDisposable
{
    private readonly MiServicePipeClient _pipe;
    private readonly bool _ownsPipe;
    private readonly Dictionary<MiAccountSource, bool> _sources = [];
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private readonly object _gate = new();

    private bool? _reported;
    private bool _hasState;
    private bool _disposed;
    private DateTimeOffset _echoUntil;

    public MiServiceAccountBridge(MiServicePipeClient pipe, bool ownsPipe = true)
        : this(pipe, ownsPipe, TimeSpan.FromSeconds(3))
    {
    }

    /// <param name="pipe">管道客户端。</param>
    /// <param name="ownsPipe">是否由门面负责释放管道（默认 <c>true</c>）。</param>
    /// <param name="echoWindow">自触发回声窗口，原版为 3 秒。</param>
    public MiServiceAccountBridge(MiServicePipeClient pipe, bool ownsPipe, TimeSpan echoWindow)
    {
        _pipe = pipe;
        _ownsPipe = ownsPipe;
        EchoWindow = echoWindow;
        _pipe.ConnectionChanged += OnConnectionChanged;
        _pipe.ResponseReceived += OnResponseReceived;
    }

    /// <summary>自触发回声窗口：这期间收到的应答视为自己请求的回包，不再当作外部广播。</summary>
    public TimeSpan EchoWindow { get; }

    /// <summary>底层管道（状态展示用）。</summary>
    public MiServicePipeClient Pipe => _pipe;

    /// <summary>当前平台是否支持这条管道。</summary>
    public bool IsAvailable => _pipe.IsSupported;

    /// <summary>管道是否已连接。</summary>
    public bool IsConnected => _pipe.IsConnected;

    /// <summary>合并后的账号态：任一来源已登录即为 <c>true</c>。</summary>
    public bool IsSignedIn
    {
        get
        {
            lock (_gate)
            {
                return AnySignedInLocked();
            }
        }
    }

    /// <summary>最近一次 MiService 应答。</summary>
    public MiServiceResponse? LastResponse { get; private set; }

    /// <summary>合并后的账号态变化。</summary>
    public event Action<bool>? StateChanged;

    /// <summary>
    /// 外部（其它小米应用 / 账号中心）触发的登录或登出广播；本进程自己请求的回包不会触发。
    /// 上层收到后应把本地账号态与系统对齐：<c>Login</c> 刷新账号信息，<c>Logout</c> 清本地凭据。
    /// </summary>
    public event Action<MiServiceNotification>? ExternalNotificationReceived;

    /// <summary>启动底层管道连接循环。</summary>
    public void Start() => _pipe.Start();

    /// <summary>
    /// 上报某一路账号的登录态；合并后状态变化时才真正发通知。
    /// 管道未连上时只是记下状态，等连上后自动补发。
    /// </summary>
    public async Task ReportAsync(MiAccountSource source, bool signedIn, CancellationToken cancellationToken = default)
    {
        bool merged;
        bool changed;

        lock (_gate)
        {
            changed = !_sources.TryGetValue(source, out var previous) || previous != signedIn;
            _sources[source] = signedIn;
            _hasState = true;
            merged = AnySignedInLocked();
        }

        if (changed)
        {
            StateChanged?.Invoke(merged);
        }

        await SyncAsync(merged, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>清空所有来源（退出登录时用）。</summary>
    public async Task ResetAsync(CancellationToken cancellationToken = default)
    {
        bool merged;
        lock (_gate)
        {
            _sources.Clear();
            _hasState = true;
            merged = false;
        }

        StateChanged?.Invoke(false);
        await SyncAsync(merged, cancellationToken).ConfigureAwait(false);
    }

    private bool AnySignedInLocked()
    {
        foreach (var signedIn in _sources.Values)
        {
            if (signedIn)
            {
                return true;
            }
        }

        return false;
    }

    private async Task SyncAsync(bool desired, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_reported == desired)
            {
                return;
            }
        }

        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_gate)
            {
                if (_reported == desired)
                {
                    return;
                }
            }

            // 先立回声窗口再发：MiService 可能很快就把应答推回来
            lock (_gate)
            {
                _echoUntil = DateTimeOffset.UtcNow + EchoWindow;
            }

            var sent = desired
                ? await _pipe.NotifyLoginAsync(cancellationToken).ConfigureAwait(false)
                : await _pipe.NotifyLogoutAsync(cancellationToken).ConfigureAwait(false);

            // 没连上就先不发，等 ConnectionChanged(true) 回来补发
            if (!sent)
            {
                lock (_gate)
                {
                    _echoUntil = DateTimeOffset.MinValue;
                }

                return;
            }

            lock (_gate)
            {
                _reported = desired;
            }
        }
        finally
        {
            _sendGate.Release();
        }
    }

    /// <summary>
    /// 接受外部广播带来的账号态：只对齐本地记账，**不回发**通知（否则会和 MiService 互相触发）。
    /// </summary>
    public void AcceptExternalState(MiServiceNotification kind)
    {
        var signedIn = kind == MiServiceNotification.Login;

        lock (_gate)
        {
            _sources[MiAccountSource.Mijia] = signedIn;
            _sources[MiAccountSource.Interconnect] = signedIn;
            _hasState = true;
            _reported = signedIn;
        }

        StateChanged?.Invoke(signedIn);
    }

    private void OnConnectionChanged(bool connected)
    {
        lock (_gate)
        {
            // 新连接的 MiService 侧没有本进程的历史状态，重连后统一补发一次
            _reported = null;

            if (!_hasState)
            {
                return;
            }
        }

        var desired = IsSignedIn;
        _ = Task.Run(() => SyncAsync(desired, CancellationToken.None));
    }

    private void OnResponseReceived(MiServiceResponse response)
    {
        LastResponse = response;

        lock (_gate)
        {
            // 自己刚发出去的请求的回包：只记账，不当作外部广播（原版 VC 标志的等价物）
            if (DateTimeOffset.UtcNow < _echoUntil)
            {
                return;
            }
        }

        ExternalNotificationReceived?.Invoke(response.Kind);
    }

    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _pipe.ConnectionChanged -= OnConnectionChanged;
        _pipe.ResponseReceived -= OnResponseReceived;

        if (_ownsPipe)
        {
            await _pipe.DisposeAsync().ConfigureAwait(false);
        }

        _sendGate.Dispose();
    }
}
