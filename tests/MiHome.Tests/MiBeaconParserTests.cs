using MiHome.Ble;
using MiHome.Ble.Beacon;
using MiHome.Channels;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// MiBeacon 广播解析测试。加密向量取自 Home Assistant <c>xiaomi_ble</c> 的公开测试数据
/// （真实设备的真实抓包），是本实现的黄金向量。
/// </summary>
public class MiBeaconParserTests
{
    // ---- v5 加密黄金向量（HA xiaomi_ble tests/test_parser.py）----

    private const string Cgg1Hex = "5858480b685f12342d585a0b1841e2aa000e00a4964fb5";
    private const string Cgg1Mac = "5A:58:2D:34:12:5F";
    private const string Cgg1Key = "814aac74c4f17b6c1581e1ab87816b99";

    private const string Cgdk2Hex = "58586f0607892012342d585f176dd54f0200002fa453fa";
    private const string Cgdk2Mac = "58:2D:34:12:20:89";
    private const string Cgdk2Key = "a3bfe9853dd85a620debe3620caaa351";

    private const string Lywsd03mmcHex = "58585b0550f4830238c1a495ef58763c26000097e2abb5";
    private const string Lywsd03mmcMac = "A4:C1:38:02:83:F4";
    private const string Lywsd03mmcKey = "e9ea895fac7cca6d30532432a516f3a8";

    private const string Mjwsd06mmcHex = "4859b5553a8699bda053448f1200005b046d6a";
    private const string Mjwsd06mmcMac = "A4:C1:38:80:15:07";
    private const string Mjwsd06mmcKey = "4d8f1373fb4d3bab557d0ebd1c78f8c4";

    private readonly MiBeaconParser _parser = new();

    [Fact]
    public void Parse_Cgg1_EncryptedHumidity()
    {
        var result = _parser.Parse(Convert.FromHexString(Cgg1Hex), Cgg1Mac, rssi: -60,
            Convert.FromHexString(Cgg1Key));

        Assert.Null(result.Error);
        Assert.False(result.DecryptionFailed);

        var frame = result.Frame!;
        Assert.Equal(5, frame.Version);
        Assert.Equal(0x0B48, frame.ProductId);
        Assert.Equal(0x68, frame.FrameCounter);
        Assert.Equal(Cgg1Mac, frame.MacText);
        Assert.True(frame.Encrypted);

        var humidity = Assert.Single(result.Readings);
        Assert.Equal("humidity", humidity.Name);
        Assert.Equal(59.6, humidity.Value);
        Assert.Equal("%", humidity.Unit);
        Assert.False(humidity.IsEvent);
        Assert.Equal(0x1006, humidity.ObjectId);
    }

    [Fact]
    public void Parse_Cgdk2_EncryptedTemperature()
    {
        var result = _parser.Parse(Convert.FromHexString(Cgdk2Hex), Cgdk2Mac, rssi: -60,
            Convert.FromHexString(Cgdk2Key));

        var temperature = Assert.Single(result.Readings);
        Assert.Equal("temperature", temperature.Name);
        Assert.Equal(22.6, temperature.Value);
        Assert.Equal("°C", temperature.Unit);
        Assert.Equal(0x1004, temperature.ObjectId);
    }

    [Fact]
    public void Parse_Lywsd03mmc_EncryptedHumidity()
    {
        var result = _parser.Parse(Convert.FromHexString(Lywsd03mmcHex), Lywsd03mmcMac, rssi: -60,
            Convert.FromHexString(Lywsd03mmcKey));

        var humidity = Assert.Single(result.Readings);
        Assert.Equal("humidity", humidity.Name);
        // 该型号固件把湿度再乘了 10（HA 对此型号会再除一次），通用解析保留 46.7
        Assert.Equal(46.7, humidity.Value);
    }

