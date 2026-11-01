using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Interconnect.SmartShare.Thrift;

namespace MiHome.Interconnect.SmartShare;

/// <summary>回调服务配置。</summary>
public sealed class SmartShareCallbackOptions
{
    /// <summary>管道名（不含 <c>\\.\pipe\</c> 前缀）；用 <see cref="SmartShareProtocol.GetCallbackPipeName"/> 生成。</summary>
    public required string PipeName { get; init; }

    /// <summary>同时侦听的服务端实例数（原生 16）。</summary>
    public int Instances { get; init; } = SmartShareProtocol.CallbackServerInstances;

    /// <summary>
    /// 期望的回调 token（<c>mi_pc_ui_business_callback_thrift</c> 专用）。
    /// 为 null 时不校验（<c>xpm2_mi_smart_share_callback_thrift_*</c> 那条管道没有 token）。
    /// </summary>
    public string? CallbackToken { get; init; }

    /// <summary>是否对事件回 Thrift Reply（IDL 的 <c>void OnJsonEvent</c> 正常路径需要回空结果）。</summary>
    public bool ReplyToEvents { get; init; } = true;

    public ThriftCodecOptions Codec { get; init; } = new();
}

/// <summary>一条回调事件（已从两种负载形状归一化）。</summary>
public sealed record SmartShareCallbackEvent(string Method, JsonNode? Payload, string RawJson, string? CallbackToken);

/// <summary>
/// 反向回调服务：本进程当**服务端**，宿主反向连上来推事件。
/// <para>
/// 逆向依据（A 级，03 文档 §3.4）：
/// <c>xpm2_mi_smart_share_callback_thrift_pcm2_{pid}_{nonce}</c>（16 实例、OnlyLocalClients、无 token）；
/// <c>mi_pc_ui_business_callback_thrift_{pid}_{nonce}</c>（同样 16 实例 + <c>callbackToken</c> 校验，
/// 失配时原生打印 <c>Business callback dropped: token mismatch</c> 并丢弃）。
/// </para>
/// </summary>
public sealed class SmartShareCallbackServer : IAsyncDisposable
{
    private readonly SmartShareCallbackOptions _options;
    private readonly ConcurrentDictionary<long, Task> _handlers = new();
    private readonly ConcurrentBag<NamedPipeServerStream> _servers = new();
    private CancellationTokenSource? _lifetime;
    private Task? _acceptLoop;
    private long _connectionCount;
    private long _receivedCount;
    private long _droppedByTokenMismatch;
    private bool _disposed;

    public SmartShareCallbackServer(SmartShareCallbackOptions options)
    {
        _options = options;
    }

    /// <summary>完整端点（注册时提交给宿主的 <c>endpoint</c> 字段）。</summary>
    public string Endpoint => $@"\\.\pipe\{_options.PipeName}";

    public string PipeName => _options.PipeName;

    /// <summary>已分发的回调事件。</summary>
    public event Action<SmartShareCallbackEvent>? EventReceived;

    /// <summary>因 token 失配被丢弃的次数（对应原生的 <c>Business callback dropped: token mismatch</c>）。</summary>
    public long DroppedByTokenMismatch => Interlocked.Read(ref _droppedByTokenMismatch);

    /// <summary>收到的事件总数（含被丢弃的）。</summary>
    public long ReceivedCount => Interlocked.Read(ref _receivedCount);

    public bool IsListening => _lifetime is not null && !_lifetime.IsCancellationRequested;

    /// <summary>创建「互联事件」回调服务（无 token）。</summary>
    public static SmartShareCallbackServer CreateEventServer(
        int processId = 0,
        string? nonce = null,
        ThriftCodecOptions? codec = null)
    {
        processId = processId == 0 ? Environment.ProcessId : processId;
        return new SmartShareCallbackServer(new SmartShareCallbackOptions
        {
            PipeName = SmartShareProtocol.GetCallbackPipeName(processId, nonce ?? SmartShareProtocol.CreateNonce()),
            Codec = codec ?? new ThriftCodecOptions(),
        });
    }

    /// <summary>创建「业务事件」回调服务（带 <c>callbackToken</c> 校验）。</summary>
    public static SmartShareCallbackServer CreateBusinessServer(
        string callbackToken,
        int processId = 0,
        string? nonce = null,
        ThriftCodecOptions? codec = null)
    {
        processId = processId == 0 ? Environment.ProcessId : processId;
        return new SmartShareCallbackServer(new SmartShareCallbackOptions
        {
            PipeName = SmartShareProtocol.GetBusinessCallbackPipeName(processId, nonce ?? SmartShareProtocol.CreateNonce()),
            CallbackToken = callbackToken,
            Codec = codec ?? new ThriftCodecOptions(),
        });
    }

