using System.Collections.Concurrent;
using System.Linq;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Transport;

namespace MiHome.Interconnect.Rpc;

/// <summary>服务端配置（HC 主口径）。</summary>
public sealed record JsonRpcServerOptions
{
    public string ServerName { get; init; } = InterconnectProtocol.ServerName;

    public string ServerVersion { get; init; } = "0.3.0";

    public string ProtocolVersion { get; init; } = InterconnectProtocol.ProtocolVersion;

    public string DefaultClientId { get; init; } = InterconnectProtocol.DefaultClientId;

    public IReadOnlyList<string> Capabilities { get; init; } = InterconnectProtocol.ServerCapabilities;

    public TimeSpan HandshakeTimeout { get; init; } =
        TimeSpan.FromMilliseconds(InterconnectProtocol.HandshakeTimeoutMs);
}

/// <summary>已握手的原生会话快照。</summary>
public sealed record JsonRpcSessionInfo(
    string ClientId,
    string? ClientVersion,
    string? ProtocolVersion,
    DateTimeOffset ConnectedAt);

/// <summary>
/// C# 充当 Electron 主进程那一侧：作为 JSON-RPC 服务端接入原生宿主，
/// 处理 <c>system.handshake</c>、接收原生事件、并反向调用 <c>interconnect.*</c>。
/// </summary>
public sealed class JsonRpcServerHost : IInterconnectCaller, IAsyncDisposable
{
    private readonly IRpcAcceptor _acceptor;
    private readonly JsonRpcServerOptions _options;
    private readonly ConcurrentDictionary<string, Func<JsonObject?, Task<JsonNode?>>> _handlers =
        new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RpcSession> _sessions = new(StringComparer.Ordinal);

    private CancellationTokenSource? _acceptCts;
    private Task? _acceptLoop;

    public JsonRpcServerHost(IRpcAcceptor acceptor, JsonRpcServerOptions? options = null)
    {
        _acceptor = acceptor;
        _options = options ?? new JsonRpcServerOptions();
    }

    /// <summary>原生推来的事件（topic 为完整方法名）。</summary>
    public event Action<string, JsonNode?>? Notification;

    public event Action<JsonRpcSessionInfo>? ClientConnected;

    public event Action<JsonRpcSessionInfo>? ClientDisconnected;

    public bool IsStarted => _acceptLoop is not null;

    public IReadOnlyList<JsonRpcSessionInfo> Sessions =>
        _sessions.Values.Where(s => s.IsHandshaken).Select(s => s.ToInfo()).ToArray();

    internal int PendingRequestCount => _sessions.Values.Sum(session => session.PendingRequestCount);

    public void Handle(string method, Func<JsonObject?, Task<JsonNode?>> handler)
    {
        _handlers[method] = handler;
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_acceptLoop is not null)
        {
            return;
        }