    [Fact]
    public void Parse_Mjwsd06mmc_FrameWithoutMac_FallsBackToSourceAddress()
    {
        var result = _parser.Parse(Convert.FromHexString(Mjwsd06mmcHex), Mjwsd06mmcMac, rssi: -60,
            Convert.FromHexString(Mjwsd06mmcKey));

        var temperature = Assert.Single(result.Readings);
        Assert.Equal("temperature", temperature.Name);
        Assert.Equal(25.2f, temperature.Value); // 0x4801 是 float，精度按 float 比较

        // 帧内不带 MAC，但结果里应该用广播源地址补齐
        Assert.Equal(Mjwsd06mmcMac, result.Frame!.MacText);
    }

    [Fact]
    public void Parse_EncryptedWithoutKey_ReportsNeedsBindKey()
    {
        var result = _parser.Parse(Convert.FromHexString(Cgg1Hex), Cgg1Mac);

        Assert.NotNull(result.Frame);
        Assert.True(result.NeedsBindKey);
        Assert.False(result.DecryptionFailed);
        Assert.Empty(result.Readings);
    }

    [Fact]
    public void Parse_EncryptedWithWrongKey_ReportsDecryptionFailed()
    {
        var result = _parser.Parse(Convert.FromHexString(Cgg1Hex), Cgg1Mac, bindKey: RandomKey());

        Assert.NotNull(result.Frame);
        Assert.False(result.NeedsBindKey);
        Assert.True(result.DecryptionFailed);
        Assert.Empty(result.Readings);
    }

    // ---- v2/v3 旧版 ----

    [Fact]
    public void Parse_V3LegacyFrame_WithoutKey_ReportsNeedsBindKey()
    {
        // YLKG07YL 旋钮开关（HA xiaomi_ble：test_encryption_needs_v2）
        var result = _parser.Parse(
            Convert.FromHexString("5830b603d28b98c54124f8c3491476757e00000099"),
            "F8:24:41:C5:98:8B");

        var frame = result.Frame!;
        Assert.Equal(3, frame.Version);
        Assert.True(frame.Encrypted);
        Assert.True(result.NeedsBindKey);
        Assert.Equal(0x03B6, frame.ProductId);
    }

    [Fact]
    public void Parse_V3LegacyFrame_WrongKey_ProducesGarbage()
    {
        var result = _parser.Parse(
            Convert.FromHexString("5830b603d28b98c54124f8c3491476757e00000099"),
            "F8:24:41:C5:98:8B",
            bindKey: Convert.FromHexString("b853075158487aa39a5b5ea9"));

        // 旧版解密不校验标签，垃圾数据的典型表现是解不出任何合法 object
        Assert.True(result.DecryptionFailed);
        Assert.Empty(result.Readings);
    }

    // ---- 明文帧 ----

    [Fact]
    public void Parse_PlainFrame_ReadsTemperature()
    {
        var frame = BuildPlainFrame((2 << 12) | 0x50, "A4:C1:38:12:34:56",
            new byte[] { 0x04, 0x10, 0x02, 0xE2, 0x00 });

        var result = _parser.Parse(frame);

        var temperature = Assert.Single(result.Readings);
        Assert.Equal("temperature", temperature.Name);
        Assert.Equal(22.6, temperature.Value);
        Assert.False(result.Frame!.Encrypted);
        Assert.Equal(2, result.Frame.Version);
    }

    [Fact]
    public void Parse_PlainFrame_ButtonEvent()
    {
        var frame = BuildPlainFrame((3 << 12) | 0x50, "A4:C1:38:12:34:56",
            new byte[] { 0x01, 0x10, 0x03, 0x01, 0x01, 0x00 });

        var result = _parser.Parse(frame);

        var button = Assert.Single(result.Readings);
        Assert.Equal("button", button.Name);
        Assert.True(button.IsEvent);
        Assert.Equal(new object?[] { 1, 1 }, button.Arguments);

        var deviceEvent = Assert.Single(MiBeaconParser.ToDeviceEvents(result));
        Assert.Equal("A4:C1:38:12:34:56", deviceEvent.Did);
        Assert.Equal(DeviceEventKind.Event, deviceEvent.Kind);
        Assert.Equal(0x1001, deviceEvent.Piid);
    }

