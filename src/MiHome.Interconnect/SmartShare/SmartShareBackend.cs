using System.Text.Json.Nodes;
using MiHome.Interconnect.SmartShare.Thrift;

namespace MiHome.Interconnect.SmartShare;

/// <summary>SmartShare 后端状态（与 HC 后端的 <c>BackendState</c> 语义一致，M2 会并入统一枚举）。</summary>
public enum SmartShareBackendState
{
    Offline,
    Connecting,
    Online,
    Degraded,
}

/// <summary>后端配置。</summary>
public sealed class SmartShareBackendOptions
{
    public SmartShareClientOptions Client { get; init; } = new();

    /// <summary>是否启动反向回调服务（不需要事件的场景可关掉）。</summary>
    public bool EnableCallbacks { get; init; } = true;

    /// <summary>注册时提交裸管道名（不带 <c>\\.\pipe\</c>）——端点格式未在逆向证据中确认，作为备用形态。</summary>
    public bool UseBareEndpointName { get; init; }

    /// <summary>连接就绪等待上限（原生 <c>ConnectWithRetryAsync</c> 用 10 s）。</summary>
    public int ConnectTimeoutMs { get; init; } = SmartShareProtocol.Timeouts.DefaultRpc;

    /// <summary>回调服务端注入（测试用）；为空时按 <see cref="SmartShareCallbackServer.CreateEventServer"/> 创建。</summary>
    public SmartShareCallbackServer? CallbackServer { get; init; }

    public int ProcessId { get; init; }
}

/// <summary>
/// SmartShare 后端门面：一个类型化的 <c>smartshare.*</c> 客户端 + 反向事件回调桥。
/// <para>
/// 生命周期：<see cref="StartAsync"/> 启动回调服务 → 探活（<c>smartshare.debug.ping</c> 轮询）→
/// 注册回调(<c>smartshare.callback.register</c>，3 次重试)→ 进入 <see cref="SmartShareBackendState.Online"/>。
/// 任一环节失败即 <see cref="SmartShareBackendState.Degraded"/>（客户端仍可调用但不收事件）。
/// </para>
/// </summary>
public sealed class SmartShareBackend : IAsyncDisposable
{
    private readonly SmartShareBackendOptions _options;
    private readonly SmartShareCallbackServer? _callbackServer;
    private SmartShareRpcClient? _client;
    private bool _disposed;

    public SmartShareBackend(SmartShareBackendOptions? options = null)
    {
        _options = options ?? new SmartShareBackendOptions();
        _callbackServer = _options.EnableCallbacks
            ? _options.CallbackServer ?? SmartShareCallbackServer.CreateEventServer(_options.ProcessId, codec: _options.Client.Codec)
            : null;

        if (_callbackServer is not null)
        {
            _callbackServer.EventReceived += OnCallbackEvent;
        }
    }

    private void OnCallbackEvent(SmartShareCallbackEvent evt)
    {
        EventReceived?.Invoke(evt);

        // 同一份事件再做一次强类型化（字段表见 _re/.../08-static/event-fields.csv）
        TypedEventReceived?.Invoke(SmartShareEventParser.Parse(evt));
    }

    public string Name => "pc";

    public SmartShareBackendState State { get; private set; } = SmartShareBackendState.Offline;

    /// <summary>注册给宿主的事件端点（未启用回调时为 null）。</summary>
    public string? CallbackEndpoint => _callbackServer?.Endpoint;

    public string ClientId { get; private set; } = string.Empty;

    public SmartShareRpcClient Client => _client
        ?? throw new InvalidOperationException("SmartShareBackend.StartAsync has not been called");

    /// <summary>宿主推送的（已归一化）事件。</summary>
    public event Action<SmartShareCallbackEvent>? EventReceived;

    /// <summary>
    /// 同一批事件的强类型化形态（<see cref="SmartShareEvent"/> 子类，字段按族解析）。
    /// 与 <see cref="EventReceived"/> 同时触发；不需要字段映射时只订阅前者即可。
    /// </summary>
    public event Action<SmartShareEvent>? TypedEventReceived;

    /// <summary>启动后端；<paramref name="cancellationToken"/> 只影响本次启动等待，不影响后续调用。</summary>
    public async Task<SmartShareBackendState> StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        State = SmartShareBackendState.Connecting;

        _client ??= new SmartShareRpcClient(_options.Client);
        ClientId = SmartShareProtocol.GetClientId(_options.ProcessId == 0 ? Environment.ProcessId : _options.ProcessId);

