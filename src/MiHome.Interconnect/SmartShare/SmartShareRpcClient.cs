using System.Text.Json.Nodes;

using MiHome.Interconnect.SmartShare.Thrift;

namespace MiHome.Interconnect.SmartShare;

/// <summary>SmartShare 客户端配置。</summary>
public sealed class SmartShareClientOptions
{
    /// <summary>目标管道；默认 <c>xpm2_mi_smart_share_host_thrift_v1</c>。<c>mi_pc_business_thrift</c> 也是同一个 IDL。</summary>
    public string PipeName { get; init; } = SmartShareProtocol.HostPipeName;

    /// <summary>连接池上限；原生默认 4（上限 16）。</summary>
    public int PoolSize { get; init; } = SmartShareProtocol.DefaultPoolSize;

    /// <summary>连接工厂；测试/Mock 注入内存流。</summary>
    public ThriftTransportFactory? TransportFactory { get; init; }

    /// <summary>重试次数；原生 <c>InvokeWithRetry(maxAttempts = 1)</c> 即默认不重试。</summary>
    public int MaxAttempts { get; init; } = 1;

    /// <summary>单次调用超时覆盖（毫秒）；为空时按 <see cref="SmartShareProtocol.TimeoutOf"/> 分级取值。</summary>
    public int? CallTimeoutOverrideMs { get; init; }

    /// <summary>
    /// 管道连接超时覆盖（毫秒）；为空时用 <see cref="SmartShareProtocol.Timeouts.Connect"/>（30 s）。
    /// 探活 / 快速降级场景传 <see cref="SmartShareProtocol.Timeouts.ProbeConnect"/>。
    /// </summary>
    public int? ConnectTimeoutOverrideMs { get; init; }

    public ThriftCodecOptions Codec { get; init; } = new();
}

/// <summary>
/// <c>smartshare.*</c> 客户端：把内层 JSON-RPC 信封塞进 <c>InvokeJson</c> 并解码返回值。
/// <para>
/// 正向调用形态（A 级，03 文档 §3.3）：Thrift 层 <c>InvokeJson(method:"Invoke", requestJson)</c>；
/// 内层 <c>{jsonrpc:"2.0", method:"smartshare.desktop.open", params, id}</c>。
/// 返回值是 Thrift <c>result</c> 结构的字段 0（string，已由 P-1 探针实测确认）。
/// </para>
/// </summary>
public sealed class SmartShareRpcClient : IAsyncDisposable
{
    private readonly SmartShareClientOptions _options;
    private readonly ThriftConnectionPool _pool;
    private int _sequence;

    public SmartShareRpcClient(SmartShareClientOptions? options = null)
    {
        _options = options ?? new SmartShareClientOptions();
        _pool = new ThriftConnectionPool(
            _options.PipeName,
            _options.TransportFactory,
            _options.PoolSize,
            _options.Codec,
            _options.ConnectTimeoutOverrideMs ?? SmartShareProtocol.Timeouts.Connect);
    }

    public string PipeName => _pool.PipeName;

    public bool IsInBackoff => _pool.IsInBackoff;

    /// <summary>连接就绪探测：<c>smartshare.debug.ping</c>。</summary>
    public async Task<bool> PingAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await InvokeAsync(SmartShareMethods.Ping, null, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (InterconnectException)
        {
            return false;
        }
    }

    /// <summary>调用一个 <c>smartshare.*</c> 方法，返回 <c>result</c>（失败时抛 <see cref="InterconnectException"/>）。</summary>
    public async Task<JsonNode?> InvokeAsync(
        string rpcMethod,
        JsonNode? parameters = null,
        CancellationToken cancellationToken = default)
    {
        var response = await InvokeResponseAsync(rpcMethod, parameters, cancellationToken).ConfigureAwait(false);
        if (!SmartShareEnvelope.IsSuccess(response))
        {
            throw new InterconnectException(
                SmartShareEnvelope.ExtractErrorCode(response),
                SmartShareEnvelope.ExtractErrorMessage(response),
                response.DeepClone());
        }

        return SmartShareEnvelope.ExtractResult(response)?.DeepClone();
    }