    [Fact]
    public void Parse_PlainFrame_BatteryAndVoltage()
    {
        var frame = BuildPlainFrame((2 << 12) | 0x50, "A4:C1:38:12:34:56",
            new byte[] { 0x0A, 0x10, 0x03, 0x64, 0xB4, 0x0B });

        var battery = Assert.Single(_parser.Parse(frame).Readings);
        Assert.Equal("battery", battery.Name);
        Assert.Equal(100, battery.Value);
        Assert.Equal(new object?[] { 0x0BB4 }, battery.Arguments); // 电压原始毫伏
    }

    [Fact]
    public void Parse_PlainFrame_UnknownObjectIsPreserved()
    {
        var frame = BuildPlainFrame((2 << 12) | 0x50, "A4:C1:38:12:34:56",
            new byte[] { 0x77, 0x77, 0x02, 0x01, 0x02 });

        var result = _parser.Parse(frame);

        Assert.Empty(result.Readings);
        var unknown = Assert.Single(result.UnknownObjects);
        Assert.Equal(0x7777, unknown.Id);
        Assert.Equal(new byte[] { 0x01, 0x02 }, unknown.Data);
    }

    [Fact]
    public void Parse_MeshFrame_MarkedButNotDecoded()
    {
        var frame = BuildPlainFrame((5 << 12) | 0xD0, "A4:C1:38:12:34:56",
            new byte[] { 0x04, 0x10, 0x02, 0xE2, 0x00 });

        var result = _parser.Parse(frame);

        Assert.NotNull(result.Frame);
        Assert.True(result.Frame!.Mesh);
        Assert.Empty(result.Readings);
        Assert.Empty(result.UnknownObjects);
    }

    [Fact]
    public void Parse_MacMismatch_IsRejected()
    {
        var frame = BuildPlainFrame((2 << 12) | 0x50, "A4:C1:38:12:34:56",
            new byte[] { 0x04, 0x10, 0x02, 0xE2, 0x00 });

        var result = _parser.Parse(frame, "A4:C1:38:AA:BB:CC");

        Assert.Null(result.Frame);
        Assert.Contains("不一致", result.Error);
    }

    [Fact]
    public void Parse_CapabilityByte_IsConsumedBeforePayload()
    {
        // capability_include=1：MAC 后有一个 capability 字节 0x08（可连接）
        var frame = BuildPlainFrame((5 << 12) | 0x70, "A4:C1:38:12:34:56",
            new byte[] { 0x04, 0x10, 0x02, 0xE2, 0x00 }, capability: 0x08);

        var result = _parser.Parse(frame);

        Assert.Equal((byte)0x08, result.Frame!.Capability);
        Assert.Equal(22.6, Assert.Single(result.Readings).Value);
    }

    [Fact]
    public void Parse_TooShortData_ReturnsError()
    {
        var result = _parser.Parse(new byte[] { 0x58, 0x58, 0x48 });
        Assert.Null(result.Frame);
        Assert.NotNull(result.Error);
    }

    /// <summary>构造未加密的 MiBeacon 帧。</summary>
    private static byte[] BuildPlainFrame(int frctrl, string mac, byte[] objects, byte? capability = null)
    {
        var macBytes = MiBleUuids.ParseAddress(mac);
        var includeMac = (frctrl & 0x10) != 0;
        var includeCapability = (frctrl & 0x20) != 0;

        using var stream = new MemoryStream();
        stream.WriteByte((byte)(frctrl & 0xFF));
        stream.WriteByte((byte)(frctrl >> 8));
        stream.WriteByte(0x48); // product id 低字节
        stream.WriteByte(0x0B);
        stream.WriteByte(0x07); // frame counter

        if (includeMac)
        {
            for (var i = 5; i >= 0; i--)
            {
                stream.WriteByte(macBytes[i]);
            }
        }

        if (includeCapability)
        {
            stream.WriteByte(capability!.Value);
        }

        stream.Write(objects);
        return stream.ToArray();
    }

    private static byte[] RandomKey()
    {
        var key = new byte[16];
        Random.Shared.NextBytes(key);
        return key;
    }
}
