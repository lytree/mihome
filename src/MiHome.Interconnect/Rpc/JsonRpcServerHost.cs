using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Transport;

namespace MiHome.Interconnect.Rpc;

/// <summary>服务端配置，默认值与逆向的主进程一致。</summary>
public sealed class JsonRpcServerOptions
{
    public string ServerName { get; init; } = InterconnectProtocol.ServerName;

    public string ServerVersion { get; init; } = "0.1.0";

    public string ProtocolVersion { get; init; } = InterconnectProtocol.Version;

    /// <summary>握手超时 + 请求默认超时。</summary>
    public int RequestTimeoutMs { get; init; } = InterconnectProtocol.Timeouts.Command;

    /// <summary>未指定 clientId 时使用的默认会话。</summary>
    public string DefaultClientId { get; init; } = InterconnectProtocol.DefaultClientId;

    /// <summary>已握手的保留 ID 不允许被新连接踢掉（防劫持）。</summary>
    public IReadOnlyCollection<string> ReservedClientIds { get; init; } =
        [InterconnectProtocol.DefaultClientId, InterconnectProtocol.HostClientId];
}

/// <summary>
/// JSON-RPC 服务端（移植自 packages/base/src/internal/ipc/JsonRpcServer.ts）：
/// 握手协议、会话表、方法分发、事件广播、双向调用、超时与保留 ID 防劫持。
/// </summary>
public sealed class JsonRpcServerHost : IAsyncDisposable
{
    private readonly JsonRpcServerOptions _options;
    private readonly IRpcAcceptor _acceptor;
    private readonly ConcurrentDictionary<string, Session> _sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<JsonNode?, string, Task<JsonNode?>>> _handlers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<string, JsonNode?, string, Task>> _eventHandlers = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _lifetime = new();

    private Task? _acceptLoop;

    public JsonRpcServerHost(JsonRpcServerOptions options, IRpcAcceptor acceptor)
    {
        _options = options;
        _acceptor = acceptor;
    }

    public bool IsListening { get; private set; }

    public event Action<bool>? ConnectionChanged;

    public event Action<string, bool>? ClientConnectionChanged;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (IsListening)
        {
            return;
        }

