using System.Collections.Concurrent;
using System.IO.Pipes;

namespace MiHome.Interconnect.SmartShare.Thrift;

/// <summary>
/// 一条能收发 Thrift 消息的连接。电脑管家侧是「自定义 AsyncNamedPipeTransport +
/// TBufferedTransport(16 KB) + TBinaryProtocol」的组合（A 级），这里把三层压成一个接口。
/// </summary>
public interface IThriftTransport : IAsyncDisposable
{
    bool IsConnected { get; }

    Task ConnectAsync(CancellationToken cancellationToken);

    Task WriteAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken);

    /// <summary>读取一条 Thrift 消息；流结束时返回 null。</summary>
    Task<ThriftMessage?> ReadMessageAsync(ThriftCodecOptions options, CancellationToken cancellationToken);
}

/// <summary>构造连接的工厂；连接池与单元测试都通过它注入（测试用内存流代替真实管道）。</summary>
public delegate Task<IThriftTransport> ThriftTransportFactory(string pipeName, CancellationToken cancellationToken);

/// <summary>Windows 命名管道 Thrift 传输（客户端方向：连到宿主）。</summary>
public sealed class NamedPipeThriftTransport : IThriftTransport
{
    private readonly string _pipeName;
    private readonly int _connectTimeoutMs;
    private NamedPipeClientStream? _pipe;
    private bool _disposed;

    public NamedPipeThriftTransport(string pipeName, int connectTimeoutMs = SmartShareProtocol.Timeouts.Connect)
    {
        _pipeName = NormalizePipeName(pipeName);
        _connectTimeoutMs = connectTimeoutMs;
    }

