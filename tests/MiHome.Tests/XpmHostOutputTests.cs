using MiHome.Interconnect.Xpm;
using Xunit;

namespace MiHome.Tests;

public sealed class XpmHostOutputTests
{
    [Fact]
    public async Task DrainOutput_ReadsFixedChunksWithoutBufferingToEnd()
    {
        var reader = new ChunkOnlyTextReader();

        await XpmSmartShareClient.DrainOutputAsync(reader);

        Assert.Equal(3, reader.ReadCalls);
        Assert.InRange(reader.MaxBufferLength, 1, 4096);
        Assert.Equal(0, reader.ReadToEndCalls);
        Assert.Equal(0, reader.ReadToEndAsyncCalls);
    }

    [Fact]
    public async Task DrainOutput_IgnoresPipeFailureAfterHostExit()
    {
        var reader = new ChunkOnlyTextReader { Failure = new IOException("pipe closed") };

        await XpmSmartShareClient.DrainOutputAsync(reader);

        Assert.Equal(1, reader.ReadCalls);
    }

    private sealed class ChunkOnlyTextReader : TextReader
    {
        public int ReadCalls { get; private set; }

        public int MaxBufferLength { get; private set; }

        public int ReadToEndCalls { get; private set; }

        public int ReadToEndAsyncCalls { get; private set; }

        public Exception? Failure { get; init; }

        public override Task<int> ReadAsync(char[] buffer, int index, int count)
        {
            ReadCalls++;
            MaxBufferLength = Math.Max(MaxBufferLength, count);
            if (Failure is not null)
            {
                return Task.FromException<int>(Failure);
            }

            return Task.FromResult(ReadCalls <= 2 ? Math.Min(count, 128) : 0);
        }

        public override string ReadToEnd()
        {
            ReadToEndCalls++;
            throw new NotSupportedException("排空宿主输出不得一次性读到结尾");
        }

        public override Task<string> ReadToEndAsync()
        {
            ReadToEndAsyncCalls++;
            throw new NotSupportedException("排空宿主输出不得一次性读到结尾");
        }
    }
}
