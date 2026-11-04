using System.Text;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;
using MiHome.Interconnect.Transport;
using Xunit;

namespace MiHome.Tests;

public sealed class InterconnectProtocolTests
{
    [Fact]
    public void PipeName_UsesLowercaseMd5OfUserName()
    {
        Assert.Equal(
            @"\\.\pipe\miclaw-interconnect-6384e2b2184bcbf58eccf10ca7a6563c",
            InterconnectProtocol.PipeNameFor("alice"));
    }

    [Fact]
    public async Task Frame_GoldenVector_IsBigEndianLengthPlusUtf8Json()
    {
        var (server, client) = InMemoryDuplexStream.CreatePair();
        var frame = JsonRpcFraming.EncodeRequest("1", "interconnect.ping", new JsonObject());

        await JsonRpcFraming.WriteFrameAsync(client, frame, CancellationToken.None);

        // 黄金向量：4 字节大端长度 + 原样 UTF-8 JSON。
        var body = Encoding.UTF8.GetBytes(
            "{\"jsonrpc\":\"2.0\",\"id\":\"1\",\"method\":\"interconnect.ping\",\"params\":{}}");
        var expected = new byte[4 + body.Length];
        expected[0] = 0;
        expected[1] = 0;
        expected[2] = (byte)(body.Length >> 8);
        expected[3] = (byte)body.Length;
        body.CopyTo(expected, 4);

        var actual = await ReadAllAsync(server, expected.Length);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task Frame_GoldenVector_SendFileTransferRequest()
    {
        var (server, client) = InMemoryDuplexStream.CreatePair();
        var payload = FileTransferCodec.BuildSendPayload("10001", ["C:\\temp\\a.txt"]);
        var frame = JsonRpcFraming.EncodeRequest(
            "golden-send",
            InterconnectMethods.SendFileTransfer,
            payload);

        await JsonRpcFraming.WriteFrameAsync(client, frame, CancellationToken.None);

        // 黄金向量：deviceId 已归一化为 8 位小写 hex，filePaths 原样（反斜杠按 JSON 规则转义）。
        var body = Encoding.UTF8.GetBytes(
            "{\"jsonrpc\":\"2.0\",\"id\":\"golden-send\"," +
            "\"method\":\"interconnect.sendFileTransfer\"," +
            "\"params\":{\"deviceId\":\"00010001\",\"filePaths\":[\"C:\\\\temp\\\\a.txt\"]}}");
        var expected = new byte[4 + body.Length];
        expected[0] = 0;
        expected[1] = 0;
        expected[2] = (byte)(body.Length >> 8);
        expected[3] = (byte)body.Length;
        body.CopyTo(expected, 4);

        var actual = await ReadAllAsync(server, expected.Length);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task Frame_RoundTripThroughStreamPair()
    {
        var (server, client) = InMemoryDuplexStream.CreatePair();
        var frame = JsonRpcFraming.EncodeEvent(
            InterconnectEvents.TransferProgress,
            new JsonObject { ["taskId"] = "t-1", ["status"] = "running" });

        await JsonRpcFraming.WriteFrameAsync(client, frame, CancellationToken.None);
        var raw = await JsonRpcFraming.ReadFrameAsync(server, CancellationToken.None);

        var message = JsonRpcFraming.Decode(raw!);
        Assert.Equal(JsonRpcMessageKind.Event, message.Kind);
        Assert.Equal(InterconnectEvents.TransferProgress, message.Topic);
        Assert.Equal("t-1", message.Params?["taskId"]?.GetValue<string>());
    }

    [Fact]
    public async Task Frame_DeclaredLengthAboveLimit_IsRejected()
    {
        var (server, client) = InMemoryDuplexStream.CreatePair();
        var header = new byte[4];
        header[0] = 0x7F;
        header[1] = 0xFF;
        header[2] = 0xFF;
        header[3] = 0xFF;
        await client.WriteAsync(header, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidDataException>(
            () => JsonRpcFraming.ReadFrameAsync(server, CancellationToken.None));
    }

    [Fact]
    public async Task Frame_TruncatedBody_IsRejected()
    {
        var (server, client) = InMemoryDuplexStream.CreatePair();
        await client.WriteAsync(new byte[] { 0, 0, 0, 5 }, CancellationToken.None);
        await client.WriteAsync(new byte[] { 0x7B, 0x7D }, CancellationToken.None);
        await client.DisposeAsync();

        await Assert.ThrowsAsync<EndOfStreamException>(
            () => JsonRpcFraming.ReadFrameAsync(server, CancellationToken.None));
    }

    [Fact]
    public void Decode_ModernRequest_Event_Response()
    {
        var request = JsonRpcFraming.Decode(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = "r-1",
            ["method"] = "interconnect.listDevices",
            ["params"] = new JsonObject(),
        });
        Assert.Equal(JsonRpcMessageKind.Request, request.Kind);
        Assert.Equal("r-1", request.Id);
        Assert.Equal("interconnect.listDevices", request.Method);

        var evt = JsonRpcFraming.Decode(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "interconnect.transferProgress",
            ["params"] = new JsonObject { ["progress"] = 0.5 },
        });
        Assert.Equal(JsonRpcMessageKind.Event, evt.Kind);
        Assert.Null(evt.Id);

        var response = JsonRpcFraming.Decode(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = "r-2",
            ["result"] = new JsonObject { ["accepted"] = true },
        });
        Assert.Equal(JsonRpcMessageKind.Response, response.Kind);
        Assert.True(response.Result?["accepted"]?.GetValue<bool>());
    }

    [Fact]
    public void Decode_LegacyEnvelopes_FollowExactFieldMapping()
    {
        var request = JsonRpcFraming.Decode(new JsonObject
        {
            ["kind"] = "request",
            ["id"] = "old-1",
            ["payload"] = new JsonObject { ["method"] = "interconnect.ping" },
        });
        Assert.Equal(JsonRpcMessageKind.Request, request.Kind);
        Assert.Equal("interconnect.ping", request.Method);
        Assert.NotNull(request.Params); // 缺省 {}

        var failed = JsonRpcFraming.Decode(new JsonObject
        {
            ["kind"] = "response",
            ["id"] = "old-2",
            ["payload"] = new JsonObject { ["ok"] = false },
        });
        Assert.Equal(JsonRpcMessageKind.Response, failed.Kind);
        Assert.Equal("-32000", failed.Error?.Code);
        Assert.Equal("Native operation failed", failed.Error?.Message);

        var evt = JsonRpcFraming.Decode(new JsonObject
        {
            ["kind"] = "event",
            ["payload"] = new JsonObject { ["event"] = "interconnect.deviceListChanged" },
        });
        Assert.Equal(JsonRpcMessageKind.Event, evt.Kind);
        Assert.Equal("interconnect.deviceListChanged", evt.Topic);
    }

    [Fact]
    public void Decode_InvalidJson_IsUnknown()
    {
        var message = JsonRpcFraming.Decode(Encoding.UTF8.GetBytes("not json"));
        Assert.Equal(JsonRpcMessageKind.Unknown, message.Kind);
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream, int length)
    {
        var buffer = new byte[length];
        var offset = 0;
        while (offset < length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset), CancellationToken.None);
            Assert.True(read > 0, "流被提前关闭");
            offset += read;
        }

        return buffer;
    }
}