    public bool IsConnected => _pipe is { IsConnected: true };

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsConnected)
        {
            return;
        }

        var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_connectTimeoutMs);

        try
        {
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
            _pipe = pipe;
        }
        catch
        {
            // 连接超时/取消时管道从未交给调用方，必须在这里释放句柄
            pipe.Dispose();
            throw;
        }
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        var pipe = _pipe ?? throw new InterconnectException(
            SmartShareErrors.TransportFailed, $"Thrift pipe '{_pipeName}' is not connected");

        await pipe.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await pipe.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<ThriftMessage?> ReadMessageAsync(ThriftCodecOptions options, CancellationToken cancellationToken)
    {
        var pipe = _pipe ?? throw new InterconnectException(
            SmartShareErrors.TransportFailed, $"Thrift pipe '{_pipeName}' is not connected");

        return TBinaryCodec.ReadAsync(pipe, options, cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        _disposed = true;
        _pipe?.Dispose();
        _pipe = null;
        return ValueTask.CompletedTask;
    }

    /// <summary>允许传入裸名字或完整 <c>\\.\pipe\xxx</c>。</summary>
    internal static string NormalizePipeName(string pipeName)
        => pipeName.StartsWith(@"\\.\", StringComparison.Ordinal) ? pipeName[@"\\.\pipe\".Length..] : pipeName;
}

/// <summary>把任意双向流包成 Thrift 传输（单元测试 / Mock 宿主用）。</summary>
public sealed class StreamThriftTransport(Stream stream) : IThriftTransport
{
    private bool _disposed;

    public bool IsConnected => !_disposed && stream.CanRead;

    public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task WriteAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<ThriftMessage?> ReadMessageAsync(ThriftCodecOptions options, CancellationToken cancellationToken)
        => TBinaryCodec.ReadAsync(stream, options, cancellationToken);

    public ValueTask DisposeAsync()
    {
        _disposed = true;
        stream.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// 连接池（<c>RpcConnectionPool</c>）。逆向参数（A 级）：默认 4 条、上限 16、
/// 空闲连接复用、<c>IsHealthy</c> 失败即弃、<c>SemaphoreSlim</c> 限流、
/// **同一连接一次只能跑一个请求**（Thrift 是有序请求/响应对，不能并发）。
/// </summary>
public sealed class ThriftConnectionPool : IAsyncDisposable
{
    private readonly SemaphoreSlim _slots;
    private readonly ConcurrentBag<IThriftTransport> _idle = new();
    private readonly ThriftTransportFactory _factory;
    private readonly ThriftCodecOptions _options;
    private readonly int _connectTimeoutMs;
    private long _backoffUntil;
    private bool _disposed;

    public ThriftConnectionPool(
        string pipeName,
        ThriftTransportFactory? factory = null,
        int maxSize = SmartShareProtocol.DefaultPoolSize,
        ThriftCodecOptions? options = null,
        int connectTimeoutMs = SmartShareProtocol.Timeouts.Connect)
    {
        PipeName = NamedPipeThriftTransport.NormalizePipeName(pipeName);
        _factory = factory ?? ((name, ct) => CreatePipeTransportAsync(name, ct, connectTimeoutMs));
        _options = options ?? new ThriftCodecOptions();
        _connectTimeoutMs = connectTimeoutMs;
        _slots = new SemaphoreSlim(Math.Clamp(maxSize, 1, SmartShareProtocol.MaxPoolSize));
    }

    public string PipeName { get; }

    public ThriftCodecOptions Options => _options;

    public int IdleCount => _idle.Count;

    /// <summary>租用一条连接；释放（Dispose）时归还连接池。<paramref name="exclusiveItself"/> 由调用方负责独占。</summary>
    public async Task<ThriftLease> LeaseAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ThrowIfBackoffActive();

        await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            while (_idle.TryTake(out var idle))
            {
                if (idle.IsConnected)
                {
                    return new ThriftLease(idle, this);
                }

                await idle.DisposeAsync().ConfigureAwait(false);
            }

            var transport = await _factory(PipeName, cancellationToken).ConfigureAwait(false);
            return new ThriftLease(transport, this);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or ThriftException)
        {
            _slots.Release();
            MarkBackoff();
            throw new InterconnectException(
                SmartShareErrors.HostNotFound,
                $"SmartShare host pipe '{PipeName}' unavailable: {ex.Message}");
        }
        catch
        {
            _slots.Release();
            throw;
        }
    }

    /// <summary>连接失败后进入退避期（原生侧 30 s）。</summary>
    public void MarkBackoff()
        => Interlocked.Exchange(ref _backoffUntil, Environment.TickCount64 + SmartShareProtocol.Timeouts.ConnectionFailureBackoff);

    public bool IsInBackoff => Environment.TickCount64 < Interlocked.Read(ref _backoffUntil);

    private void ThrowIfBackoffActive()
    {
        if (IsInBackoff)
        {
            throw new InterconnectException(
                SmartShareErrors.HostNotFound,
                $"SmartShare host connection is in backoff (pipe '{PipeName}')");
        }
    }

    internal void Return(IThriftTransport transport)
    {
        if (!_disposed && transport.IsConnected)
        {
            _idle.Add(transport);
        }
        else
        {
            _ = transport.DisposeAsync();
        }

        ReleaseSlot();
    }

    /// <summary>归还一个并发额度（连接作废或释放租约时调用）。</summary>
    internal void ReleaseSlot()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _slots.Release();
        }
        catch (ObjectDisposedException)
        {
            // 池已释放，忽略
        }
        catch (SemaphoreFullException)
        {
            // 额度已满，说明租约被重复归还；忽略而不破坏池
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        while (_idle.TryTake(out var transport))
        {
            await transport.DisposeAsync().ConfigureAwait(false);
        }

        _slots.Dispose();
    }

    private static async Task<IThriftTransport> CreatePipeTransportAsync(string name, CancellationToken ct, int connectTimeoutMs)
    {
        var transport = new NamedPipeThriftTransport(name, connectTimeoutMs);
        await transport.ConnectAsync(ct).ConfigureAwait(false);
        return transport;
    }
}

/// <summary>一次连接租约：独占一条连接，Dispose 时归还。</summary>
public sealed class ThriftLease(IThriftTransport transport, ThriftConnectionPool pool) : IAsyncDisposable
{
    private bool _returned;

    public IThriftTransport Transport { get; } = transport;

    /// <summary>写一条消息。</summary>
    public Task WriteAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
        => Transport.WriteAsync(payload, cancellationToken);

    /// <summary>读一条消息；流结束返回 null。</summary>
    public Task<ThriftMessage?> ReadMessageAsync(CancellationToken cancellationToken)
        => Transport.ReadMessageAsync(pool.Options, cancellationToken);

    /// <summary>把连接判死（异常后不再归还）。</summary>
    public async ValueTask DiscardAsync()
    {
        _returned = true;
        await Transport.DisposeAsync().ConfigureAwait(false);
        pool.ReleaseSlot();
    }

    public ValueTask DisposeAsync()
    {
        if (_returned)
        {
            return ValueTask.CompletedTask;
        }

        _returned = true;
        pool.Return(Transport);
        return ValueTask.CompletedTask;
    }
}
