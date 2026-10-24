using Xunit;
using System.Text;
using MiHome.Central;

namespace MiHome.Tests;

public class MipsMessageTests
{
    [Fact]
    public void Encode_MatchesGoldenVector()
    {
        var message = new MipsMessage
        {
            Id = 0x01020304,
            From = "local",
            RetTopic = "1/reply",
            Payload = "{}",
        };

        const string expected =
            "040000000004030201" +   // ID：长度 4、类型 0、值 04 03 02 01
            "06000000036C6F63616C00" + // FROM：长度 6、类型 3、"local" + NUL
            "0800000001312F7265706C7900" + // RET_TOPIC：长度 8、类型 1、"1/reply" + NUL
            "03000000027B7D00";        // PAYLOAD：长度 3、类型 2、"{}" + NUL

        Assert.Equal(expected, Convert.ToHexString(message.ToArray()));
    }

    [Fact]
    public void Parse_RoundTripsAllFields()
    {
        var original = MipsMessage.Create("""{"did":"1"}""", 42, MipsMessage.LocalFrom, "9/reply");
        var parsed = MipsMessage.Parse(original.ToArray());

        Assert.Equal(42u, parsed.Id);
        Assert.Equal("local", parsed.From);
        Assert.Equal("9/reply", parsed.RetTopic);
        Assert.Equal("""{"did":"1"}""", parsed.Payload);
    }

    [Fact]
    public void Parse_SkipsUnknownFieldType()
    {
        var message = MipsMessage.Create("{}", 7, from: null, retTopic: null);
        var bytes = message.ToArray().ToList();

        // 追加一个未知类型（9）的字段，解析应跳过而不是报错
        bytes.AddRange(new byte[] { 0x02, 0x00, 0x00, 0x00, 0x09, 0x41, 0x00 });

        var parsed = MipsMessage.Parse(bytes.ToArray());
        Assert.Equal(7u, parsed.Id);
        Assert.Equal("{}", parsed.Payload);
    }

    [Fact]
    public void Parse_RejectsTruncatedFrame()
    {
        var bytes = MipsMessage.Create("{}", 1).ToArray();

        var error = Assert.Throws<MipsException>(() => MipsMessage.Parse(bytes.AsSpan(0, bytes.Length - 2)));

        Assert.Contains("越界", error.Message);
    }

    [Fact]
    public void Parse_RejectsMissingPayload()
    {
        // 只有 ID 字段，没有 PAYLOAD
        var bytes = new byte[] { 0x04, 0x00, 0x00, 0x00, 0x00, 0x2A, 0x00, 0x00, 0x00 };

        var error = Assert.Throws<MipsException>(() => MipsMessage.Parse(bytes));

        Assert.Contains("PAYLOAD", error.Message);
    }

    [Fact]
    public void Parse_RejectsWrongIdLength()
    {
        var bytes = new byte[] { 0x02, 0x00, 0x00, 0x00, 0x00, 0x01, 0x02 };

        Assert.Throws<MipsException>(() => MipsMessage.Parse(bytes));
    }

    [Fact]
    public void TryParse_ReturnsFalseOnGarbage()
    {
        Assert.False(MipsMessage.TryParse(Encoding.UTF8.GetBytes("not-a-frame"), out var message));
        Assert.Null(message);
    }

    [Fact]
    public void Create_AssignsDistinctIds()
    {
        var first = MipsMessage.Create("{}");
        var second = MipsMessage.Create("{}");

        Assert.NotEqual(0u, first.Id);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(MipsMessage.LocalFrom, first.From);
    }
}

public class MqttQos2Tests
{
    [Fact]
    public void PubRel_EncodesPacketIdAndEmptyProperties()
    {
        var packet = MiHome.Cloud.Mqtt.MqttProtocol.EncodePubRel(0x1234);

        Assert.Equal("6203123400", Convert.ToHexString(packet));
    }

    [Fact]
    public void PubComp_EncodesPacketId()
    {
        var packet = MiHome.Cloud.Mqtt.MqttProtocol.EncodePubComp(0x1234);

        // MQTT 5 允许省略原因码与属性，剩余长度就是 2
        Assert.Equal("70021234", Convert.ToHexString(packet));
    }

    [Fact]
    public void ParseAckPacketId_ReadsBigEndianId()
    {
        var id = MiHome.Cloud.Mqtt.MqttProtocol.ParseAckPacketId(new byte[] { 0x12, 0x34, 0x00 });

        Assert.Equal((ushort)0x1234, id);
    }
}
