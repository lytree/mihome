using Xunit;
using System.Text;
using MiHome.Central;

namespace MiHome.Tests;

public class MipsDiscoveryTests
{
    private const string Service = MipsDiscovery.MdnsService;

    [Fact]
    public void DecodeProfile_ExtractsIdentity()
    {
        var profile = BuildProfile(1234567890123, "aabbccddeeff0011", role: 1, suiteMqtt: true);

        var decoded = MipsDiscovery.DecodeProfile(Convert.ToBase64String(profile));

        Assert.Equal("1234567890123", decoded.Did);
        Assert.Equal("aabbccddeeff0011", decoded.GroupId);
        Assert.Equal(1, decoded.Role);
        Assert.True(decoded.SuiteMqtt);
    }

    [Fact]
    public void DecodeProfile_ReadsRoleAndMqttFlag()
    {
        var profile = BuildProfile(1, "0011223344556677", role: 2, suiteMqtt: false);

        var decoded = MipsDiscovery.DecodeProfile(Convert.ToBase64String(profile));

        Assert.Equal(2, decoded.Role);
        Assert.False(decoded.SuiteMqtt);
    }

    [Fact]
    public void DecodeProfile_RejectsInvalidInput()
    {
        Assert.Throws<MipsException>(() => MipsDiscovery.DecodeProfile("not base64!!"));
        Assert.Throws<MipsException>(() => MipsDiscovery.DecodeProfile(Convert.ToBase64String(new byte[8])));
    }

    [Fact]
    public void BuildQuery_IsPtrQuestionForService()
    {
        var packet = MipsDiscovery.BuildQuery();

        Assert.Equal(42, packet.Length);
        Assert.Equal(1, (packet[4] << 8) | packet[5]); // QDCOUNT = 1
        Assert.Equal("_miot-central", Encoding.ASCII.GetString(packet, 13, 13));
        Assert.Equal(new byte[] { 0x00, 0x0C, 0x00, 0x01 }, packet[^4..]);
    }

    [Fact]
    public void ParseResponse_ReadsSrvTxtAndAddress()
    {
        var profile = Convert.ToBase64String(BuildProfile(987654321, "1122334455667788", 1, true));
        var packet = BuildResponse("hub", "hub.local", 8883, profile, "192.168.1.20");

        var services = MipsDiscovery.ParseResponse(packet);

        var service = Assert.Single(services);
        Assert.Equal("hub", service.Name);
        Assert.Equal("192.168.1.20", service.Address);
        Assert.Equal(8883, service.Port);
        Assert.Equal("987654321", service.Did);
        Assert.Equal("1122334455667788", service.GroupId);
        Assert.True(service.IsUsable);
    }

    [Fact]
    public void ParseResponse_SkipsServiceWithoutProfile()
    {
        var packet = BuildResponse("hub", "hub.local", 8883, profile: null, "192.168.1.20");

        Assert.Empty(MipsDiscovery.ParseResponse(packet));
    }

    [Fact]
    public void ParseResponse_RequiresAddress()
    {
        var profile = Convert.ToBase64String(BuildProfile(1, "1122334455667788", 1, true));
        var packet = BuildResponse("hub", "hub.local", 8883, profile, address: null);

        Assert.Empty(MipsDiscovery.ParseResponse(packet));
    }

    [Fact]
    public void ParseResponse_UsesResolverWhenNoAddressRecord()
    {
        var profile = Convert.ToBase64String(BuildProfile(1, "1122334455667788", 1, true));
        var packet = BuildResponse("hub", "hub.local", 8883, profile, address: null);

        var services = MipsDiscovery.ParseResponse(
            packet,
            _ => System.Net.IPAddress.Parse("10.0.0.9"));

        Assert.Equal("10.0.0.9", Assert.Single(services).Address);
    }

    [Fact]
    public void ServiceInfo_RequiresPrimaryRoleAndMqtt()
    {
        var secondary = new MipsServiceInfo
        {
            Name = "hub",
            Address = "10.0.0.1",
            Port = 8883,
            Did = "1",
            GroupId = "g",
            Role = 2,
            SuiteMqtt = true,
        };

        Assert.False(secondary.IsUsable);
    }

    private static byte[] BuildProfile(long did, string groupHex, int role, bool suiteMqtt)
    {
        var profile = new byte[24];
        profile[0] = 1;

        var didBytes = BitConverter.GetBytes(did);
        if (BitConverter.IsLittleEndian)
        {
            Array.Reverse(didBytes);
        }

        didBytes.CopyTo(profile, 1);

        var group = Convert.FromHexString(groupHex);
        Array.Reverse(group);
        group.CopyTo(profile, 9);

        profile[20] = (byte)(role << 4);
        profile[22] = suiteMqtt ? (byte)0x02 : (byte)0x00;
        return profile;
    }

    private static byte[] BuildResponse(
        string instance,
        string target,
        int port,
        string? profile,
        string? address)
    {
        var instanceName = $"{instance}.{Service}";
        var records = new List<byte[]>();

        // SRV：priority 0, weight 0, port, target
        var srv = new List<byte>();
        srv.AddRange(EncodeName(instanceName));
        AddU16(srv, 33);
        AddU16(srv, 1);
        AddU32(srv, 0);

        var srvData = new List<byte>();
        AddU16(srvData, 0);
        AddU16(srvData, 0);
        AddU16(srvData, (ushort)port);
        srvData.AddRange(EncodeName(target));

        AddU16(srv, (ushort)srvData.Count);
        srv.AddRange(srvData);
        records.Add(srv.ToArray());

        // TXT
        var txt = new List<byte>();
        txt.AddRange(EncodeName(instanceName));
        AddU16(txt, 16);
        AddU16(txt, 1);
        AddU32(txt, 0);

        var txtData = new List<byte>();
        if (profile is not null)
        {
            var entry = Encoding.ASCII.GetBytes($"profile={profile}");
            txtData.Add((byte)entry.Length);
            txtData.AddRange(entry);
        }

        txtData.Add(0); // 结尾空字符串，符合 DNS-SD 习惯

        AddU16(txt, (ushort)txtData.Count);
        txt.AddRange(txtData);
        records.Add(txt.ToArray());

        // A
        if (address is not null)
        {
            var a = new List<byte>();
            a.AddRange(EncodeName(target));
            AddU16(a, 1);
            AddU16(a, 1);
            AddU32(a, 0);
            AddU16(a, 4);
            a.AddRange(System.Net.IPAddress.Parse(address).GetAddressBytes());
            records.Add(a.ToArray());
        }

        var header = new byte[12];
        header[2] = 0x84; // 响应
        header[7] = (byte)records.Count; // ANCOUNT

        return header.Concat(records.SelectMany(r => r)).ToArray();
    }

    private static byte[] EncodeName(string name)
    {
        var bytes = new List<byte>();
        foreach (var label in name.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var part = Encoding.ASCII.GetBytes(label);
            bytes.Add((byte)part.Length);
            bytes.AddRange(part);
        }

        bytes.Add(0);
        return bytes.ToArray();
    }

    private static void AddU16(List<byte> buffer, ushort value)
    {
        buffer.Add((byte)(value >> 8));
        buffer.Add((byte)(value & 0xFF));
    }

    private static void AddU32(List<byte> buffer, uint value)
    {
        buffer.Add((byte)(value >> 24));
        buffer.Add((byte)(value >> 16));
        buffer.Add((byte)(value >> 8));
        buffer.Add((byte)value);
    }
}
