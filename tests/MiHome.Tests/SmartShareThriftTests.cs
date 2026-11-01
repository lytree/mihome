using System.Buffers.Binary;
using System.IO;
using System.Text.Json.Nodes;
using MiHome.Interconnect.SmartShare;
using MiHome.Interconnect.SmartShare.Thrift;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// SmartShare（小米电脑管家）Thrift 编解码测试：
/// 严格/旧式消息头往返、字段类型、4 MiB 上限、未知字段跳过、TApplicationException。
/// 依据 <c>docs/xiaomipcmanager/03-smartshare-rpc.md</c> §3.1/§3.2 与 P-1 探针实测。
/// </summary>
public class SmartShareThriftTests
{
    [Fact]
    public async Task InvokeJson_RoundTripsStrictHeaderAndTwoStringFields()
    {
        var bytes = TBinaryCodec.EncodeInvokeJson("Invoke", """{"jsonrpc":"2.0","method":"smartshare.debug.ping","id":1}""");

        Assert.Equal(0x80, bytes[0]);
        Assert.Equal(0x01, bytes[1]);

        var message = await ReadAsync(bytes);

        Assert.Equal(ThriftMessageType.Call, message.Type);
        Assert.Equal(ThriftContract.InvokeJson, message.Name);
        Assert.Equal(1, message.SequenceId);
        Assert.Equal("Invoke", message.GetString(1));
        Assert.Equal("""{"jsonrpc":"2.0","method":"smartshare.debug.ping","id":1}""", message.GetString(2));
    }

    [Fact]
    public async Task Read_SupportsLegacyNonStrictHeader()
    {
        var buffer = new MemoryStream();
        TBinaryCodec.WriteMessageBegin(buffer, ThriftContract.InvokeJson, ThriftMessageType.Reply, 42, strict: false);
        TBinaryCodec.WriteField(buffer, new ThriftField(0, ThriftType.String, """{"ok":true}"""));
        buffer.WriteByte(ThriftType.Stop);

        var message = await ReadAsync(buffer.ToArray());

        Assert.Equal(ThriftContract.InvokeJson, message.Name);
        Assert.Equal(ThriftMessageType.Reply, message.Type);
        Assert.Equal(42, message.SequenceId);
        Assert.Equal("""{"ok":true}""", message.GetString(0));
    }

    [Fact]
    public async Task Read_DecodesApplicationException()
    {
        var buffer = new MemoryStream();
        TBinaryCodec.WriteMessageBegin(buffer, ThriftContract.InvokeJson, ThriftMessageType.Exception, 3);
        TBinaryCodec.WriteField(buffer, new ThriftField(1, ThriftType.String, "boom"));
        TBinaryCodec.WriteField(buffer, new ThriftField(2, ThriftType.I32, 6));
        buffer.WriteByte(ThriftType.Stop);

        var message = await ReadAsync(buffer.ToArray());

        Assert.Equal(ThriftMessageType.Exception, message.Type);
        Assert.Equal("boom", message.ExceptionMessage);
        Assert.Equal(6, message.ExceptionType);
    }

    [Fact]
    public async Task Read_DecodesScalarFieldTypes()
    {
        var buffer = new MemoryStream();
        TBinaryCodec.WriteMessageBegin(buffer, "probe", ThriftMessageType.Reply, 9);
        TBinaryCodec.WriteField(buffer, new ThriftField(1, ThriftType.I32, 7));
        TBinaryCodec.WriteField(buffer, new ThriftField(2, ThriftType.I64, 1_234_567_890_123L));
        TBinaryCodec.WriteField(buffer, new ThriftField(3, ThriftType.Bool, true));
        TBinaryCodec.WriteField(buffer, new ThriftField(4, ThriftType.Byte, 0x7F));
        TBinaryCodec.WriteField(buffer, new ThriftField(5, ThriftType.I16, (short)17));
        buffer.WriteByte(ThriftType.Stop);

        var message = await ReadAsync(buffer.ToArray());

        Assert.Equal(7, message.GetInt32(1));
        Assert.Equal(1_234_567_890_123L, message.Fields.Single(f => f.Id == 2).Value);
        Assert.True((bool)message.Fields.Single(f => f.Id == 3).Value!);
        Assert.Equal((byte)0x7F, message.Fields.Single(f => f.Id == 4).Value);
        Assert.Equal((short)17, message.Fields.Single(f => f.Id == 5).Value);
    }

    [Fact]
    public async Task Read_SkipsUnknownStructFieldWithoutBreakingFollowingFields()
    {
        var buffer = new MemoryStream();
        TBinaryCodec.WriteMessageBegin(buffer, "probe", ThriftMessageType.Reply, 1);

        // 字段 3：未知结构体（宿主新增字段时不能整体失败）
        buffer.WriteByte(ThriftType.Struct);
        WriteI16(buffer, 3);
        TBinaryCodec.WriteField(buffer, new ThriftField(1, ThriftType.String, "inner"));
        buffer.WriteByte(ThriftType.Stop);

        // 字段 0：真正的返回值（Thrift result 的 success 槽位）
        TBinaryCodec.WriteField(buffer, new ThriftField(0, ThriftType.String, """{"ok":true}"""));
        buffer.WriteByte(ThriftType.Stop);

        var message = await ReadAsync(buffer.ToArray());

        Assert.Equal("""{"ok":true}""", message.GetString(0));
        Assert.DoesNotContain(message.Fields, f => f.Id == 3);
    }

    [Fact]
    public void Encode_RejectsMessageLargerThanFourMiB()
    {
        var huge = new string('a', 5 * 1024 * 1024);

        var ex = Assert.Throws<ThriftException>(() =>
            TBinaryCodec.EncodeCall("InvokeJson", 1, [new ThriftField(1, ThriftType.String, huge)]));

        Assert.Contains("too large", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Read_RejectsStringLongerThanMessageLimit()
    {
        var buffer = new MemoryStream();
        TBinaryCodec.WriteMessageBegin(buffer, "probe", ThriftMessageType.Reply, 1);
        buffer.WriteByte(ThriftType.String);
        WriteI16(buffer, 1);
        WriteI32(buffer, 5 * 1024 * 1024); // 声明的长度超过 4 MiB

        await Assert.ThrowsAsync<ThriftException>(() => TBinaryCodec.ReadAsync(new MemoryStream(buffer.ToArray())));
    }

    [Fact]
    public async Task Read_ReturnsNullAtEndOfStream()
    {
        Assert.Null(await TBinaryCodec.ReadAsync(new MemoryStream()));
    }

    [Fact]
    public async Task Read_RejectsBadStrictVersionHeader()
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, unchecked((int)0x80020001u));

        await Assert.ThrowsAsync<ThriftException>(() => TBinaryCodec.ReadAsync(new MemoryStream(bytes)));
    }

    private static async Task<ThriftMessage> ReadAsync(byte[] bytes)
        => await TBinaryCodec.ReadAsync(new MemoryStream(bytes))
           ?? throw new InvalidOperationException("解码结果为空");

    private static void WriteI16(Stream stream, short value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteInt16BigEndian(bytes, value);
        stream.Write(bytes);
    }

    private static void WriteI32(Stream stream, int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