        IsListening = true;
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_lifetime.Token), CancellationToken.None);
        await Task.Yield();
    }

    public async Task StopAsync()
    {
        if (!IsListening)
        {
            return;
        }

        IsListening = false;
        await _lifetime.CancelAsync().ConfigureAwait(false);

        foreach (var session in _sessions.Values)
        {
            session.Close();
        }

        _sessions.Clear();
        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 正常停止
            }
        }
    }

    public void Handle(string method, Func<JsonNode?, string, Task<JsonNode?>> handler)
        => _handlers[method] = handler;

    public void OnEvent(string topic, Func<string, JsonNode?, string, Task> handler)
        => _eventHandlers[topic] = handler;

    /// <summary>广播事件；指定 clientId 时只发给该会话。</summary>
    public async Task EmitAsync(string topic, JsonNode? payload = null, string? clientId = null, CancellationToken cancellationToken = default)
    {
        if (clientId is not null)
        {
            if (_sessions.TryGetValue(clientId, out var session) && session.Handshaked)
            {
                await SendAsync(session, RpcEnvelope.Event(topic, payload), cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        foreach (var session in _sessions.Values.Where(s => s.Handshaked))
        {
            await SendAsync(session, RpcEnvelope.Event(topic, payload), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>服务端主动调用客户端（原生宿主会这样调用主进程）。</summary>
    public async Task<JsonNode?> CallAsync(
        string method,
        JsonNode? parameters = null,
        string? clientId = null,
        int? timeoutMs = null,
        CancellationToken cancellationToken = default)
    {
        var target = clientId ?? _options.DefaultClientId;
        if (!_sessions.TryGetValue(target, out var session))
        {
            throw new InterconnectException(
                InterconnectErrors.NativeRpcDisconnected,
                $"RPC call {method} failed: client {target} disconnected");
        }

        if (!session.Handshaked)
        {
            throw new InterconnectException(
                InterconnectErrors.NativeHostNotReady,
                $"RPC call {method} failed: client {target} handshake not complete");
        }

        var id = Guid.NewGuid().ToString("n");
        var completion = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Pending[id] = completion;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutMs ?? InterconnectMethods.TimeoutOf(method));
        using var registration = timeout.Token.Register(() =>
        {
            if (session.Pending.TryRemove(id, out _))
            {
                completion.TrySetException(new InterconnectException(
                    InterconnectErrors.NativeRpcTimeout, $"RPC call {method} timed out"));
            }
        });

        await SendAsync(session, RpcEnvelope.Request(id, method, parameters), CancellationToken.None).ConfigureAwait(false);
        return await completion.Task.ConfigureAwait(false);
    }

    public bool HasConnection(string? clientId = null)
    {
        var target = clientId ?? _options.DefaultClientId;
        return _sessions.TryGetValue(target, out var session) && session.Handshaked;
    }

    public bool IsHandshaked => _sessions.Values.Any(s => s.Handshaked);

    public IReadOnlyCollection<string> ConnectedClients => _sessions.Values.Where(s => s.Handshaked).Select(s => s.Id).ToArray();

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
            catch (Exception)
            {
                break;
            }

            var session = new Session(stream);
            _sessions[session.Id] = session;
            if (_sessions.Count == 1)
            {
                ConnectionChanged?.Invoke(true);
            }

            _ = Task.Run(() => RunSessionAsync(session, cancellationToken), CancellationToken.None);
        }
    }

    private async Task RunSessionAsync(Session session, CancellationToken serverToken)
    {
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(serverToken, session.Lifetime.Token);

        try
        {
            _ = EnforceHandshakeTimeoutAsync(session, sessionCts.Token);

            while (!sessionCts.IsCancellationRequested)
            {
                var message = await JsonRpcFraming.ReadAsync(session.Stream, sessionCts.Token).ConfigureAwait(false);
                if (message is null)
                {
                    break;
                }

                var decoded = RpcEnvelope.Decode(message);
                switch (decoded.Type)
                {
                    case RpcMessageType.Request:
                        await HandleRequestAsync(session, decoded, sessionCts.Token).ConfigureAwait(false);
                        break;
                    case RpcMessageType.Response:
                        session.Resolve(decoded);
                        break;
                    case RpcMessageType.Event when session.Handshaked:
                        await DispatchEventAsync(decoded.Method ?? string.Empty, decoded.Params, session.Id).ConfigureAwait(false);
                        break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 正常关闭
        }
        catch (Exception)
        {
            // 会话异常按断开处理
        }
        finally
        {
            RemoveSession(session);
        }
    }

    private async Task EnforceHandshakeTimeoutAsync(Session session, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(_options.RequestTimeoutMs, cancellationToken).ConfigureAwait(false);
            if (!session.Handshaked)
            {
                await session.CloseAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // 会话已握手或已断开
        }
    }

    private async Task HandleRequestAsync(Session session, RpcMessage request, CancellationToken cancellationToken)
    {
        var id = request.Id ?? string.Empty;
        var method = request.Method ?? string.Empty;

        if (method == InterconnectProtocol.HandshakeMethod)
        {
            var parameters = request.Params as JsonObject;
            var peerVersion = parameters?["protocolVersion"]?.ToString() ?? string.Empty;
            var clientName = parameters?["clientName"]?.ToString() ?? "unknown";

            if (!string.IsNullOrEmpty(peerVersion) && !string.Equals(peerVersion, _options.ProtocolVersion, StringComparison.Ordinal))
            {
                // 协议版本不一致仅告警（与上游一致）
            }

            session.CancelHandshakeTimer();
            // 同名会话重连：保留 ID 且已握手 → 拒绝（防劫持），否则踢旧连新
            if (_sessions.TryGetValue(clientName, out var existing) && existing != session)
            {
                if (existing.Handshaked && _options.ReservedClientIds.Contains(clientName))
                {
                    await SendAsync(session, RpcEnvelope.Failure(id, -32600, "Reserved client ID in use"), cancellationToken).ConfigureAwait(false);
                    await session.CloseAsync().ConfigureAwait(false);
                    return;
                }

                RemoveSession(existing);
                await existing.CloseAsync().ConfigureAwait(false);
            }

            _sessions.TryRemove(session.Id, out _);
            session.Id = clientName;
            session.Handshaked = true;
            _sessions[clientName] = session;

            await SendAsync(
                session,
                RpcEnvelope.Success(id, new JsonObject
                {
                    ["protocolVersion"] = _options.ProtocolVersion,
                    ["serverName"] = _options.ServerName,
                    ["serverVersion"] = _options.ServerVersion,
                    ["capabilities"] = new JsonArray("binary-channel", "interconnect-hosted-tools"),
                }),
                cancellationToken).ConfigureAwait(false);

            ClientConnectionChanged?.Invoke(clientName, true);
            return;
        }

        if (!session.Handshaked)
        {
            await SendAsync(session, RpcEnvelope.Failure(id, -32600, "Handshake required"), cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!_handlers.TryGetValue(method, out var handler))
        {
            await SendAsync(session, RpcEnvelope.Failure(id, -32601, $"Method not found: {method}"), cancellationToken).ConfigureAwait(false);
            return;
        }

        try
        {
            var result = await handler(request.Params, session.Id).ConfigureAwait(false);
            await SendAsync(session, RpcEnvelope.Success(id, result), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await SendAsync(session, RpcEnvelope.Failure(id, -32603, ex.Message), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task DispatchEventAsync(string topic, JsonNode? payload, string clientId)
    {
        foreach (var (pattern, handler) in _eventHandlers)
        {
            var matched = pattern == "*"
                || pattern == topic
                || (pattern.EndsWith(".*", StringComparison.Ordinal)
                    && topic.StartsWith(pattern[..^1], StringComparison.Ordinal));

            if (matched)
            {
                await handler(topic, payload, clientId).ConfigureAwait(false);
            }
        }
    }

    private async Task SendAsync(Session session, JsonNode message, CancellationToken cancellationToken)
    {
        if (session.IsClosed)
        {
            return;
        }

        await session.WriteLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (session.IsClosed)
            {
                return;
            }

            await JsonRpcFraming.WriteAsync(session.Stream, message, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            await session.CloseAsync().ConfigureAwait(false);
        }
        finally
        {
            session.WriteLock.Release();
        }
    }

    private void RemoveSession(Session session)
    {
        if (_sessions.TryGetValue(session.Id, out var tracked) && tracked == session)
        {
            _sessions.TryRemove(session.Id, out _);
        }

        session.RejectPending(new InterconnectException(
            InterconnectErrors.NativeRpcDisconnected, $"client {session.Id} disconnected"));

        if (session.Handshaked)
        {
            ClientConnectionChanged?.Invoke(session.Id, false);
        }

        if (_sessions.IsEmpty)
        {
            ConnectionChanged?.Invoke(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        await _acceptor.DisposeAsync().ConfigureAwait(false);
        _lifetime.Dispose();
    }

    private sealed class Session(Stream stream)
    {
        private int _closed;

        public string Id { get; set; } = "pending-" + Guid.NewGuid().ToString("n");

        public Stream Stream { get; } = stream;

        public SemaphoreSlim WriteLock { get; } = new(1, 1);

        public CancellationTokenSource Lifetime { get; } = new();

        public bool Handshaked { get; set; }

        public bool IsClosed => Volatile.Read(ref _closed) == 1;

        public ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> Pending { get; } =
            new(StringComparer.Ordinal);

        public void CancelHandshakeTimer()
        {
            // 握手超时任务在会话断开时随 Lifetime 取消，无需额外清理
        }

        public void Resolve(RpcMessage message)
        {
            var id = message.Id;
            if (id is null || !Pending.TryRemove(id, out var completion))
            {
                return;
            }

            if (message.Error is { } error)
            {
                completion.TrySetException(new InterconnectException(
                    error.Code.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    $"{error.Message} (code: {error.Code})"));
            }
            else
            {
                completion.TrySetResult(message.Result);
            }
        }

        public void RejectPending(Exception exception)
        {
            foreach (var (id, completion) in Pending)
            {
                if (Pending.TryRemove(id, out _))
                {
                    completion.TrySetException(exception);
                }
            }
        }

        public async Task CloseAsync()
        {
            if (Interlocked.Exchange(ref _closed, 1) == 1)
            {
                return;
            }

            await Lifetime.CancelAsync().ConfigureAwait(false);
            try
            {
                Stream.Dispose();
            }
            catch (Exception)
            {
                // 忽略关闭异常
            }
        }

        public void Close() => CloseAsync().GetAwaiter().GetResult();
    }
}
