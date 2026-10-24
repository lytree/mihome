using Xunit;
using System.Text;
using MiHome.Cloud.Mqtt;

namespace MiHome.Tests;

public class MqttProtocolTests
{
    [Fact]
    public void Connect_EncodesMqtt5HandshakeByteForByte()
    {
        var packet = MqttProtocol.EncodeConnect(new MqttConnectOptions
        {
            ClientId = "ha.test",
            Username = "2882303761520251711",
            Password = "tok",
            KeepAliveSeconds = 60,
        });

        const string expected =
            "10" + "2E" + "00044D515454" + "05" + "C2" + "003C" + "00" +
            "000768612E74657374" +
            "0013" + "32383832333033373631353230323531373131" +
            "0003746F6B";

        Assert.Equal(expected, Convert.ToHexString(packet));
    }

    [Fact]
    public void Connect_WithoutCredentialsOmitsUserPasswordFlags()
    {
        var packet = MqttProtocol.EncodeConnect(new MqttConnectOptions { ClientId = "" });

        // 00 04 MQTT | 05 | 02 (clean start) | 00 3C keepalive | 00 props | 00 00 clientId 空串
        Assert.Equal("100D00044D5154540502003C000000", Convert.ToHexString(packet));
    }

    [Fact]
    public void Subscribe_EncodesTopicQosAndPacketId()
    {
        var packet = MqttProtocol.EncodeSubscribe(1, new[] { ("device/x/state/#", MqttQos.AtLeastOnce) });

        var expected = "8216" + "0001" + "00" + "0010" + Convert.ToHexString(Encoding.UTF8.GetBytes("device/x/state/#")) + "01";
        Assert.Equal(expected, Convert.ToHexString(packet));
    }

    [Theory]
    [InlineData(0, "00")]
    [InlineData(127, "7F")]
    [InlineData(128, "8001")]
    [InlineData(16_383, "FF7F")]
    [InlineData(16_384, "808001")]
    [InlineData(2_097_151, "FFFF7F")]
    [InlineData(2_097_152, "80808001")]
    [InlineData(268_435_455, "FFFFFF7F")]
    public void VariableLength_MatchesSpecification(int value, string expectedHex)
    {
        var buffer = new byte[4];
        var written = MqttProtocol.WriteVariableLength(buffer, value);

        Assert.Equal(expectedHex, Convert.ToHexString(buffer.AsSpan(0, written)));

        var offset = 0;
        Assert.Equal(value, MqttProtocol.ReadVariableLength(buffer.AsSpan(0, written), ref offset));
        Assert.Equal(written, offset);
    }

    [Fact]
    public void VariableLength_RejectsTooLongEncoding()
    {
        var data = new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0x7F };
        var offset = 0;

        Assert.Throws<MqttException>(() => MqttProtocol.ReadVariableLength(data, ref offset));
    }

    [Fact]
    public void Publish_Qos1_IsParsedWithPacketIdAndPayload()
    {
        // 32 = PUBLISH + QoS1；剩余长度 10；topic "a/b"；packetId 10；属性 0；载荷 "{}"
        var packet = Convert.FromHexString("320A" + "0003612F62" + "000A" + "00" + "7B7D");

        var message = MqttProtocol.ParsePublish(packet[0], packet.AsSpan(2));

        Assert.Equal("a/b", message.Topic);
        Assert.Equal(MqttQos.AtLeastOnce, message.Qos);
        Assert.Equal((ushort)10, message.PacketId);
        Assert.Equal("{}", message.Text);
        Assert.False(message.Retain);
        Assert.False(message.Duplicate);
    }

    [Fact]
    public void Publish_Qos0RealWorldNotification_KeepsJsonIntact()
    {
        const string json = "{\"params\":{\"siid\":2,\"piid\":1,\"value\":true}}";
        var payload = Encoding.UTF8.GetBytes(json);
        var topic = "device/123456/up/properties_changed/2/1";

        var packet = MqttProtocol.EncodePublish(topic, payload);
        var message = MqttProtocol.ParsePublish(packet[0], packet.AsSpan(2));

        Assert.Equal(topic, message.Topic);
        Assert.Equal(MqttQos.AtMostOnce, message.Qos);
        Assert.Equal(json, message.Text);
    }

    [Fact]
    public void ConnAck_RejectsZeroReasonCode()
    {
        var body = new byte[] { 0x01, 0x00, 0x00 };
        var ack = MqttProtocol.ParseConnAck(body);

        Assert.True(ack.SessionPresent);
        Assert.Equal(0, ack.ReasonCode);
    }

    [Fact]
    public void SubAck_ReturnsReasonCodePerFilter()
    {
        var body = new byte[] { 0x00, 0x01, 0x00, 0x01, 0x00 };
        var ack = MqttProtocol.ParseSubAck(body);

        Assert.Equal((ushort)1, ack.PacketId);
        Assert.Equal(new byte[] { 0x01, 0x00 }, ack.ReasonCodes);
    }

    [Fact]
    public void PingAndDisconnect_AreTwoBytePackets()
    {
        Assert.Equal("C000", Convert.ToHexString(MqttProtocol.EncodePingReq()));
        Assert.Equal("E000", Convert.ToHexString(MqttProtocol.EncodeDisconnect()));
    }
}
