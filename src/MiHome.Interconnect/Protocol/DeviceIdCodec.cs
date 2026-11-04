using System.Globalization;

namespace MiHome.Interconnect.Protocol;

/// <summary>
/// 原生 <c>FileAdapter</c> 的 deviceId 编码规则：按十六进制解析，事件/状态回写 8 位小写 hex。
/// <para>以 HC 协议为准；MiSmartShare 的字符串 id 不参与这里的规范化。</para>
/// </summary>
public static class DeviceIdCodec
{
    private const int NativeHexLength = 8;

    /// <summary>
    /// 规范化 deviceId：去空白与 <c>0x</c> 前缀；1–8 位十六进制 → 固定 8 位小写。
    /// 其它形式（含 SmartShare 的 <c>mock-xiaomi-15</c>）原样返回，避免改坏补充后端能识别的 id。
    /// </summary>
    public static string? Normalize(string? deviceId)
    {
        if (deviceId is null)
        {
            return null;
        }

        var text = deviceId.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            text = text[2..];
        }

        if (text.Length is < 1 or > NativeHexLength || !IsHex(text))
        {
            return text;
        }

        var value = ulong.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return value.ToString("x8", CultureInfo.InvariantCulture);
    }

    /// <summary>是否已经是原生接受的 8 位小写十六进制。</summary>
    public static bool IsNativeHex(string? deviceId)
    {
        if (deviceId is null || deviceId.Length != NativeHexLength)
        {
            return false;
        }

        foreach (var ch in deviceId)
        {
            if (!char.IsDigit(ch) && ch is not ('a' or 'b' or 'c' or 'd' or 'e' or 'f'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary><c>"10001"</c> 与 <c>"00010001"</c> 视为同一台设备。</summary>
    public static bool AreEquivalent(string? left, string? right)
    {
        var a = Normalize(left);
        var b = Normalize(right);
        return a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsHex(string text)
    {
        foreach (var ch in text)
        {
            if (!char.IsAsciiHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }
}
