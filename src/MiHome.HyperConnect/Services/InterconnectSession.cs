using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Hosting;
using MiHome.Interconnect.Mock;
using MiHome.Interconnect.Protocol;

namespace MiHome.HyperConnect.Services;

/// <summary>当前数据来源。</summary>
public enum InterconnectMode
{
    /// <summary>连接本机的小米互联服务命名管道。</summary>
    Native,

    /// <summary>进程内 Mock（无原生服务时演示 / 调试用）。</summary>
    Mock,
}

/// <summary>
/// 互联会话：把 <see cref="InterconnectClient"/> 生命周期、Mock 回退、设备历史与进度归一化串起来。
/// 对应逆向主进程的 InterconnectService 单例。
/// </summary>
public sealed class InterconnectSession : IAsyncDisposable
{
    private readonly SettingsService _settings;
    private readonly TransferProgressNormalizer _progress = new();

    private MockInterconnectServer? _mock;
    private InterconnectClient? _client;
    private NativeInterconnectHost? _nativeHost;

    public InterconnectSession(SettingsService settings)
    {
        _settings = settings;
        History = new DeviceHistoryStore(settings.DeviceHistoryPath);
    }

    public InterconnectMode Mode { get; private set; } = InterconnectMode.Native;

    public InterconnectClient? Client => _client;

    /// <summary>实际连接的原生宿主路径（Mock 或未启动时为 null）。</summary>
    public string? NativeHostPath => _nativeHost?.NativeHostPath;

    /// <summary>宿主路径命中来源（configured / registry:app-paths / registry:install-path / scan）。</summary>
    public string? NativeHostSource => _nativeHost?.NativeHostSource;

    public int? NativeHostProcessId => _nativeHost?.NativeHostProcessId;

    /// <summary>同目录下的原生投屏渲染进程路径。</summary>
    public string? MirrorExecutablePath => _nativeHost?.MirrorExecutablePath;

    public DeviceHistoryStore History { get; }

    public TransferProgressNormalizer Progress => _progress;

    public bool IsConnected => _client?.IsConnected == true;

    /// <summary>给 UI 展示的一行状态描述。</summary>
    public string StatusText { get; private set; } = "未连接";

    public string? LastError { get; private set; }

    public event Action? StateChanged;

    public event Action<string, JsonNode?>? EventReceived;

    /// <summary>连接（按设置决定原生或 Mock），失败且允许回退时自动切到 Mock。</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await DisposeClientAsync().ConfigureAwait(false);

        if (_settings.UseMockService)
        {
            await StartMockAsync().ConfigureAwait(false);
            return;
        }

        try
        {
            await StartNativeAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException or OperationCanceledException)
        {
            LastError = ex.Message;

            // 先把半启动的原生链路（含已拉起的子进程）收干净，再回退 Mock，避免进程/订阅泄漏
            await DisposeClientAsync().ConfigureAwait(false);

            if (_settings.AllowMockFallback)
            {
                await StartMockAsync().ConfigureAwait(false);
                return;
            }

            StatusText = $"原生服务不可用：{ex.Message}";
            StateChanged?.Invoke();
        }
    }

    /// <summary>强制切到 Mock（设置页的开关使用）。</summary>
    public async Task SwitchToMockAsync()
    {
        _settings.UseMockService = true;
        await InitializeAsync().ConfigureAwait(false);
    }

    /// <summary>重连原生管道。</summary>
    public async Task ReconnectNativeAsync()
    {
        _settings.UseMockService = false;
        await InitializeAsync().ConfigureAwait(false);
    }

    private async Task StartNativeAsync(CancellationToken cancellationToken)
    {
        Mode = InterconnectMode.Native;
        StatusText = "正在启动小米互联原生宿主…";

        // 真实环境里 Electron 主进程才是 RPC 服务端：这里起服务端并拉起 MiPcContinuity.exe
        var host = new NativeInterconnectHost(new NativeInterconnectHostOptions
        {
            BinaryPath = _settings.NativeHostPath,
            PipeName = InterconnectEndpoint.GetDefaultPipeName(),
        });

        _nativeHost = host;
        var client = new InterconnectClient(host);
        Attach(client);

        await client.ConnectAsync(cancellationToken).ConfigureAwait(false);

        StatusText = $"已连接小米互联服务（原生宿主 pid {host.NativeHostProcessId}）";
        LastError = null;
        StateChanged?.Invoke();
    }

    private async Task StartMockAsync()
    {
        Mode = InterconnectMode.Mock;
        StatusText = "已连接 Mock 服务（演示数据）";

        _mock = new MockInterconnectServer();
        await _mock.StartAsync().ConfigureAwait(false);

        var client = _mock.CreateClient();
        Attach(client);
        await client.ConnectAsync().ConfigureAwait(false);

        LastError = null;
        StateChanged?.Invoke();
    }

    private void Attach(InterconnectClient client)
    {
        _client = client;
        client.EventReceived += OnClientEvent;
        client.ConnectionChanged += OnConnectionChanged;
    }

    private void OnClientEvent(string topic, JsonNode? payload) => EventReceived?.Invoke(topic, payload);

    private void OnConnectionChanged(bool connected)
    {
        StatusText = connected
            ? (Mode == InterconnectMode.Mock ? "已连接 Mock 服务（演示数据）" : "已连接小米互联服务")
            : "连接已断开";

        StateChanged?.Invoke();
    }

    private async Task DisposeClientAsync()
    {
        if (_client is not null)
        {
            _client.EventReceived -= OnClientEvent;
            _client.ConnectionChanged -= OnConnectionChanged;
            // 客户端持有通道，通道持有原生宿主与子进程
            await _client.DisposeAsync().ConfigureAwait(false);
            _client = null;
        }

        if (_nativeHost is not null)
        {
            await _nativeHost.DisposeAsync().ConfigureAwait(false);
            _nativeHost = null;
        }

        if (_mock is not null)
        {
            await _mock.DisposeAsync().ConfigureAwait(false);
            _mock = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DisposeClientAsync().ConfigureAwait(false);
    }
}
