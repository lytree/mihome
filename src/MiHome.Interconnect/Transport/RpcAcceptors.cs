using System.IO.Pipes;
using System.Threading.Channels;

namespace MiHome.Interconnect.Transport;

/// <summary>接入一条双向字节流（每条连接对应一个原生宿主会话）。</summary>
public interface IRpcAcceptor : IAsyncDisposable
{
    Task<Stream> AcceptAsync(CancellationToken cancellationToken);
}

/// <summary>Windows 命名管道接入器（HC 主链路）。</summary>
public sealed class NamedPipeAcceptor : IRpcAcceptor
{
    private readonly string _pipeName;
    private readonly int _maxInstances;

    public NamedPipeAcceptor(string pipeName, int maxInstances = 10)
    {
        // 契约里的端点是完整路径（\\.\pipe\...），NamedPipeServerStream 只收裸管道名。
        _pipeName = pipeName.StartsWith(@"\\.\pipe\", StringComparison.OrdinalIgnoreCase)
            ? pipeName[@"\\.\pipe\".Length..]
            : pipeName;
        _maxInstances = maxInstances;
    }

    public string PipeName => _pipeName;

    public async Task<Stream> AcceptAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("命名管道只在 Windows 上可用");
        }

        var server = new NamedPipeServerStream(
            _pipeName,
            PipeDirection.InOut,
            _maxInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);

        try
        {
            await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
            return server;
        }
        catch
        {
            await server.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>进程内接入器（测试用，真实帧格式不变）。</summary>
public sealed class InMemoryAcceptor : IRpcAcceptor
{
    private readonly Channel<Stream> _pending = Channel.CreateUnbounded<Stream>();

    public int PendingCount => _pending.Reader.Count;

    /// <summary>把一端交给服务端，另一端留给测试当原生宿主。</summary>
    public void Push(Stream stream) => _pending.Writer.TryWrite(stream);

    public async Task<Stream> AcceptAsync(CancellationToken cancellationToken)
    {
        return await _pending.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync()
    {
        _pending.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }
}
