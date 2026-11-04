using MiHome.Interconnect;
using MiHome.Interconnect.SmartShare;

namespace MiHome.Desktop.Services;

/// <summary>
/// 电脑管家互联会话：拉起宿主（<c>MiSmartShareHost.exe</c>）→ 启动 Thrift 后端 → 注册事件回调。
/// <para>
/// 找不到原生宿主时不回退进程内 Mock：会话保持未连接状态，由界面显示原因。
/// 对应手机管家 <c>SmartShareService</c> 的生命周期。
/// </para>
/// </summary>
public sealed class SmartShareSession : IAsyncDisposable
{
    /// <summary>设备历史的账号键（本机只有一个米家账号时用固定键）。</summary>
    public const string HistoryAccountId = "default";

    private readonly SettingsService _settings;
    private SmartShareBackend? _backend;
    private SmartShareHostLauncher? _hostLauncher;
    private bool _disposed;
    private readonly object _initializeGate = new();
    private Task? _initializeTask;

    public SmartShareSession(SettingsService settings)
    {
        _settings = settings;
        History = new SmartShareDeviceHistoryStore(settings.DeviceHistoryPath);
    }

    public SmartShareBackendState State => _backend?.State ?? SmartShareBackendState.Offline;

    public SmartShareGateway? Gateway { get; private set; }

    public bool IsReady => Gateway is not null && State != SmartShareBackendState.Offline;

    /// <summary>设备历史（最近出现过的设备、当前选中项）。</summary>
    public SmartShareDeviceHistoryStore History { get; }

    /// <summary>宿主来源：bundled（随包）/ installed（小米电脑管家）/ null（未连接）。</summary>
    public string? HostSource { get; private set; }

    /// <summary>实际连上的宿主可执行文件路径。</summary>
    public string? HostPath { get; private set; }

    public string StatusText { get; private set; } = "尚未连接电脑管家";

    public string? LastError { get; private set; }

    public event Action? StateChanged;

    public event Action<SmartShareCallbackEvent>? EventReceived;

    /// <summary>强类型化事件（字段已按族解析，见 <see cref="SmartShareEventParser"/>）。</summary>
    public event Action<SmartShareEvent>? TypedEventReceived;

    /// <summary>初始化（幂等）：已在线时直接返回。</summary>
    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (IsReady)
        {
            AppLog.Write("互联会话已在线，跳过重复初始化");
            return Task.CompletedTask;
        }

