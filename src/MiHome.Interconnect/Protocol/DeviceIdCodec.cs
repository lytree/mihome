using System.Globalization;

namespace MiHome.Interconnect.Protocol;

/// <summary>
/// 原生 <c>FileAdapter</c> 的 deviceId 编码规则：按十六进制解析，事件/状态回写 8 位小写 hex。
/// </summary>
public static class DeviceIdCodec
{
    private const int NativeHexLength = 8;

    /// <summary>
    /// 规范化 deviceId：去空白与 <c>0x</c> 前缀；1–8 位十六进制 → 固定 8 位小写。
    /// 其它形式原样返回，避免改坏原生能识别的 id。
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

    /// <summary>
    /// 发往原生时使用的 deviceId：**保持原生 <c>listDevices</c> 返回的原始大小写**。
    /// <para>
    /// 2026-11-05 实测定位：<c>listDevices</c> 返回 <c>"id":"7A6B12A2"</c>（大写），而
    /// <c>smart_share::DevicesManager</c> 的 <c>IsLyraDevice</c>/<c>IsConnectedByLyra</c>
    /// 是**按字符串精确匹配**查表。若把 id 改成小写再下发，查表失败 →
    /// <c>is lyra device: 0</c> → 走 <c>sdk_type 1</c>（PPCS/P2P 兜底）分支，
    /// 该分支拿到本端会话资源后既不建 cast 通道也不拉起 <c>MiScreenShare.exe</c>，
    /// 表现就是「点了完全没反应，手机零反应」。
    /// </para>
    /// <para>
    /// 历史数据（smart_share_log.txt）：大写 id 的 6 次打开全部 <c>is_lyra=1</c> 且成功，
    /// 小写 id 的 32 次全部 <c>is_lyra=0</c> 且失败。
    /// </para>
    /// </summary>
    public static string? ForNative(string? deviceId)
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

        // 已经是原生规范形式：原样返回，绝不改大小写。
        if (text.Length == NativeHexLength)
        {
            return text;
        }

        // 短形式补齐到 8 位，沿用调用方原本的大小写风格。
        var upper = false;
        foreach (var ch in text)
        {
            if (char.IsAsciiLetterUpper(ch))
            {
                upper = true;
                break;
            }
        }

        var value = ulong.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return value.ToString(upper ? "X8" : "x8", CultureInfo.InvariantCulture);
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
