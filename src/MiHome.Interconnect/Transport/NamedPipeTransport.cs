using System.Threading.Channels;

namespace MiHome.Interconnect.Transport;

/// <summary>
/// 内存双向流：写入落到对端读通道，Dispose 时向对端发送 EOF。
/// <para>
/// 只为让「原生宿主 ←→ 本端」这条链路能在单测里跑真实的帧格式，不引入真实命名管道。
/// </para>
/// </summary>
public sealed class InMemoryDuplexStream : Stream
{
    private readonly ChannelWriter<byte[]> _writeToPeer;
    private readonly ChannelReader<byte[]> _readFromPeer;
    private byte[] _current = [];
    private int _offset;
    private bool _completed;

    private InMemoryDuplexStream(ChannelWriter<byte[]> writeToPeer, ChannelReader<byte[]> readFromPeer)
    {
        _writeToPeer = writeToPeer;
        _readFromPeer = readFromPeer;
    }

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
