using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 互联 RPC 契约层（src/MiHome.Interconnect）的协议级测试：
/// 4 字节大端帧编解码、JSON-RPC 信封（含旧版 {kind,payload}）、端点名与超时映射。
/// </summary>
public class InterconnectProtocolTests
{
    [Fact]
    public async Task Framing_WritesBigEndianLengthPrefixAndRoundTrips()
    {
        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = "abc",
            ["method"] = InterconnectMethods.ListDevices,
            ["params"] = new JsonObject(),
        };

        await using var stream = new MemoryStream();
        await JsonRpcFraming.WriteAsync(stream, message);

        var bytes = stream.ToArray();
        var declared = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(0, 4));
        Assert.Equal(bytes.Length - 4, (int)declared);

        stream.Position = 0;
        var decoded = await JsonRpcFraming.ReadAsync(stream);

        Assert.NotNull(decoded);
        Assert.Equal("abc", decoded!["id"]!.ToString());
        Assert.Equal(InterconnectMethods.ListDevices, decoded["method"]!.ToString());
    }

    [Fact]
    public async Task Framing_ReadReturnsNullAtEndOfStream()
    {
        await using var stream = new MemoryStream();

        Assert.Null(await JsonRpcFraming.ReadAsync(stream));
    }

    [Fact]
    public async Task Framing_TruncatedHeaderThrows()
    {
        await using var stream = new MemoryStream([0x00, 0x00, 0x01]);

        await Assert.ThrowsAsync<InvalidDataException>(() => JsonRpcFraming.ReadAsync(stream));
    }

    [Fact]
    public async Task Framing_RejectsFrameLargerThanSixteenMiB()
    {
        // 只放长度头，读取阶段就应该拒绝，避免为非法长度分配缓冲区
        var header = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(header, InterconnectProtocol.MaxFrameBytes + 1);
        await using var stream = new MemoryStream(header);

        await Assert.ThrowsAsync<InvalidDataException>(() => JsonRpcFraming.ReadAsync(stream));
    }

    [Fact]
    public async Task Framing_TruncatedBodyThrows()
    {
        var header = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(header, 10);
        var payload = Encoding.UTF8.GetBytes("{}");
        var buffer = header.Concat(payload).ToArray();
        await using var stream = new MemoryStream(buffer);

        await Assert.ThrowsAsync<InvalidDataException>(() => JsonRpcFraming.ReadAsync(stream));
    }

    [Fact]
    public void Decode_RecognizesRequestResponseAndEvent()
    {
        var request = RpcEnvelope.Decode(RpcEnvelope.Request("1", "interconnect.ping"));
        Assert.Equal(RpcMessageType.Request, request.Type);
        Assert.Equal("1", request.Id);
        Assert.Equal("interconnect.ping", request.Method);

        var response = RpcEnvelope.Decode(RpcEnvelope.Success("2", new JsonObject { ["accepted"] = true }));
        Assert.Equal(RpcMessageType.Response, response.Type);
        Assert.True(response.Result!["accepted"]!.GetValue<bool>());

        var failure = RpcEnvelope.Decode(RpcEnvelope.Failure("3", -32601, "Method not found: x"));
        Assert.Equal(RpcMessageType.Response, failure.Type);
        Assert.Equal(-32601, failure.Error!.Value.Code);

        var pushed = RpcEnvelope.Decode(RpcEnvelope.Event(InterconnectEvents.DeviceListChanged, new JsonObject()));
        Assert.Equal(RpcMessageType.Event, pushed.Type);
        Assert.Equal(InterconnectEvents.DeviceListChanged, pushed.Method);
        Assert.Null(pushed.Id);
    }

    [Fact]
    public void Decode_UnderstandsLegacyKindPayloadEnvelope()
    {
        var legacyRequest = JsonNode.Parse(
            """{"kind":"request","payload":{"id":"7","method":"interconnect.listDevices","params":{}}}""");
        var decodedRequest = RpcEnvelope.Decode(legacyRequest);
        Assert.Equal(RpcMessageType.Request, decodedRequest.Type);
        Assert.Equal("7", decodedRequest.Id);
        Assert.Equal(InterconnectMethods.ListDevices, decodedRequest.Method);

        var legacyFailure = JsonNode.Parse(
            """{"kind":"response","payload":{"id":"8","ok":false,"code":-32000,"error":"boom"}}""");
        var decodedFailure = RpcEnvelope.Decode(legacyFailure);
        Assert.Equal(RpcMessageType.Response, decodedFailure.Type);
        Assert.Equal(-32000, decodedFailure.Error!.Value.Code);
        Assert.Equal("boom", decodedFailure.Error.Value.Message);

        var legacyEvent = JsonNode.Parse(
            """{"kind":"event","payload":{"event":"interconnect.transferProgress","data":{"operationId":"op-1"}}}""");
        var decodedEvent = RpcEnvelope.Decode(legacyEvent);
        Assert.Equal(RpcMessageType.Event, decodedEvent.Type);
        Assert.Equal(InterconnectEvents.TransferProgress, decodedEvent.Method);
        Assert.Equal("op-1", decodedEvent.Params!["operationId"]!.ToString());
    }

    [Fact]
    public void Decode_IgnoresGarbagePayload()
    {
        Assert.Equal(RpcMessageType.Unknown, RpcEnvelope.Decode(JsonNode.Parse("\"just a string\"")).Type);
        Assert.Equal(RpcMessageType.Unknown, RpcEnvelope.Decode(new JsonObject()).Type);
    }

    [Theory]
    [InlineData(InterconnectMethods.GetPlatformStatus, RpcMethodKind.Query)]
    [InlineData(InterconnectMethods.ListDevices, RpcMethodKind.Query)]
    [InlineData(InterconnectMethods.CheckUpdate, RpcMethodKind.Task)]
    [InlineData(InterconnectMethods.SubmitFeedback, RpcMethodKind.Task)]
    [InlineData(InterconnectMethods.SwitchDevice, RpcMethodKind.Command)]
    [InlineData(InterconnectMethods.SendFileTransfer, RpcMethodKind.Command)]
    public void Methods_MapToExpectedKind(string method, RpcMethodKind expected)
        => Assert.Equal(expected, InterconnectMethods.KindOf(method));

    [Fact]
    public void Methods_UnregisteredMethodFallsBackToCommandTimeout()
    {
        const string unknown = "interconnect.unknownMethod";

        Assert.Equal(RpcMethodKind.Command, InterconnectMethods.KindOf(unknown));
        Assert.Equal(InterconnectProtocol.Timeouts.Command, InterconnectMethods.TimeoutOf(unknown));
        Assert.Equal(InterconnectProtocol.Timeouts.Query, InterconnectMethods.TimeoutOf(InterconnectMethods.ListDevices));
        Assert.Equal(InterconnectProtocol.Timeouts.TaskStart, InterconnectMethods.TimeoutOf(InterconnectMethods.CheckUpdate));
    }

    [Fact]
    public void Endpoint_PipeNameIsMd5OfUserName()
    {
        var name = InterconnectEndpoint.GetDefaultPipeName("lytree");

        Assert.StartsWith(@"\\.\pipe\miclaw-interconnect-", name);
        Assert.Equal(@"\\.\pipe\miclaw-interconnect-" + InterconnectEndpoint.Md5Hex("lytree"), name);

        // 尾部是 md5 小写 16 进制，32 个字符
        var hash = name[^32..];
        Assert.True(hash.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'));
    }

    [Fact]
    public void Endpoint_ScopeChangesPipeName()
    {
        var plain = InterconnectEndpoint.GetDefaultPipeName("lytree");
        var scoped = InterconnectEndpoint.GetDefaultPipeName("lytree", "dev");

        Assert.NotEqual(plain, scoped);
        Assert.Equal(@"\\.\pipe\miclaw-interconnect-" + InterconnectEndpoint.Md5Hex("lytree:dev"), scoped);
    }

    [Fact]
    public void Errors_ClassifyRetryable()
    {
        Assert.True(InterconnectErrors.IsRetryable(InterconnectErrors.NativeRpcTimeout));
        Assert.True(InterconnectErrors.IsRetryable(InterconnectErrors.NativeHostNotReady));
        Assert.False(InterconnectErrors.IsRetryable(InterconnectErrors.InvalidParams));
        Assert.False(InterconnectErrors.IsRetryable(InterconnectErrors.FeatureNotSupported));
    }
}
