using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;
using MiHome.Interconnect.Transport;

namespace MiHome.Interconnect.Hosting;

/// <summary>原生互联宿主配置。</summary>
public sealed class NativeInterconnectHostOptions
{
    /// <summary>MiPcContinuity.exe 路径；留空时按 <see cref="NativeHostLocator"/> 自动探测。</summary>
    public string? BinaryPath { get; init; }

    /// <summary>命名管道名，默认按当前用户名推导。</summary>
    public string PipeName { get; init; } = InterconnectEndpoint.GetDefaultPipeName();

    /// <summary>作为服务端握手时报告的名字（与 Electron 主进程一致）。</summary>
    public string ServerName { get; init; } = InterconnectProtocol.ServerName;

    public string ServerVersion { get; init; } = "0.1.0";

    /// <summary>是否拉起原生宿主进程；测试 / 已有常驻宿主时可关闭。</summary>
    public bool LaunchNativeHost { get; init; } = true;

    /// <summary>释放时是否保留原生宿主进程（默认结束自己拉起的子进程）。</summary>
    public bool KeepNativeHostRunning { get; init; }

    /// <summary>等待原生宿主握手的最长时间（实测冷启动约 1-3 秒）。</summary>
    public int HandshakeTimeoutMs { get; init; } = 20_000;

    /// <summary>反向调用默认目标客户端（原生宿主固定使用 continuity-runtime）。</summary>
    public string PreferredClientId { get; init; } = InterconnectProtocol.DefaultClientId;

    /// <summary>自定义连接接受器（测试用进程内传输）。</summary>
    public IRpcAcceptor? Acceptor { get; init; }

    /// <summary>日志回调（level + message）。</summary>
    public Action<string, string>? Log { get; init; }
}

/// <summary>
/// 真实原生宿主接入（C# 侧即 Electron 主进程的角色）：
/// 在命名管道上起 JSON-RPC 服务端，拉起 MiPcContinuity.exe 让它连上来，
/// 然后反向调用 interconnect.* 方法并转发它推送的事件。
/// </summary>
public sealed class NativeInterconnectHost : IInterconnectChannel
{
    private readonly NativeInterconnectHostOptions _options;
    private readonly JsonRpcServerHost _server;
    private readonly object _gate = new();

    private NativeHostLauncher? _launcher;
    private bool _started;

    public NativeInterconnectHost(NativeInterconnectHostOptions? options = null)
    {
        _options = options ?? new NativeInterconnectHostOptions();
        var acceptor = _options.Acceptor ?? new NamedPipeAcceptor(_options.PipeName);
        _server = new JsonRpcServerHost(
            new JsonRpcServerOptions
            {
                ServerName = _options.ServerName,
                ServerVersion = _options.ServerVersion,
            },
            acceptor);

        RegisterDesktopMethods();
        _server.OnEvent("*", ForwardNotificationAsync);
        _server.ClientConnectionChanged += OnClientConnectionChanged;
    }

    /// <summary>底层 JSON-RPC 服务端（诊断 / 测试用）。</summary>
    public JsonRpcServerHost Server => _server;

    public bool IsConnected => _server.IsHandshaked;

    public bool IsListening => _server.IsListening;

    /// <summary>实际拉起的宿主路径（未拉起或未探测到时为 null）。</summary>
    public string? NativeHostPath { get; private set; }

    /// <summary>宿主路径命中来源。</summary>
    public string? NativeHostSource { get; private set; }

    public string? MirrorExecutablePath { get; private set; }

    public int? NativeHostProcessId
    {
        get
        {
            lock (_gate)
            {
                return _launcher?.ProcessId;
            }
        }
    }

    public int RestartCount
    {
        get
        {
            lock (_gate)
            {
                return _launcher?.RestartCount ?? 0;
            }
        }
    }

    /// <summary>握手完成后的客户端 id（优先 continuity-runtime）。</summary>
    public string? ConnectedClientId => ResolveClientId();

    public event Action<bool>? ConnectionChanged;

    /// <summary>原生宿主推送的事件。</summary>
    public event Func<string, JsonNode?, Task>? Notification;

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (!_started)
        {
            await _server.StartAsync(cancellationToken).ConfigureAwait(false);
            _started = true;
            Log("info", $"[NativeInterconnectHost] listening on pipe {_options.PipeName}");
        }

        if (_options.LaunchNativeHost)
        {
            LaunchNativeHost();
        }

        await WaitForHandshakeAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<JsonNode?> CallAsync(
        string method,
        JsonNode? parameters = null,
        CancellationToken cancellationToken = default)
    {
        var clientId = ResolveClientId();
        if (clientId is null)
        {
            throw new InterconnectException(
                InterconnectErrors.NativeHostNotReady,
                $"RPC call {method} failed: native host not handshaked");
        }

        return _server.CallAsync(method, parameters, clientId, null, cancellationToken);
    }

    /// <summary>主动向原生宿主推送事件（对齐 Electron 主进程的 server.emit）。</summary>
    public Task EmitAsync(string topic, JsonNode? payload = null, CancellationToken cancellationToken = default)
        => _server.EmitAsync(topic, payload, ResolveClientId(), cancellationToken);

