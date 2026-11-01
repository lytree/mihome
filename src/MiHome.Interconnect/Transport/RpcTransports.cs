using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Threading.Channels;

namespace MiHome.Interconnect.Transport;

/// <summary>服务端"接受连接"的抽象：每次调用返回一条与客户端配对的流。</summary>
public interface IRpcAcceptor : IAsyncDisposable
{
    Task<Stream> AcceptAsync(CancellationToken cancellationToken);
}

/// <summary>客户端"建立连接"的抽象。</summary>
public interface IRpcConnector : IAsyncDisposable
{
    Task<Stream> ConnectAsync(CancellationToken cancellationToken);
}

/// <summary>Windows 命名管道服务端（\\.\pipe\miclaw-interconnect-&lt;md5&gt;）。</summary>
public sealed class NamedPipeAcceptor : IRpcAcceptor
{
    private readonly string _pipeName;
    private bool _disposed;

    public NamedPipeAcceptor(string pipeName)
    {
        // 允许传入完整路径 "\\.\pipe\xxx" 或裸名字 "xxx"
        _pipeName = pipeName.StartsWith(@"\\.\", StringComparison.Ordinal)
            ? pipeName[@"\\.\pipe\".Length..]
            : pipeName;
    }

    public async Task<Stream> AcceptAsync(CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(NamedPipeAcceptor));
        }

        var pipe = new NamedPipeServerStream(
            _pipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.WriteThrough);

        try
        {
            await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
            return pipe;
        }
        catch
        {
            // 取消/停止时没有连接方接管这条服务端实例，必须释放
            pipe.Dispose();
            throw;
        }
    }

    public ValueTask DisposeAsync()
    {
        _disposed = true;
        return ValueTask.CompletedTask;
    }
}

/// <summary>Windows 命名管道客户端。</summary>
public sealed class NamedPipeConnector : IRpcConnector
{
    private readonly string _pipeName;

    public NamedPipeConnector(string pipeName)
    {
        _pipeName = pipeName.StartsWith(@"\\.\", StringComparison.Ordinal)
            ? pipeName[@"\\.\pipe\".Length..]
            : pipeName;
    }

    public async Task<Stream> ConnectAsync(CancellationToken cancellationToken)
    {
        var pipe = new NamedPipeClientStream(
            ".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);

        try
        {
            await pipe.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return pipe;
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>进程内传输：给 Mock 宿主 / 单元测试用，接口与服务端完全一致。</summary>
public sealed class InMemoryTransport : IAsyncDisposable
{
    private readonly Channel<Stream> _pending = Channel.CreateUnbounded<Stream>();
    private readonly ConcurrentBag<InMemoryDuplexStream> _streams = new();

    private InMemoryTransport()
    {
        Server = new InMemoryAcceptor(this);
        Client = new InMemoryConnector(this);
    }

    public IRpcAcceptor Server { get; }

    public IRpcConnector Client { get; }

    public static InMemoryTransport Create() => new();

    public ValueTask DisposeAsync()
    {
        _pending.Writer.TryComplete();
        while (_streams.TryTake(out var stream))
        {
            stream.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    private async Task<Stream> ConnectClientAsync(CancellationToken cancellationToken)
    {
        var pair = InMemoryDuplexStream.CreatePair();
        _streams.Add(pair.Server);
        _streams.Add(pair.Client);
        await _pending.Writer.WriteAsync(pair.Server, cancellationToken).ConfigureAwait(false);
        return pair.Client;
    }

    private async Task<Stream> AcceptServerAsync(CancellationToken cancellationToken)
    {
        await foreach (var stream in _pending.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            return stream;
        }

        throw new InvalidOperationException("RPC acceptor closed");
    }

    private sealed class InMemoryAcceptor(InMemoryTransport owner) : IRpcAcceptor
    {
        public Task<Stream> AcceptAsync(CancellationToken cancellationToken) => owner.AcceptServerAsync(cancellationToken);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class InMemoryConnector(InMemoryTransport owner) : IRpcConnector
    {
        public Task<Stream> ConnectAsync(CancellationToken cancellationToken) => owner.ConnectClientAsync(cancellationToken);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>内存双向流：写入落到对端读通道，Dispose 时向对端发送 EOF。</summary>
public sealed class InMemoryDuplexStream : Stream
{
    private readonly ChannelWriter<byte[]> _writeToPeer;
    private readonly ChannelReader<byte[]> _readFromPeer;

    private InMemoryDuplexStream(ChannelWriter<byte[]> writeToPeer, ChannelReader<byte[]> readFromPeer)
    {
        _writeToPeer = writeToPeer;
        _readFromPeer = readFromPeer;
    }

    private byte[] _current = [];
    private int _offset;
    private bool _completed;

    public static (InMemoryDuplexStream Server, InMemoryDuplexStream Client) CreatePair()
    {
        var toServer = Channel.CreateUnbounded<byte[]>();
        var toClient = Channel.CreateUnbounded<byte[]>();
        return (
            new InMemoryDuplexStream(toClient.Writer, toServer.Reader),
            new InMemoryDuplexStream(toServer.Writer, toClient.Reader));
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => await ReadAsync(buffer.AsMemory(offset, count), cancellationToken).ConfigureAwait(false);

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_current.Length == 0 || _offset >= _current.Length)
        {
            if (_completed || !await _readFromPeer.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return 0;
            }

            if (!_readFromPeer.TryRead(out var chunk) || chunk is null)
            {
                return 0;
            }

            _current = chunk;

            _offset = 0;
        }

        var take = Math.Min(buffer.Length, _current.Length - _offset);
        _current.AsSpan(_offset, take).CopyTo(buffer.Span);
        _offset += take;
        return take;
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        => _writeToPeer.WriteAsync(buffer.ToArray(), cancellationToken);

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count)
        => ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

    public override void Write(byte[] buffer, int offset, int count)
        => WriteAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_completed)
        {
            _completed = true;
            _writeToPeer.TryComplete();
        }

        base.Dispose(disposing);
    }
}
