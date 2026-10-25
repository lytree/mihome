using System.Text;

namespace MiHome.Ble;

/// <summary>
/// 米家 BLE 的 GATT UUID 常量（Mi Service，服务 UUID 0xFE95）。
/// </summary>
/// <remarks>
/// <para>
/// 16 位 UUID 按 Bluetooth SIG 基数 <c>0000xxxx-0000-1000-8000-00805f9b34fb</c> 展开。
/// 特征值表来自小米官方《米家 BLE 连接协议 - Mi Service》：
/// </para>
/// <list type="bullet">
/// <item><c>0x0001</c> Token（写/通知，12 字节）</item>
/// <item><c>0x0002</c> Product ID（读，2 字节）</item>
/// <item><c>0x0004</c> Version（读，10 字节）</item>
/// <item><c>0x0005</c> WiFi 配置（写/通知）</item>
/// <item><c>0x0010</c> Authentication（写，4 字节）</item>
/// <item><c>0x0013</c> Device ID（读/写，20 字节）</item>
/// <item><c>0x0014</c> Beacon Key（读，12 字节）</item>
/// <item><c>0x0015</c> Device List（写/通知，20 字节）</item>
/// <item><c>0x0016</c> Security Auth（写/通知，20 字节）</item>
/// </list>
/// </remarks>
public static class MiBleUuids
{
    /// <summary>Bluetooth SIG 16 位 UUID 的基数后缀。</summary>
    public const string BluetoothBase = "-0000-1000-8000-00805f9b34fb";

    /// <summary>Mi Service（MiBeacon 广播与 GATT 服务）。</summary>
    public static readonly Guid MiService = Expand(0xFE95);

    /// <summary>Token 特征值（写/通知，12 字节）。</summary>
    public static readonly Guid Token = Expand(0x0001);

    /// <summary>Product ID 特征值（读，2 字节小端）。</summary>
    public static readonly Guid ProductId = Expand(0x0002);

    /// <summary>Version 特征值（读，10 字节）。</summary>
    public static readonly Guid Version = Expand(0x0004);

    /// <summary>WiFi 配置特征值（写/通知）。</summary>
    public static readonly Guid WifiConfig = Expand(0x0005);

    /// <summary>Authentication 特征值（写，4 字节）。</summary>
    public static readonly Guid Authentication = Expand(0x0010);

    /// <summary>Device ID 特征值（读/写，20 字节）。</summary>
    public static readonly Guid DeviceId = Expand(0x0013);

    /// <summary>Beacon Key 特征值（读，12 字节）。</summary>
    public static readonly Guid BeaconKey = Expand(0x0014);

    /// <summary>Device List 特征值（写/通知，20 字节）。</summary>
    public static readonly Guid DeviceList = Expand(0x0015);

    /// <summary>Security Auth 特征值（写/通知，20 字节）。</summary>
    public static readonly Guid SecurityAuth = Expand(0x0016);

    /// <summary>把 16 位短 UUID 展开为完整的 Bluetooth SIG UUID。</summary>
    public static Guid Expand(ushort shortUuid)
        => new("0000" + shortUuid.ToString("x4") + BluetoothBase);

    /// <summary>把十六进制 MAC（任意分隔符）解析成 6 字节（网络序，即显示顺序）。</summary>
    public static byte[] ParseAddress(string address)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);

        var hex = address.Replace(":", string.Empty).Replace("-", string.Empty);
        if (hex.Length != 12 || !IsHex(hex))
        {
            throw new FormatException($"无法解析 MAC 地址：{address}");
        }

        return Convert.FromHexString(hex);
    }

    /// <summary>把 6 字节 MAC 格式化为 <c>AA:BB:CC:DD:EE:FF</c>（大写、冒号分隔）。</summary>
    /// <remarks>输入按显示顺序存放；MiBeacon 帧里的 MAC 是反序的，解析时先反转。</remarks>
    public static string FormatAddress(ReadOnlySpan<byte> address)
    {
        if (address.Length != 6)
        {
            throw new ArgumentException("MAC 地址必须是 6 字节", nameof(address));
        }

        var builder = new StringBuilder(17);
        for (var i = 0; i < 6; i++)
        {
            if (i > 0)
            {
                builder.Append(':');
            }

            builder.Append(address[i].ToString("X2"));
        }

        return builder.ToString();
    }

    private static bool IsHex(string value)
    {
        foreach (var c in value)
        {
            if (!Uri.IsHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }
}
