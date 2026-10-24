using System.Buffers.Binary;
using System.Text;
using MiHome.Local;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 设备发现：mDNS 查询报文、DNS 响应解析（含压缩指针）与 miIO 握手响应解析。
/// </summary>
public class MiioDiscoveryTests
{
    private static byte[] BuildHelloReply(int deviceId, byte[]? token = null)
    {
        var packet = new byte[32];
        packet[0] = 0x21;
        packet[1] = 0x31;
        packet[2] = 0x00;
        packet[3] = 0x20;
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(8, 4), deviceId);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(12, 4), 12345u);

        if (token is null)
        {
            Array.Fill(packet, (byte)0xFF, 16, 16);
        }
        else
        {
            token.CopyTo(packet, 16);
        }

        return packet;
    }

    [Fact]
    public void BuildMdnsQuery_EncodesPtrQuestion()
    {
        var query = MiioDiscovery.BuildMdnsQuery();

        Assert.Equal(34, query.Length);
        Assert.Equal(1, query[5]);
        Assert.Equal(
            "055F6D69696F045F756470056C6F63616C00",
            Convert.ToHexString(query[12..30]));
        Assert.Equal("000C0001", Convert.ToHexString(query[^4..]));
    }

    [Fact]
    public void ParseHelloResponse_ReturnsTokenWhenUnbound()
    {
        var token = Convert.FromHexString("00112233445566778899aabbccddeeff");
        var device = MiioDiscovery.ParseHelloResponse(BuildHelloReply(0x1234ABCD, token), "192.168.1.50");

        Assert.NotNull(device);
        Assert.Equal(0x1234ABCD, device!.DeviceId);
        Assert.Equal("192.168.1.50", device.Address);
        Assert.Equal(MiioProtocol.DefaultPort, device.Port);
        Assert.Equal("00112233445566778899aabbccddeeff", device.Token);
        Assert.False(device.IsBound);
    }

    [Fact]
    public void ParseHelloResponse_MarksBoundDeviceWithoutToken()
    {
        var device = MiioDiscovery.ParseHelloResponse(BuildHelloReply(42), "192.168.1.51");

        Assert.NotNull(device);
        Assert.Null(device!.Token);
        Assert.True(device.IsBound);
    }

    [Fact]
    public void ParseHelloResponse_RejectsInvalidPackets()
    {
        Assert.Null(MiioDiscovery.ParseHelloResponse(new byte[8], "192.168.1.50"));
        Assert.Null(MiioDiscovery.ParseHelloResponse(BuildHelloReply(-1), "192.168.1.50"));
    }

    [Fact]
    public void ParseMdnsResponse_ResolvesSrvTargetWithCompressionPointer()
    {
        var writer = new DnsWriter();
        writer.Header(2);
        writer.Record("lamp.local", 1, w => w.Bytes(192, 168, 1, 50));
        writer.Record("lamp._miio._udp.local", 33, w => w.U16(0).U16(0).U16(54321).Bytes(0xC0, 0x0C));

        var devices = MiioDiscovery.ParseMdnsResponse(writer.ToArray());

        var device = Assert.Single(devices);
        Assert.Equal("192.168.1.50", device.Address);
        Assert.Equal(54321, device.Port);
        Assert.Equal("lamp", device.Name);
        Assert.Null(device.Model);
    }

    [Fact]
    public void ParseMdnsResponse_ReadsModelFromTxt()
    {
        var writer = new DnsWriter();
        writer.Header(3);
        writer.Record("lamp.local", 1, w => w.Bytes(192, 168, 1, 50));
        writer.Record("lamp._miio._udp.local", 16, w =>
        {
            var text = Encoding.ASCII.GetBytes("model=yeelink.light.lamp4");
            w.Bytes((byte)text.Length).Bytes(text);
        });
        writer.Record("lamp._miio._udp.local", 33, w => w.U16(0).U16(0).U16(54321).Bytes(0xC0, 0x0C));

        var device = Assert.Single(MiioDiscovery.ParseMdnsResponse(writer.ToArray()));
        Assert.Equal("yeelink.light.lamp4", device.Model);
    }

    [Fact]
    public void ParseMdnsResponse_ReturnsEmptyForGarbage()
    {
        Assert.Empty(MiioDiscovery.ParseMdnsResponse(new byte[] { 1, 2, 3 }));
        Assert.Empty(MiioDiscovery.ParseMdnsResponse(new byte[12]));
    }

    [Fact]
    public void ParseMdnsResponse_UsesResolverWhenNoAddressRecord()
    {
        var writer = new DnsWriter();
        writer.Header(1);
        writer.Record("lamp._miio._udp.local", 33, w => w.U16(0).U16(0).U16(8080).Name("lamp.local"));

        Assert.Empty(MiioDiscovery.ParseMdnsResponse(writer.ToArray()));

        var device = Assert.Single(MiioDiscovery.ParseMdnsResponse(
            writer.ToArray(),
            _ => System.Net.IPAddress.Parse("10.0.0.8")));
        Assert.Equal("10.0.0.8", device.Address);
        Assert.Equal(8080, device.Port);
    }

    /// <summary>最小 DNS 报文写入器。</summary>
    private sealed class DnsWriter
    {
        private readonly List<byte> _buffer = new();

        public byte[] ToArray() => _buffer.ToArray();

        public DnsWriter Header(int answers)
        {
            _buffer.AddRange(new byte[] { 0x00, 0x00, 0x84, 0x00, 0x00, 0x00, 0x00, (byte)answers, 0x00, 0x00, 0x00, 0x00 });
            return this;
        }

        public DnsWriter Name(string name)
        {
            foreach (var part in name.Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                var bytes = Encoding.ASCII.GetBytes(part);
                Bytes((byte)bytes.Length);
                Bytes(bytes);
            }

            Bytes(0);
            return this;
        }

        public DnsWriter U16(int value)
        {
            _buffer.Add((byte)(value >> 8));
            _buffer.Add((byte)value);
            return this;
        }

        public DnsWriter U32(uint value)
        {
            _buffer.Add((byte)(value >> 24));
            _buffer.Add((byte)(value >> 16));
            _buffer.Add((byte)(value >> 8));
            _buffer.Add((byte)value);
            return this;
        }

        public DnsWriter Bytes(params byte[] values)
        {
            _buffer.AddRange(values);
            return this;
        }

        public DnsWriter Record(string name, int type, Action<DnsWriter> writeData)
        {
            var data = new DnsWriter();
            writeData(data);
            var rdata = data.ToArray();

            Name(name);
            U16(type);
            U16(1);
            U32(120);
            U16(rdata.Length);
            Bytes(rdata);
            return this;
        }
    }
}
