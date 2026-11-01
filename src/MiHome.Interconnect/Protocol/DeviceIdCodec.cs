using System.Globalization;

namespace MiHome.Interconnect.Protocol;

/// <summary>
/// 设备 ID 编解码（实测自原生 FileAdapter）：
/// 原生按 <c>std::stoul(deviceId, nullptr, 16)</c> 解析传入的 deviceId，事件与状态里统一回写
/// 8 位小写十六进制（如 <c>"10001"</c> → <c>"00010001"</c>、<c>"C11CDE2B"</c> → <c>"c11cde2b"</c>）。
/// 非十六进制串（Mock 设备 <c>"mock-xiaomi-15"</c> 之类）原样透传，避免把本地/Mock id 改坏。
/// </summary>
public static class DeviceIdCodec
{
    /// <summary>原生 errno 的 deviceId 位宽：32 位无符号值 → 固定 8 位十六进制。</summary>
    private const int NativeHexLength = 8;

    /// <summary>
    /// 规范化为原生可接受的 8 位小写十六进制；无法按十六进制解析时返回原值（去首尾空白），空值返回 null。
    /// </summary>
    public static string? Normalize(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return null;
        }

        var text = deviceId.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            text = text[2..];
        }

        if (text.Length is 0 or > NativeHexLength)
        {
            return deviceId.Trim();
        }

        foreach (var c in text)
        {
            if (!Uri.IsHexDigit(c))
            {
                return deviceId.Trim();
            }
        }

        var value = uint.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return value.ToString("x8", CultureInfo.InvariantCulture);
    }

    /// <summary>是否为原生能接受的十六进制 deviceId。</summary>
    public static bool IsNativeHex(string? deviceId)
    {
        var normalized = Normalize(deviceId);
        return normalized is not null && normalized.Length == NativeHexLength && IsHex(normalized);
    }

    /// <summary>两个 deviceId 是否指向同一设备（<c>"10001"</c> 与 <c>"00010001"</c> 等价）。</summary>
    public static bool AreEquivalent(string? left, string? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        return string.Equals(Normalize(left), Normalize(right), StringComparison.Ordinal);
    }

    private static bool IsHex(string text)
    {
        foreach (var c in text)
        {
            if (!Uri.IsHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }
}
