using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Transport;

namespace MiHome.Interconnect.Rpc;

/// <summary>客户端配置（移植自 JsonRpcBridge.ts 的选项）。</summary>
public sealed class JsonRpcClientOptions
{
    public string ClientName { get; init; } = "miclaw-desktop-main";

    public string ClientVersion { get; init; } = "0.1.0";

    public string ProtocolVersion { get; init; } = InterconnectProtocol.Version;

    public IReadOnlyList<string> Capabilities { get; init; } = ["binary-channel"];

    public int HandshakeTimeoutMs { get; init; } = InterconnectProtocol.Timeouts.Command;

    public int DefaultCallTimeoutMs { get; init; } = InterconnectProtocol.Timeouts.Command;

    public bool AutoReconnect { get; init; } = true;

    public int ReconnectMaxRetries { get; init; } = 5;

    public IReadOnlyList<int> ReconnectDelaysMs { get; init; } = [1_000, 2_000, 5_000, 10_000, 30_000];

    public int ReconnectMaxDurationMs { get; init; } = 5 * 60_000;
}

/// <summary>
/// JSON-RPC 客户端（移植自 JsonRpcBridge.ts）：握手、双向调用、断线重连（退避）。
/// </summary>
public sealed class JsonRpcClientLink : IAsyncDisposable
{
    private readonly JsonRpcClientOptions _options;
    private readonly IRpcConnector _connector;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> _pending = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<JsonNode?, Task<JsonNode?>>> _handlers = new(StringComparer.Ordinal);

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private CancellationTokenSource _lifetime = new();
    private Stream? _stream;
    private Task? _readLoop;
    private int _reconnectAttempt;
    private long _reconnectWindowStart;
    private bool _stopped;

    public JsonRpcClientLink(JsonRpcClientOptions options, IRpcConnector connector)
    {
        _options = options;
        _connector = connector;
    }

    public bool IsConnected { get; private set; }

    public bool IsHandshaked { get; private set; }

    /// <summary>服务端推送的事件（topic + payload）。</summary>
    public event Func<string, JsonNode?, Task>? Notification;

    public event Action<bool>? ConnectionChanged;

    public event Action? Reconnected;

