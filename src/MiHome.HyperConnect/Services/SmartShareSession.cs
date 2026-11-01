using MiHome.Interconnect;
using MiHome.Interconnect.SmartShare;
using MiHome.Interconnect.SmartShare.Mock;

namespace MiHome.HyperConnect.Services;

/// <summary>电脑管家后端的数据来源。</summary>
public enum SmartShareMode
{
    /// <summary>连接本机小米电脑管家的 Thrift 命名管道。</summary>
    Native,

    /// <summary>进程内 Mock（未安装电脑管家时用演示数据把界面点完整）。</summary>
    Mock,
}

/// <summary>
/// 电脑管家互联会话：拉起宿主（<c>MiSmartShareHost.exe</c>）→ 启动 Thrift 后端 → 注册事件回调，
/// 失败且允许回退时切到进程内 Mock。对应手机管家 <c>SmartShareService</c> 的生命周期。
/// </summary>
public sealed class SmartShareSession : IAsyncDisposable
{
    private readonly SettingsService _settings;
    private MockSmartShareHost? _mock;
    private SmartShareBackend? _backend;
    private bool _disposed;

    public SmartShareSession(SettingsService settings)
    {
        _settings = settings;
    }

    public SmartShareMode Mode { get; private set; } = SmartShareMode.Native;

    public SmartShareBackendState State => _backend?.State ?? SmartShareBackendState.Offline;

    public SmartShareGateway? Gateway { get; private set; }

    public bool IsReady => Gateway is not null && State != SmartShareBackendState.Offline;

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

        if (_settings.UseSmartShareMock)
        {
            await StartMockAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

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

    private async Task StartNativeAsync(CancellationToken cancellationToken)
    {
        Mode = SmartShareMode.Native;
        StatusText = "正在连接小米电脑管家…";

        // 宿主可能没在运行：先走 mi_pc_ui_service_thrift 的 LaunchHosts，再等管道出现
        await UiServiceLauncher.EnsureHostAsync(
            SmartShareProtocol.HostPipeName,
            waitMs: 3_000,
            cancellationToken).ConfigureAwait(false);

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
                "电脑管家互联管道不可用（MiSmartShareHost.exe 未运行）");
        }

        StatusText = state == SmartShareBackendState.Online
            ? "已连接小米电脑管家（互联能力可用）"
            : "已连接电脑管家，但事件回调注册失败（仍可调用命令）";
        LastError = null;
        StateChanged?.Invoke();
    }

    private async Task StartMockAsync(CancellationToken cancellationToken)
    {
        Mode = SmartShareMode.Mock;
        StatusText = "已连接电脑管家 Mock（演示数据）";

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

    /// <summary>切换数据来源（设置页 / 能力页的开关使用）。</summary>
    public async Task SwitchSourceAsync(bool useMock, CancellationToken cancellationToken = default)
    {
        _settings.UseSmartShareMock = useMock;
        await DisposeBackendAsync().ConfigureAwait(false);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
    }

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
        StateChanged?.Invoke();
    }
}
