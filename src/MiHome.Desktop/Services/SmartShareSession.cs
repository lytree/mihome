using MiHome.Interconnect;
using MiHome.Interconnect.SmartShare;
using MiHome.Interconnect.SmartShare.Mock;

namespace MiHome.Desktop.Services;

/// <summary>电脑管家后端的数据来源。</summary>
public enum SmartShareMode
{
    /// <summary>连接本机小米电脑管家的 Thrift 命名管道。</summary>
    Native,

    /// <summary>进程内服务（未安装电脑管家时回退，界面照样能点）。</summary>
    Mock,
}

/// <summary>
/// 电脑管家互联会话：拉起宿主（<c>MiSmartShareHost.exe</c>）→ 启动 Thrift 后端 → 注册事件回调，
/// 失败且允许回退时切到进程内 Mock。对应手机管家 <c>SmartShareService</c> 的生命周期。
/// </summary>
public sealed class SmartShareSession : IAsyncDisposable
{
    /// <summary>设备历史的账号键（本机只有一个米家账号时用固定键）。</summary>
    public const string HistoryAccountId = "default";

    private readonly SettingsService _settings;
    private MockSmartShareHost? _mock;
    private SmartShareBackend? _backend;
    private SmartShareHostLauncher? _hostLauncher;
    private bool _disposed;

    public SmartShareSession(SettingsService settings)
    {
        _settings = settings;
        History = new SmartShareDeviceHistoryStore(settings.DeviceHistoryPath);
    }

    public SmartShareMode Mode { get; private set; } = SmartShareMode.Native;

    public SmartShareBackendState State => _backend?.State ?? SmartShareBackendState.Offline;

    public SmartShareGateway? Gateway { get; private set; }

    public bool IsReady => Gateway is not null && State != SmartShareBackendState.Offline;

    /// <summary>设备历史（最近出现过的设备、当前选中项）。</summary>
    public SmartShareDeviceHistoryStore History { get; }

    /// <summary>宿主来源：bundled（随包）/ installed（小米电脑管家）/ null（进程内服务）。</summary>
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
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (IsReady)
        {
            return;
        }

        await DisposeBackendAsync().ConfigureAwait(false);

        try
        {
            await StartNativeAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException or OperationCanceledException)
        {
            LastError = ex.Message;

            if (_settings.AllowSmartShareMockFallback)
            {
                await StartMockAsync(cancellationToken).ConfigureAwait(false);
                return;
            }

            StatusText = $"电脑管家不可用：{ex.Message}";
            StateChanged?.Invoke();
        }
    }

    /// <summary>
    /// 强制重连：先拆掉当前后端（管道 / 回调服务），再走一遍 <see cref="InitializeAsync"/>。
    /// <see cref="InitializeAsync"/> 是幂等的（已就绪直接返回），设置页的「重新连接」需要真正重连时用它。
    /// </summary>
    public async Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        await DisposeBackendAsync().ConfigureAwait(false);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task StartNativeAsync(CancellationToken cancellationToken)
    {
        Mode = SmartShareMode.Native;
        StatusText = "正在连接小米互传宿主…";

        await EnsureHostAsync(cancellationToken).ConfigureAwait(false);

        var backend = new SmartShareBackend(new SmartShareBackendOptions
        {
            Client = new SmartShareClientOptions { PipeName = SmartShareProtocol.HostPipeName },
            EnableCallbacks = true,
            ConnectTimeoutMs = 5_000,
        });

        Attach(backend);
        var state = await backend.StartAsync(cancellationToken).ConfigureAwait(false);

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
            return;
        }

        var bundled = SmartShareHostLocator.LocateBundled();
        if (bundled is not null)
        {
            _hostLauncher = new SmartShareHostLauncher(new SmartShareHostLauncherOptions
            {
                BinaryPath = bundled,
                Log = message => System.Diagnostics.Debug.WriteLine(message),
            });
            _hostLauncher.Start();

            if (await _hostLauncher.WaitForPipeAsync(
                    SmartShareProtocol.HostPipeName,
                    8_000,
                    cancellationToken).ConfigureAwait(false))
            {
                HostSource = SmartShareHostLocator.BundledSource;
                HostPath = bundled;
                return;
            }

            // 随包宿主没起来：收干净进程，退回电脑管家那条路
            _hostLauncher.Dispose();
            _hostLauncher = null;
        }

        await UiServiceLauncher.EnsureHostAsync(
            SmartShareProtocol.HostPipeName,
            waitMs: 3_000,
            cancellationToken).ConfigureAwait(false);

        HostSource = SmartShareHostLocator.InstalledSource;
    }

    private string HostDescription()
        => HostSource == SmartShareHostLocator.BundledSource ? "小米互传宿主（随包）" : "小米电脑管家";

    private async Task StartMockAsync(CancellationToken cancellationToken)
    {
        Mode = SmartShareMode.Mock;
        StatusText = "已连接内置服务（未找到互传宿主，界面仍可操作）";
        HostSource = null;
        HostPath = null;

        _mock = new MockSmartShareHost();
        var backend = new SmartShareBackend(new SmartShareBackendOptions
        {
            Client = new SmartShareClientOptions { TransportFactory = _mock.CreateTransportFactory() },
            // Mock 宿主不反连回调管道
            EnableCallbacks = false,
            ConnectTimeoutMs = 5_000,
        });

        Attach(backend);
        await backend.StartAsync(cancellationToken).ConfigureAwait(false);

        LastError = null;
        StateChanged?.Invoke();
    }

    private void Attach(SmartShareBackend backend)
    {
        _backend = backend;
        Gateway = new SmartShareGateway(backend);
        backend.EventReceived += OnEvent;
        backend.TypedEventReceived += OnTypedEvent;
    }

    private void OnEvent(SmartShareCallbackEvent evt) => EventReceived?.Invoke(evt);

    private void OnTypedEvent(SmartShareEvent evt) => TypedEventReceived?.Invoke(evt);

    private async Task DisposeBackendAsync()
    {
        if (_backend is not null)
        {
            _backend.EventReceived -= OnEvent;
            _backend.TypedEventReceived -= OnTypedEvent;
            await _backend.DisposeAsync().ConfigureAwait(false);
            _backend = null;
        }

        Gateway = null;

        if (_mock is not null)
        {
            await _mock.DisposeAsync().ConfigureAwait(false);
            _mock = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await DisposeBackendAsync().ConfigureAwait(false);

        // 随包宿主是本进程拉起来的：应用退出时收掉，别留孤儿进程占着管道
        if (_hostLauncher is not null)
        {
            _hostLauncher.Dispose();
            _hostLauncher = null;
        }

        HostSource = null;
        HostPath = null;
        StateChanged?.Invoke();
    }
}
