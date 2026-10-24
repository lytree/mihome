using System.Text.Json.Nodes;
using MiHome.Local;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// miIO 报文封装的黄金向量测试：报文字节按协议固定。
/// </summary>
public class MiioProtocolTests
{
    private const string Token = "00112233445566778899aabbccddeeff";
    private const int DeviceId = 0x1234ABCD;
    private const int MessageId = 123456789;
    private const long Timestamp = 1700000000;

    private const string ExpectedPacket =
        "21310080000000001234abcd6553f100ba6825db659d969f4da44c41db44df008b6033bbf0b1628599b0059e1cb55db5c9898b7b70b2f4610e9c75542bff47072d798b7953320968f260b10717b8d3f930548f6a6b6b63fa0695ee86999c1710dd93c7f52e789080b146e16348d06dfb27007e4dccd8b7dd4b32691a9fd054c2";

    private static JsonNode Params()
        => JsonNode.Parse("""[{"did":"123456","siid":2,"piid":1}]""")!;

    [Fact]
    public void Hello_MatchesReferenceVector()
    {
        Assert.Equal(
            "21310020ffffffffffffffffffffffffffffffffffffffffffffffffffffffff",
            Convert.ToHexString(MiioProtocol.Hello()).ToLowerInvariant());
    }

    [Fact]
    public void Pack_MatchesReferenceVector()
    {
        var packet = MiioProtocol.Pack(Token, DeviceId, MessageId, Timestamp, "get_properties", Params());
        Assert.Equal(ExpectedPacket, Convert.ToHexString(packet).ToLowerInvariant());
    }

    [Fact]
    public void Unpack_RoundTrips()
    {
        var packet = MiioProtocol.Pack(Token, DeviceId, MessageId, Timestamp, "get_properties", Params());
        var json = MiioProtocol.Unpack(Token, packet);

        Assert.Equal(MessageId, json["id"]!.GetValue<int>());
        Assert.Equal("get_properties", json["method"]!.GetValue<string>());
        Assert.Equal("123456", json["params"]![0]!["did"]!.GetValue<string>());
        Assert.Equal(2, json["params"]![0]!["siid"]!.GetValue<int>());
        Assert.Equal(1, json["params"]![0]!["piid"]!.GetValue<int>());
    }

    [Fact]
    public void ReadHeader_ReturnsDeviceIdAndTimestamp()
    {
        var packet = MiioProtocol.Pack(Token, DeviceId, MessageId, Timestamp, "miIO.info", null);
        var (deviceId, timestamp) = MiioProtocol.ReadHeader(packet);

        Assert.Equal(DeviceId, deviceId);
        Assert.Equal((uint)Timestamp, timestamp);
    }

    [Fact]
    public void Pack_RejectsInvalidToken()
    {
        Assert.Throws<MiioException>(() => MiioProtocol.Pack("not-a-token", DeviceId, MessageId, Timestamp, "miIO.info", null));
    }

    [Fact]
    public void Unpack_RejectsInvalidMagic()
    {
        var garbage = new byte[32];
        Assert.Throws<MiioException>(() => MiioProtocol.Unpack(Token, garbage));
    }

    [Fact]
    public void Pack_RejectsOversizedPayload()
    {
        var huge = new JsonArray();
        for (var i = 0; i < 200; i++)
        {
            huge.Add(new JsonObject { ["did"] = "1234567890", ["siid"] = 2, ["piid"] = i });
        }

        Assert.Throws<MiioException>(() => MiioProtocol.Pack(Token, DeviceId, MessageId, Timestamp, "get_properties", huge));
    }
}