        _acceptCts = new CancellationTokenSource();
        var token = _acceptCts.Token;
        _acceptLoop = AcceptLoopAsync(token);
        await Task.CompletedTask.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
    }

    public async Task<JsonRpcSessionInfo> WaitForHandshakeAsync(
        string? clientId,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var session = FindSession(clientId);
            if (session is { IsHandshaken: true })
            {
                return session.ToInfo();
            }

            await Task.Delay(25, cancellationToken).ConfigureAwait(false);
        }

        throw new InterconnectException(
            InterconnectErrors.NativeHostNotReady,
            $"原生互联宿主在 {timeout.TotalSeconds:0.#}s 内没有完成握手");
    }

    public async Task<JsonNode?> CallAsync(
        string method,
        JsonObject? parameters,
        int? timeoutMs,
        CancellationToken cancellationToken)
    {
        var session = FindSession(_options.DefaultClientId) ?? FindSession(null);
        if (session is null || !session.IsHandshaken)
        {
            throw new InterconnectException(
                InterconnectErrors.NativeHostNotReady,
                "原生互联宿主尚未连接");
        }

        var id = Guid.NewGuid().ToString("n");
        var pending = session.BeginRequest(id);
        try
        {
            try
            {
                await session.WriteAsync(
                    JsonRpcFraming.EncodeRequest(id, method, parameters),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new InterconnectException(
                    InterconnectErrors.NativeRpcDisconnected,
                    $"写入原生宿主失败：{ex.Message}");
            }

            var timeout = timeoutMs is > 0 ? timeoutMs.Value : InterconnectMethods.TimeoutFor(method);
            JsonRpcMessage message;
            try
            {
                message = await pending.Task.WaitAsync(TimeSpan.FromMilliseconds(timeout), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw new InterconnectException(
                    InterconnectErrors.NativeRpcTimeout,
                    $"调用 {method} 超时（{timeout}ms）");
            }

            if (message.Error is not null)
            {
                throw MapError(message.Error);
            }

            return message.Result;
        }
        finally
        {
            // 正常响应已由接收循环移除；写入失败、外部取消、超时和错误映射也必须兜底，
            // 否则无响应的请求会一直被会话的 _pending 字典和 TCS 持有。
            session.CancelRequest(id);
        }
    }

    /// <summary>向所有已握手会话广播事件。</summary>
    public async Task EmitAsync(string topic, JsonNode? payload, CancellationToken cancellationToken = default)
    {
        var frame = JsonRpcFraming.EncodeEvent(topic, payload);
        foreach (var session in _sessions.Values.Where(s => s.IsHandshaken).ToArray())
        {
            try
            {
                await session.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // 单条会话断连不影响其它会话；会话自己会清理。
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _acceptCts?.Cancel();
        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.ConfigureAwait(false);
            }
            catch
            {
                // 关闭阶段的异常不再上抛。
            }
        }

        foreach (var session in _sessions.Values.ToArray())
        {
            session.RequestClose();
        }

        await _acceptor.DisposeAsync().ConfigureAwait(false);
        _acceptCts?.Dispose();
        _acceptCts = null;
        _acceptLoop = null;
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            Stream stream;
            try
            {
                stream = await _acceptor.AcceptAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var session = new RpcSession(this, stream, _options);
            _ = session.RunAsync(cancellationToken);
        }
    }

    private RpcSession? FindSession(string? clientId)
    {
        if (clientId is not null && _sessions.TryGetValue(clientId, out var exact) && exact.IsHandshaken)
        {
            return exact;
        }

        return _sessions.Values.FirstOrDefault(s => s.IsHandshaken);
    }

    private void Register(RpcSession session)
    {
        var info = session.ToInfo();
        if (!string.IsNullOrEmpty(session.ClientId))
        {
            if (_sessions.TryRemove(session.ClientId, out var previous) && previous != session)
            {
                previous.RequestClose();
            }

            _sessions[session.ClientId] = session;
        }

        ClientConnected?.Invoke(info);
    }

    private void Unregister(RpcSession session)
    {
        if (!string.IsNullOrEmpty(session.ClientId) &&
            _sessions.TryGetValue(session.ClientId, out var current) &&
            current == session)
        {
            _sessions.TryRemove(session.ClientId, out _);
            ClientDisconnected?.Invoke(session.ToInfo());
        }
    }

    private async Task<JsonNode?> DispatchAsync(string method, JsonObject? parameters)
    {
        if (!_handlers.TryGetValue(method, out var handler))
        {
            throw new InterconnectException(
                InterconnectErrors.MethodNotFound,
                $"Method not found: {method}");
        }

        return await handler(parameters).ConfigureAwait(false);
    }

    private static InterconnectException MapError(JsonRpcError error)
    {
        var code = error.Code;
        if (code == InterconnectErrors.MethodNotFound)
        {
            return new InterconnectException(InterconnectErrors.MethodNotFound, error.Message, error.Data);
        }

        if (int.TryParse(code, out var numeric))
        {
            return numeric switch
            {
                -32601 => new InterconnectException(InterconnectErrors.MethodNotFound, error.Message, error.Data),
                -32602 => new InterconnectException(InterconnectErrors.InvalidParams, error.Message, error.Data),
                -32603 => new InterconnectException(InterconnectErrors.NativeOperationFailed, error.Message, error.Data),
                _ when error.Data is JsonObject data &&
                    data["name"] is JsonValue name && name.TryGetValue<string>(out var named)
                    => new InterconnectException(named, error.Message, error.Data),
                _ => new InterconnectException(InterconnectErrors.NativeOperationFailed, error.Message, error.Data),
            };
        }

        return new InterconnectException(
            string.IsNullOrWhiteSpace(code) ? InterconnectErrors.NativeOperationFailed : code,
            error.Message,
            error.Data);
    }

    private sealed class RpcSession
    {
        private readonly JsonRpcServerHost _host;
        private readonly Stream _stream;
        private readonly JsonRpcServerOptions _options;
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonRpcMessage>> _pending =
            new(StringComparer.Ordinal);
        private volatile bool _closed;

        public RpcSession(JsonRpcServerHost host, Stream stream, JsonRpcServerOptions options)
        {
            _host = host;
            _stream = stream;
            _options = options;
            ConnectedAt = DateTimeOffset.UtcNow;
        }

        public string? ClientId { get; private set; }

        public string? ClientVersion { get; private set; }

        public string? ProtocolVersion { get; private set; }

        public DateTimeOffset ConnectedAt { get; }

        public bool IsHandshaken { get; private set; }

        public int PendingRequestCount => _pending.Count;

        public JsonRpcSessionInfo ToInfo()
            => new(ClientId ?? string.Empty, ClientVersion, ProtocolVersion, ConnectedAt);

        public TaskCompletionSource<JsonRpcMessage> BeginRequest(string id)
        {
            var tcs = new TaskCompletionSource<JsonRpcMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = tcs;
            return tcs;
        }

        public void CancelRequest(string id) => _pending.TryRemove(id, out _);

        public async Task WriteAsync(JsonNode node, CancellationToken cancellationToken)
        {
            await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await JsonRpcFraming.WriteFrameAsync(_stream, node, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        public void RequestClose()
        {
            _closed = true;
            try
            {
                _stream.Dispose();
            }
            catch
            {
                // 忽略关闭异常。
            }
        }

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            var handshakeDeadline = DateTimeOffset.UtcNow + _options.HandshakeTimeout;
            try
            {
                while (!_closed && !cancellationToken.IsCancellationRequested)
                {
                    byte[]? frame;
                    if (!IsHandshaken)
                    {
                        var remaining = handshakeDeadline - DateTimeOffset.UtcNow;
                        if (remaining <= TimeSpan.Zero)
                        {
                            break;
                        }

                        using var timeoutCts = new CancellationTokenSource(remaining);
                        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                            cancellationToken,
                            timeoutCts.Token);
                        frame = await JsonRpcFraming.ReadFrameAsync(_stream, linked.Token).ConfigureAwait(false);
                    }
                    else
                    {
                        frame = await JsonRpcFraming.ReadFrameAsync(_stream, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    if (frame is null)
                    {
                        break;
                    }

                    var message = JsonRpcFraming.Decode(frame);
                    await HandleMessageAsync(message, cancellationToken).ConfigureAwait(false);
                }
            }
            catch
            {
                // 连接级错误统一在 finally 里清理。
            }
            finally
            {
                _closed = true;
                foreach (var id in _pending.Keys)
                {
                    if (_pending.TryRemove(id, out var tcs))
                    {
                        tcs.TrySetException(new InterconnectException(
                            InterconnectErrors.NativeRpcDisconnected,
                            "原生宿主连接已断开"));
                    }
                }

                _host.Unregister(this);
                RpcTrace.Mark($"会话已断开：{ClientId ?? "(未握手)"}");
                try
                {
                    await _stream.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                    // 忽略关闭异常。
                }
            }
        }

        private async Task HandleMessageAsync(JsonRpcMessage message, CancellationToken cancellationToken)
        {
            switch (message.Kind)
            {
                case JsonRpcMessageKind.Request:
                    await HandleRequestAsync(message, cancellationToken).ConfigureAwait(false);
                    break;
                case JsonRpcMessageKind.Response:
                    if (message.Id is not null && _pending.TryRemove(message.Id, out var tcs))
                    {
                        tcs.TrySetResult(message);
                    }

                    break;
                case JsonRpcMessageKind.Event:
                    if (message.Topic is not null)
                    {
                        _host.Notification?.Invoke(message.Topic, message.Params);
                    }

                    break;
            }
        }

        private async Task HandleRequestAsync(JsonRpcMessage message, CancellationToken cancellationToken)
        {
            if (message.Id is null || message.Method is null)
            {
                return;
            }

            if (message.Method == "system.handshake")
            {
                await HandleHandshakeAsync(message, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (!IsHandshaken)
            {
                await SendAsync(
                    JsonRpcFraming.EncodeError(
                        message.Id,
                        -32000,
                        "需要先完成 system.handshake",
                        new JsonObject { ["name"] = "HANDSHAKE_REQUIRED" }),
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            try
            {
                var result = await _host.DispatchAsync(message.Method, message.Params as JsonObject)
                    .ConfigureAwait(false);
                await SendAsync(JsonRpcFraming.EncodeResult(message.Id, result), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (InterconnectException ex)
            {
                await SendAsync(BuildError(message.Id, ex), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await SendAsync(
                    JsonRpcFraming.EncodeError(message.Id, -32603, ex.Message),
                    cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task HandleHandshakeAsync(JsonRpcMessage message, CancellationToken cancellationToken)
        {
            var parameters = message.Params as JsonObject;
            // HC 契约 §3.3 用 clientName；旧版原生 SDK 用 name，两者都要认。
            var name = ReadString(parameters?["clientName"]) ?? ReadString(parameters?["name"]) ?? string.Empty;
            name = name.Trim();

            if (name.Length == 0 || string.Equals(name, _options.ServerName, StringComparison.OrdinalIgnoreCase))
            {
                await SendAsync(
                    JsonRpcFraming.EncodeError(
                        message.Id!,
                        -32602,
                        "system.handshake 需要合法的 clientName",
                        new JsonObject { ["name"] = InterconnectErrors.InvalidParams }),
                    cancellationToken).ConfigureAwait(false);
                RequestClose();
                return;
            }

            var clientProtocol = ReadString(parameters?["protocolVersion"]) ?? _options.ProtocolVersion;

            // HC 契约 §3.3：协议版本不一致只告警，不拒绝握手。
            ClientId = name;
            ClientVersion = ReadString(parameters?["clientVersion"]) ?? ReadString(parameters?["version"]);
            ProtocolVersion = clientProtocol;
            IsHandshaken = true;
            _host.Register(this);

            await SendAsync(
                JsonRpcFraming.EncodeResult(message.Id!, new JsonObject
                {
                    ["protocolVersion"] = _options.ProtocolVersion,
                    ["serverName"] = _options.ServerName,
                    ["serverVersion"] = _options.ServerVersion,
                    ["clientName"] = name,
                    ["clientVersion"] = ClientVersion ?? string.Empty,
                    ["capabilities"] = new JsonArray(_options.Capabilities.Select(c => (JsonNode)c).ToArray()),
                    ["reused"] = false,
                }),
                cancellationToken).ConfigureAwait(false);

            RpcTrace.Mark($"会话已握手：{name} {ClientVersion} 协议 {ProtocolVersion}");
        }

        private static string? ReadString(JsonNode? node)
            => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

        private static JsonObject BuildError(string id, InterconnectException exception)
        {
            if (int.TryParse(exception.Code, out var numeric))
            {
                return JsonRpcFraming.EncodeError(id, numeric, exception.Message, exception.Data);
            }

            return JsonRpcFraming.EncodeError(
                id,
                -32000,
                exception.Message,
                new JsonObject { ["name"] = exception.Code, ["data"] = exception.Data });
        }

        private async Task SendAsync(JsonNode node, CancellationToken cancellationToken)
        {
            try
            {
                await WriteAsync(node, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                RequestClose();
            }
        }
    }
}