    /// <summary>开始侦听；返回后即可把 <see cref="Endpoint"/> 注册给宿主。</summary>
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_lifetime is not null)
        {
            return Task.CompletedTask;
        }

        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _lifetime.Token;

        // 先建好第一条服务端实例，确保 StartAsync 返回时管道已存在（注册时宿主会立刻连接）。
        var first = CreateServer();
        _servers.Add(first);
        _acceptLoop = Task.Run(() => AcceptLoopAsync(first, token), CancellationToken.None);
        return Task.CompletedTask;
    }

    private NamedPipeServerStream CreateServer()
        => new(
            _options.PipeName,
            PipeDirection.InOut,
            Math.Clamp(_options.Instances, 1, 254),
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.WriteThrough | PipeOptions.CurrentUserOnly);

    private async Task AcceptLoopAsync(NamedPipeServerStream current, CancellationToken cancellationToken)
    {
        var server = current;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                // 立刻再造一条，保持 16 实例的并行接受能力
                var next = CreateServer();
                _servers.Add(next);
                _ = Task.Run(() => AcceptLoopAsync(next, cancellationToken), CancellationToken.None);

                var id = Interlocked.Increment(ref _connectionCount);
                var handler = Task.Run(() => HandleConnectionAsync(server, cancellationToken), CancellationToken.None);
                _handlers[id] = handler;
                _ = handler.ContinueWith(t => _handlers.TryRemove(id, out _), TaskScheduler.Default);

                server = next;
            }
        }
        catch (OperationCanceledException)
        {
            // 正常停止
        }
        catch (ObjectDisposedException)
        {
            // 正常停止
        }
        catch (IOException)
        {
            // 管道被关闭，忽略
        }
    }

    private async Task HandleConnectionAsync(NamedPipeServerStream server, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested && server.IsConnected)
            {
                var message = await TBinaryCodec.ReadAsync(server, _options.Codec, cancellationToken).ConfigureAwait(false);
                if (message is null)
                {
                    break;
                }

                var eventJson = message.GetString(0);
                if (string.IsNullOrEmpty(eventJson))
                {
                    // 兼容：极少数实现把负载放在字段 1
                    eventJson = message.GetString(1);
                }

                if (_options.ReplyToEvents && message.Type != ThriftMessageType.Oneway)
                {
                    var reply = TBinaryCodec.EncodeReply(message.Name, message.SequenceId, null, _options.Codec);
                    await server.WriteAsync(reply, cancellationToken).ConfigureAwait(false);
                    await server.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                if (!string.IsNullOrEmpty(eventJson))
                {
                    DispatchEvent(eventJson);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 正常停止
        }
        catch (Exception ex) when (ex is IOException or ThriftException or ObjectDisposedException)
        {
            // 连接断开：不影响其它实例
        }
        finally
        {
            await server.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 处理一条事件负载：解析 → token 校验 → 分发。
    /// <para>
    /// 两种负载形状都支持：<c>{method, params}</c>（smartshare 回调）与
    /// <c>{callbackToken, method, response}</c>（ui-business 回调）。
    /// </para>
    /// </summary>
    /// <returns>是否已分发（false = token 失配或负载非法被丢弃）。</returns>
    public bool DispatchEvent(string eventJson)
    {
        Interlocked.Increment(ref _receivedCount);

        JsonObject? payload;
        try
        {
            payload = JsonNode.Parse(eventJson) as JsonObject;
        }
        catch (JsonException)
        {
            return false;
        }

        if (payload is null)
        {
            return false;
        }

        var token = payload["callbackToken"] is JsonValue tokenValue ? tokenValue.ToString() : null;
        if (_options.CallbackToken is not null && !string.Equals(_options.CallbackToken, token, StringComparison.Ordinal))
        {
            Interlocked.Increment(ref _droppedByTokenMismatch);
            return false;
        }

        var method = payload["method"] is JsonValue methodValue ? methodValue.ToString() : string.Empty;
        if (string.IsNullOrEmpty(method))
        {
            return false;
        }

        var body = payload["params"] ?? payload["response"] ?? new JsonObject();
        EventReceived?.Invoke(new SmartShareCallbackEvent(method, body?.DeepClone(), eventJson, token));
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_lifetime is not null)
        {
            await _lifetime.CancelAsync().ConfigureAwait(false);
        }

        while (_servers.TryTake(out var server))
        {
            try
            {
                server.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // 忽略
            }
        }

        var tasks = _handlers.Values.ToArray();
        _handlers.Clear();
        if (_acceptLoop is not null)
        {
            tasks = [.. tasks, _acceptLoop];
        }

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // 关闭期异常忽略
        }

        _lifetime?.Dispose();
        _lifetime = null;
        _acceptLoop = null;
    }
}