    /// <summary>结束自己拉起的宿主进程（设置页“重启原生宿主”使用）。</summary>
    public void StopNativeHost(string reason)
    {
        NativeHostLauncher? launcher;
        lock (_gate)
        {
            launcher = _launcher;
            _launcher = null;
        }

        if (launcher is null)
        {
            return;
        }

        launcher.Stop();
        launcher.Dispose();
        Log("info", $"[NativeInterconnectHost] native host stopped, reason={reason}");
    }

    private void LaunchNativeHost()
    {
        NativeHostLocation? location;
        if (!string.IsNullOrWhiteSpace(_options.BinaryPath))
        {
            var resolved = NativeHostLocator.ResolveConfigured(_options.BinaryPath!);
            location = resolved is null ? null : new NativeHostLocation(resolved, "configured");
        }
        else
        {
            location = NativeHostLocator.Locate();
        }

        if (location is null)
        {
            throw new InterconnectException(
                InterconnectErrors.NativeHostNotFound,
                "MiPcContinuity.exe not found; install 小米互联服务 or set NativeHostPath");
        }

        NativeHostPath = location.Path;
        NativeHostSource = location.Source;
        MirrorExecutablePath = location.MirrorExecutablePath;

        NativeHostLauncher launcher;
        lock (_gate)
        {
            if (_launcher is not null)
            {
                return;
            }

            launcher = new NativeHostLauncher(new NativeHostLauncherOptions
            {
                BinaryPath = location.Path,
                Args = ["--pipe", _options.PipeName],
                Environment = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    [NativeHostLauncher.SocketEnv] = _options.PipeName,
                    [NativeHostLauncher.NativeHostEnv] = location.Path,
                },
                Log = _options.Log,
            });

            _launcher = launcher;
        }

        Log("info", $"[NativeInterconnectHost] launching native host ({location.Source}): {location.Path}");
        launcher.Start();
    }

    private async Task WaitForHandshakeAsync(CancellationToken cancellationToken)
    {
        var deadline = Environment.TickCount64 + _options.HandshakeTimeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (ResolveClientId() is not null)
            {
                Log("info", $"[NativeInterconnectHost] native host handshaked, client={ConnectedClientId}");
                return;
            }

            await Task.Delay(200, cancellationToken).ConfigureAwait(false);
        }

        throw new InterconnectException(
            InterconnectErrors.NativeHostNotReady,
            $"native host did not handshake within {_options.HandshakeTimeoutMs} ms");
    }

    private void RegisterDesktopMethods()
    {
        // 这些是原生宿主反向调用主进程的方法（对齐 InterconnectService.registerHandlers）
        _server.Handle(InterconnectMethods.Hello, (_, _) => Task.FromResult<JsonNode?>(new JsonObject
        {
            ["protocolVersion"] = InterconnectProtocol.Version,
            ["hostVersion"] = _options.ServerVersion,
            ["platform"] = "win32",
            ["capabilities"] = new JsonArray("events", "tasks", "heartbeat"),
        }));

        _server.Handle(InterconnectMethods.Ping, (parameters, _) => Task.FromResult<JsonNode?>(new JsonObject
        {
            ["ts"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ["clientTs"] = parameters?["clientTs"]?.DeepClone() ?? JsonValue.Create(0),
        }));

        _server.Handle(InterconnectMethods.Login, (_, _) => Task.FromResult<JsonNode?>(Accepted("login handled by desktop host")));
        _server.Handle(InterconnectMethods.Logout, (_, _) => Task.FromResult<JsonNode?>(Accepted("logout handled by desktop host")));
    }

    private static JsonObject Accepted(string message) => new()
    {
        ["accepted"] = true,
        ["message"] = message,
    };

    private void OnClientConnectionChanged(string clientId, bool connected)
    {
        Log("info", $"[NativeInterconnectHost] client {(connected ? "UP" : "DOWN")}: {clientId}");
        ConnectionChanged?.Invoke(IsConnected);
    }

    private async Task ForwardNotificationAsync(string topic, JsonNode? payload, string clientId)
    {
        if (Notification is null)
        {
            return;
        }

        try
        {
            await Notification(topic, payload).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // 订阅方异常不能打断 RPC 会话
            Log("warn", $"[NativeInterconnectHost] notification handler failed for {topic}: {ex.Message}");
        }
    }

    private string? ResolveClientId()
    {
        var clients = _server.ConnectedClients;
        if (clients.Contains(_options.PreferredClientId, StringComparer.Ordinal))
        {
            return _options.PreferredClientId;
        }

        return clients.Count == 0 ? null : clients.First();
    }

    private void Log(string level, string message) => _options.Log?.Invoke(level, message);

    public async ValueTask DisposeAsync()
    {
        _server.ClientConnectionChanged -= OnClientConnectionChanged;
        await _server.DisposeAsync().ConfigureAwait(false);
        _started = false;

        NativeHostLauncher? launcher;
        lock (_gate)
        {
            launcher = _launcher;
            _launcher = null;
        }

        if (launcher is null)
        {
            return;
        }

        if (_options.KeepNativeHostRunning)
        {
            launcher.StopMonitoring("dispose");
        }
        else
        {
            launcher.Stop();
        }

        launcher.Dispose();
    }
}