    /// <summary>调用方法但**不**做成功判定，返回原始内层响应（诊断页 / 兼容三种成功形状时用）。</summary>
    public Task<JsonObject> InvokeResponseAsync(
        string rpcMethod,
        JsonNode? parameters = null,
        CancellationToken cancellationToken = default)
    {
        var id = Interlocked.Increment(ref _sequence);
        var requestJson = SmartShareEnvelope.Request(rpcMethod, parameters, id).ToJsonString();
        return SendAsync(
            ThriftContract.BusinessInvokeMethod,
            requestJson,
            _options.CallTimeoutOverrideMs ?? SmartShareProtocol.TimeoutOf(rpcMethod),
            cancellationToken);
    }

    /// <summary>
    /// 直通模式：对于挂在 <c>mi_pc_business_thrift</c> 上的方法，Thrift 第一个参数是**真实业务方法名**
    /// （不是 <c>"Invoke"</c>），见 03 文档 §3.7。
    /// </summary>
    public Task<JsonObject> InvokeBusinessAsync(
        string rpcMethod,
        JsonNode? parameters = null,
        CancellationToken cancellationToken = default)
    {
        var id = Interlocked.Increment(ref _sequence);
        var requestJson = SmartShareEnvelope.Request(rpcMethod, parameters, id).ToJsonString();
        return SendAsync(
            rpcMethod,
            requestJson,
            _options.CallTimeoutOverrideMs ?? SmartShareProtocol.TimeoutOf(rpcMethod),
            cancellationToken);
    }

    private async Task<JsonObject> SendAsync(
        string thriftMethod,
        string requestJson,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        Exception? lastError = null;
        var attempts = Math.Max(1, _options.MaxAttempts);

        for (var attempt = 0; attempt < attempts; attempt++)
        {
            try
            {
                return await SendOnceAsync(thriftMethod, requestJson, timeoutMs, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ThriftException or TimeoutException or OperationCanceledException
                                       && !cancellationToken.IsCancellationRequested)
            {
                lastError = ex;
                _pool.MarkBackoff();

                if (attempt + 1 >= attempts)
                {
                    break;
                }

                await Task.Delay(Math.Min(100 * (attempt + 1), 1_000), cancellationToken).ConfigureAwait(false);
            }
        }

        throw lastError switch
        {
            OperationCanceledException => new InterconnectException(
                InterconnectErrors.NativeRpcTimeout, $"SmartShare call '{thriftMethod}' timed out"),
            ThriftException thrift => new InterconnectException(
                SmartShareErrors.TransportFailed, $"SmartShare thrift error: {thrift.Message}"),
            _ => new InterconnectException(
                SmartShareErrors.TransportFailed,
                $"SmartShare call '{thriftMethod}' failed: {lastError?.Message ?? "unknown transport error"}"),
        };
    }

    private async Task<JsonObject> SendOnceAsync(
        string thriftMethod,
        string requestJson,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        await using var lease = await _pool.LeaseAsync(cancellationToken).ConfigureAwait(false);

        var sequenceId = Interlocked.Increment(ref _sequence);
        var payload = TBinaryCodec.EncodeInvokeJson(thriftMethod, requestJson, sequenceId, _options.Codec);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutMs);

        try
        {
            await lease.WriteAsync(payload, timeout.Token).ConfigureAwait(false);

            var reply = await lease.ReadMessageAsync(timeout.Token).ConfigureAwait(false);
            if (reply is null)
            {
                throw new InterconnectException(
                    InterconnectErrors.NativeRpcDisconnected, "SmartShare host closed the pipe");
            }

            if (reply.Type == ThriftMessageType.Exception)
            {
                throw new InterconnectException(
                    SmartShareErrors.CommandFailed,
                    reply.ExceptionMessage ?? "SmartShare thrift application exception");
            }

            if (reply.Type != ThriftMessageType.Reply)
            {
                throw new ThriftException($"Unexpected Thrift reply type {reply.Type}");
            }

            return SmartShareEnvelope.ParseResponse(reply.GetString(0));
        }
        catch
        {
            await lease.DiscardAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async ValueTask DisposeAsync() => await _pool.DisposeAsync().ConfigureAwait(false);
}