        if (_callbackServer is not null)
        {
            await _callbackServer.StartAsync(cancellationToken).ConfigureAwait(false);
        }

        var online = await WaitForHostAsync(_options.ConnectTimeoutMs, cancellationToken).ConfigureAwait(false);
        if (!online)
        {
            State = SmartShareBackendState.Offline;
            return State;
        }

        State = SmartShareBackendState.Online;

        if (_callbackServer is not null)
        {
            var registered = await RegisterCallbackAsync(cancellationToken).ConfigureAwait(false);
            if (!registered)
            {
                State = SmartShareBackendState.Degraded;
            }
        }

        return State;
    }

    /// <summary>宿主就绪探测：每 500 ms 调一次 <c>smartshare.debug.ping</c>，直到超时。</summary>
    public async Task<bool> WaitForHostAsync(int timeoutMs = SmartShareProtocol.Timeouts.DefaultRpc, CancellationToken cancellationToken = default)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (await Client.PingAsync(cancellationToken).ConfigureAwait(false))
            {
                return true;
            }

            // 单次探活本身可能吃掉整个预算（管道连接要等超时），剩下的等待必须夹到剩余预算里，
            // 否则 5 s 的探活会被 30 s 退避拖长成几十秒，降级提示迟迟不出现。
            var remaining = deadline - Environment.TickCount64;
            if (remaining <= 0)
            {
                break;
            }

            var delay = Client.IsInBackoff
                // 退避期内不再压管道，等退避结束（但不越过剩余预算）
                ? Math.Min(SmartShareProtocol.Timeouts.ConnectionFailureBackoff / 4, remaining)
                : Math.Min(SmartShareProtocol.Timeouts.ProbeInterval, remaining);

            try
            {
                await Task.Delay((int)delay, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>注册回调；3 次重试（原生 <c>CallbackRegistrationAttempts</c>）。</summary>
    public async Task<bool> RegisterCallbackAsync(CancellationToken cancellationToken = default)
    {
        if (_callbackServer is null)
        {
            return false;
        }

        var subscriptions = new JsonArray(SmartShareEvents.Subscriptions.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray());
        var endpoint = _options.UseBareEndpointName ? _callbackServer.PipeName : _callbackServer.Endpoint;

        for (var attempt = 1; attempt <= SmartShareProtocol.CallbackRegistrationAttempts; attempt++)
        {
            try
            {
                var parameters = new JsonObject
                {
                    ["clientId"] = ClientId,
                    ["protocol"] = "thrift",
                    ["endpoint"] = endpoint,
                    ["subscriptions"] = subscriptions.DeepClone(),
                };

                await Client.InvokeAsync(SmartShareMethods.CallbackRegister, parameters, cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (Exception ex) when (ex is InterconnectException or IOException or ThriftException)
            {
                if (attempt == SmartShareProtocol.CallbackRegistrationAttempts)
                {
                    return false;
                }

                await Task.Delay(SmartShareProtocol.Timeouts.CallbackRegistrationRetryDelay, cancellationToken).ConfigureAwait(false);
            }
        }

        return false;
    }

    /// <summary>调用一个 <c>smartshare.*</c> 方法。</summary>
    public Task<JsonNode?> InvokeAsync(
        string method,
        JsonNode? parameters = null,
        CancellationToken cancellationToken = default)
        => Client.InvokeAsync(method, parameters, cancellationToken);

    /// <summary>原始响应（不做成功判定）。</summary>
    public Task<JsonObject> InvokeResponseAsync(
        string method,
        JsonNode? parameters = null,
        CancellationToken cancellationToken = default)
        => Client.InvokeResponseAsync(method, parameters, cancellationToken);

    /// <summary>宿主探活。</summary>
    public Task<bool> PingAsync(CancellationToken cancellationToken = default) => Client.PingAsync(cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_client is not null && _callbackServer is not null && State is SmartShareBackendState.Online or SmartShareBackendState.Degraded)
        {
            try
            {
                await _client.InvokeAsync(
                    SmartShareMethods.CallbackUnregister,
                    new JsonObject { ["clientId"] = ClientId },
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 注销失败不影响关闭
            }
        }

        if (_callbackServer is not null)
        {
            await _callbackServer.DisposeAsync().ConfigureAwait(false);
        }

        if (_client is not null)
        {
            await _client.DisposeAsync().ConfigureAwait(false);
        }

        State = SmartShareBackendState.Offline;
    }
}