        // 启动链路与页面刷新可能同时进来：共享同一次初始化，避免重复拉宿主 / 重复探活。
        lock (_initializeGate)
        {
            if (_initializeTask is null || _initializeTask.IsCompleted)
            {
                _initializeTask = InitializeCoreAsync(cancellationToken);
            }

            return _initializeTask;
        }
    }

    private async Task InitializeCoreAsync(CancellationToken cancellationToken)
    {
        if (IsReady)
        {
            return;
        }

        AppLog.Write("互联会话初始化开始（拉起宿主 → 连接 Thrift 管道 → 注册回调）");
        await DisposeBackendAsync().ConfigureAwait(false);

        try
        {
            await StartNativeAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException or OperationCanceledException)
        {
            LastError = ex.Message;
            StatusText = $"电脑管家不可用：{ex.Message}";
            AppLog.Error("连接小米电脑管家 / MiSmartShareHost 失败", ex);

            // 半连接状态（回调服务已在侦听、客户端已建但宿主离线）一并收掉，避免界面拿着失效 Gateway
            await DisposeBackendAsync().ConfigureAwait(false);
            StateChanged?.Invoke();
        }
    }

    /// <summary>
    /// 强制重连：先拆掉当前后端（管道 / 回调服务），再走一遍 <see cref="InitializeAsync"/>。
    /// <see cref="InitializeAsync"/> 是幂等的（已就绪直接返回），设置页的「重新连接」需要真正重连时用它。
    /// </summary>
    public async Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        AppLog.Write("用户请求重新连接互联会话");
        await DisposeBackendAsync().ConfigureAwait(false);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task StartNativeAsync(CancellationToken cancellationToken)
    {
        StatusText = "正在连接小米互传宿主…";
        AppLog.Write($"开始连接互联宿主，目标管道 {SmartShareProtocol.HostPipeName}");

        await EnsureHostAsync(cancellationToken).ConfigureAwait(false);
        AppLog.Write($"宿主就位：来源={HostSource ?? "未知"}，路径={HostPath ?? "（管道已在运行，未记录进程路径）"}");

        var backend = new SmartShareBackend(new SmartShareBackendOptions
        {
            Client = new SmartShareClientOptions
            {
                PipeName = SmartShareProtocol.HostPipeName,
                // 探活只给 3 s 的连接上限（默认 30 s 会把「宿主没起来」的诊断拖成几十秒）
                ConnectTimeoutOverrideMs = SmartShareProtocol.Timeouts.ProbeConnect,
            },
            EnableCallbacks = true,
            ConnectTimeoutMs = 5_000,
        });

        Attach(backend);
        AppLog.Write("SmartShare 后端已创建，开始探活并注册事件回调");
        var state = await backend.StartAsync(cancellationToken).ConfigureAwait(false);
        AppLog.Write($"SmartShare 后端状态：{state}，回调端点={backend.CallbackEndpoint ?? "（未启用）"}");

        if (state == SmartShareBackendState.Offline)
        {
            throw new InterconnectException(
                SmartShareErrors.HostNotFound,
                "互联管道不可用（MiSmartShareHost.exe 未运行）");
        }

        StatusText = state == SmartShareBackendState.Online
            ? $"已连接{HostDescription()}（互联能力可用）"
            : $"已连接{HostDescription()}，但事件回调注册失败（仍可调用命令）";
        LastError = null;
        AppLog.Write(StatusText);
        StateChanged?.Invoke();
    }

    /// <summary>
    /// 宿主就位：管道已经在就直接连；否则优先拉起随包的 <c>MiSmartShareHost.exe</c>
    /// （发布产物里的 <c>smartshare/</c>），再退到小米电脑管家的 <c>LaunchHosts()</c>。
    /// </summary>
    private async Task EnsureHostAsync(CancellationToken cancellationToken)
    {
        // 管道已经在：要么是电脑管家的宿主，要么是我们自己拉起的随包宿主
        if (await UiServiceLauncher.PipeExistsAsync(SmartShareProtocol.HostPipeName).ConfigureAwait(false))
        {
            HostSource = _hostLauncher is not null
                ? SmartShareHostLocator.BundledSource
                : SmartShareHostLocator.InstalledSource;
            HostPath = _hostLauncher?.HostPath;
            AppLog.Write($"检测到宿主管道已在运行：{SmartShareProtocol.HostPipeName}（来源={HostSource}）");
            return;
        }

        var bundled = SmartShareHostLocator.LocateBundled();
        AppLog.Write(bundled is null
            ? "未找到随包 MiSmartShareHost.exe（发布产物 smartshare/ 目录缺失）"
            : $"找到随包 MiSmartShareHost.exe：{bundled}");

        if (bundled is not null)
        {
            _hostLauncher = new SmartShareHostLauncher(new SmartShareHostLauncherOptions
            {
                BinaryPath = bundled,
                Log = message => AppLog.Write(message),
            });
            _hostLauncher.Start();

            // 宿主初始化 Lyra / RTM / 分布式相机等子系统后才能建 Thrift 管道，实测约 30 秒；
            // 这里给 60 秒上限，避免慢机器上误判失败把宿主进程杀掉。
            var waitStarted = DateTimeOffset.Now;
            if (await _hostLauncher.WaitForPipeAsync(
                    SmartShareProtocol.HostPipeName,
                    60_000,
                    cancellationToken).ConfigureAwait(false))
            {
                HostSource = SmartShareHostLocator.BundledSource;
                HostPath = bundled;
                AppLog.Write($"随包宿主已就绪：pid={_hostLauncher.ProcessId}，耗时 {DateTimeOffset.Now - waitStarted}");
                return;
            }

            AppLog.Warn($"随包宿主未在 60 秒内建立 Thrift 管道（已等待 {DateTimeOffset.Now - waitStarted}），回退到小米电脑管家 LaunchHosts");
            // 随包宿主没起来：收干净进程，退回电脑管家那条路
            _hostLauncher.Dispose();
            _hostLauncher = null;
        }

        var launched = await UiServiceLauncher.EnsureHostAsync(
            SmartShareProtocol.HostPipeName,
            waitMs: 3_000,
            cancellationToken).ConfigureAwait(false);

        HostSource = SmartShareHostLocator.InstalledSource;
        AppLog.Write(launched
            ? "已通过小米电脑管家 LaunchHosts 拉起宿主并检测到管道"
            : "小米电脑管家 LaunchHosts 未拉起宿主管道");
    }

    private string HostDescription()
        => HostSource == SmartShareHostLocator.BundledSource ? "小米互传宿主（随包）" : "小米电脑管家";

    private void Attach(SmartShareBackend backend)
    {
        _backend = backend;
        Gateway = new SmartShareGateway(backend);
        backend.EventReceived += OnEvent;
        backend.TypedEventReceived += OnTypedEvent;
        AppLog.Write("SmartShare 后端已挂载，事件回调已订阅");
    }

    private void OnEvent(SmartShareCallbackEvent evt) => EventReceived?.Invoke(evt);

    private void OnTypedEvent(SmartShareEvent evt) => TypedEventReceived?.Invoke(evt);

    private async Task DisposeBackendAsync()
    {
        if (_backend is not null)
        {
            AppLog.Write("回收 SmartShare 后端（管道 / 回调服务）");
            _backend.EventReceived -= OnEvent;
            _backend.TypedEventReceived -= OnTypedEvent;
            await _backend.DisposeAsync().ConfigureAwait(false);
            _backend = null;
        }

        Gateway = null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        AppLog.Write("释放互联会话");
        await DisposeBackendAsync().ConfigureAwait(false);

        // 随包宿主是本进程拉起来的：应用退出时收掉，别留孤儿进程占着管道
        if (_hostLauncher is not null)
        {
            AppLog.Write($"结束随包宿主进程：pid={_hostLauncher.ProcessId}");
            _hostLauncher.Dispose();
            _hostLauncher = null;
        }

        HostSource = null;
        HostPath = null;
        StateChanged?.Invoke();
    }
}