    public void Handle(string method, Func<JsonNode?, Task<JsonNode?>> handler) => _handlers[method] = handler;

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        await _connectLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsConnected)
            {
                return;
            }

            _stopped = false;
            if (_lifetime.IsCancellationRequested)
            {
                _lifetime.Dispose();
                _lifetime = new CancellationTokenSource();
            }

            var stream = await _connector.ConnectAsync(cancellationToken).ConfigureAwait(false);
            _stream = stream;
            IsConnected = true;
            _readLoop = Task.Run(() => ReadLoopAsync(stream, _lifetime.Token), CancellationToken.None);

            try
            {
                await HandshakeAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // 握手失败必须回滚连接状态，否则下一次 ConnectAsync 会误以为已连接而直接返回
                IsHandshaked = false;
                IsConnected = false;
                _stream = null;
                try
                {
                    stream.Dispose();
                }
                catch (Exception)
                {
                    // 忽略关闭异常
                }

                throw;
            }

            ConnectionChanged?.Invoke(true);
        }
        finally
        {
            _connectLock.Release();
        }
    }

    public async Task<JsonNode?> CallAsync(
        string method,
        JsonNode? parameters = null,
        int? timeoutMs = null,
        CancellationToken cancellationToken = default)
    {
        if (_stopped)
        {
            throw new InterconnectException(InterconnectErrors.NativeRpcDisconnected, $"Bridge stopped: cannot call {method}");
        }

        if (_stream is null || !IsHandshaked)
        {
            throw new InterconnectException(
                InterconnectErrors.NativeHostNotReady, $"RPC call {method} failed: handshake not complete");
        }

        var id = Guid.NewGuid().ToString("n");
        var completion = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = completion;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutMs ?? InterconnectMethods.TimeoutOf(method));
        using var registration = timeout.Token.Register(() =>
        {
            if (_pending.TryRemove(id, out _))
            {
                completion.TrySetException(new InterconnectException(
                    InterconnectErrors.NativeRpcTimeout, $"RPC call {method} timed out"));
            }
        });

        try
        {
            await SendAsync(RpcEnvelope.Request(id, method, parameters), CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // 发送失败时 pending 条目必须立即移除，否则要等到超时才清理
            _pending.TryRemove(id, out _);
            throw;
        }

        return await completion.Task.ConfigureAwait(false);
    }

    public async Task SendAsync(JsonNode message, CancellationToken cancellationToken = default)
    {
        var stream = _stream;
        if (stream is null)
        {
            throw new InterconnectException(InterconnectErrors.NativeRpcDisconnected, "RPC connection closed");
        }

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await JsonRpcFraming.WriteAsync(stream, message, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task HandshakeAsync(CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid().ToString("n");
        var completion = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = completion;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.HandshakeTimeoutMs);
        using var registration = timeout.Token.Register(() =>
        {
            if (_pending.TryRemove(id, out _))
            {
                completion.TrySetException(new InterconnectException(
                    InterconnectErrors.NativeRpcTimeout, "Handshake timed out"));
            }
        });

        await SendAsync(
            RpcEnvelope.Request(id, InterconnectProtocol.HandshakeMethod, new JsonObject
            {
                ["protocolVersion"] = _options.ProtocolVersion,
                ["clientName"] = _options.ClientName,
                ["clientVersion"] = _options.ClientVersion,
                ["capabilities"] = new JsonArray(_options.Capabilities.Select(c => (JsonNode)c!).ToArray()),
            }),
            cancellationToken).ConfigureAwait(false);

        await completion.Task.ConfigureAwait(false);
        IsHandshaked = true;
    }

    private async Task ReadLoopAsync(Stream stream, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var message = await JsonRpcFraming.ReadAsync(stream, cancellationToken).ConfigureAwait(false);
                if (message is null)
                {
                    break;
                }

                var decoded = RpcEnvelope.Decode(message);
                switch (decoded.Type)
                {
                    case RpcMessageType.Response:
                        Resolve(decoded);
                        break;
                    case RpcMessageType.Event:
                        await DispatchAsync(decoded.Method ?? string.Empty, decoded.Params).ConfigureAwait(false);
                        break;
                    case RpcMessageType.Request:
                        await HandleServerRequestAsync(decoded).ConfigureAwait(false);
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
            // 连接异常按断开处理
        }
        finally
        {
            await HandleDisconnectedAsync().ConfigureAwait(false);
        }
    }

    private async Task HandleServerRequestAsync(RpcMessage request)
    {
        var id = request.Id ?? string.Empty;
        var method = request.Method ?? string.Empty;

        if (!_handlers.TryGetValue(method, out var handler))
        {
            await SendAsync(RpcEnvelope.Failure(id, -32601, $"Method not found: {method}"), CancellationToken.None).ConfigureAwait(false);
            return;
        }

        try
        {
            var result = await handler(request.Params).ConfigureAwait(false);
            await SendAsync(RpcEnvelope.Success(id, result), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await SendAsync(RpcEnvelope.Failure(id, -32603, ex.Message), CancellationToken.None).ConfigureAwait(false);
        }
    }

    private Task DispatchAsync(string topic, JsonNode? payload)
        => Notification is null ? Task.CompletedTask : Notification(topic, payload);

    private void Resolve(RpcMessage message)
    {
        var id = message.Id;
        if (id is null || !_pending.TryRemove(id, out var completion))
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

    private async Task HandleDisconnectedAsync()
    {
        IsHandshaked = false;
        IsConnected = false;

        var stream = Interlocked.Exchange(ref _stream, null);
        stream?.Dispose();

        foreach (var (id, completion) in _pending)
        {
            if (_pending.TryRemove(id, out _))
            {
                completion.TrySetException(new InterconnectException(
                    InterconnectErrors.NativeRpcDisconnected, "Connection closed"));
            }
        }

        ConnectionChanged?.Invoke(false);

        if (_stopped || !_options.AutoReconnect)
        {
            return;
        }

        await ScheduleReconnectAsync().ConfigureAwait(false);
    }

    private async Task ScheduleReconnectAsync()
    {
        if (_reconnectWindowStart == 0)
        {
            _reconnectWindowStart = Environment.TickCount64;
        }

        if (Environment.TickCount64 - _reconnectWindowStart >= _options.ReconnectMaxDurationMs
            || (_options.ReconnectMaxRetries >= 0 && _reconnectAttempt >= _options.ReconnectMaxRetries))
        {
            _reconnectAttempt = 0;
            _reconnectWindowStart = 0;
            return;
        }

        var delay = _options.ReconnectDelaysMs.Count == 0
            ? 30_000
            : _options.ReconnectDelaysMs[Math.Min(_reconnectAttempt, _options.ReconnectDelaysMs.Count - 1)];
        _reconnectAttempt++;

        try
        {
            await Task.Delay(delay, _lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            await ConnectAsync(_lifetime.Token).ConfigureAwait(false);
            _reconnectAttempt = 0;
            _reconnectWindowStart = 0;
            Reconnected?.Invoke();
        }
        catch (Exception)
        {
            await ScheduleReconnectAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stopped = true;
        await _lifetime.CancelAsync().ConfigureAwait(false);
        _stream?.Dispose();
        _stream = null;

        if (_readLoop is not null)
        {
            try
            {
                await _readLoop.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 忽略
            }
        }

        IsHandshaked = false;
        IsConnected = false;
        await _connector.DisposeAsync().ConfigureAwait(false);
        _lifetime.Dispose();
        _writeLock.Dispose();
        _connectLock.Dispose();
    }
}
