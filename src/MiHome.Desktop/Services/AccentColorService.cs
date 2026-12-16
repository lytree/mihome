using System.Globalization;
using System.Text.RegularExpressions;

namespace MiHome.Desktop.Services;

/// <summary>
/// 自定义强调色：覆盖 CSS 变量里的强调色家族（accent / hover / pressed / soft）。
/// 跟随系统时恢复默认值（XPM 的 #3482FF）。
/// </summary>
public static class AccentColorService
{
    private const string DefaultAccent = "#3482FF";

    /// <summary>常用预设（名称 → <c>#RRGGBB</c>）。</summary>
    public static IReadOnlyList<(string Name, string Hex)> Presets { get; } = new[]
    {
        ("蓝色", "#3482FF"),
        ("绿色", "#107C10"),
        ("粉色", "#E3008C"),
        ("黄色", "#FFB900"),
    };

    /// <summary>当前是否覆盖了默认强调色。</summary>
    public static bool IsOverridden { get; private set; }

    /// <summary>应用强调色；<paramref name="hex"/> 为空或非法时恢复默认。</summary>
    public static bool Apply(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || !TryParse(hex, out _))
        {
            IsOverridden = false;
            UiTheme.SetAccent(DefaultAccent);
            return true;
        }

        IsOverridden = true;
        UiTheme.SetAccent(hex);
        return true;
    }

    /// <summary>解析 <c>#RRGGBB</c> / <c>#AARRGGBB</c>。</summary>
    public static bool TryParse(string? value, out System.Drawing.Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var match = Regex.Match(value.Trim(), @"^#?([0-9a-fA-F]{6}|[0-9a-fA-F]{8})$");
        if (!match.Success)
        {
            return false;
        }

        var hex = match.Groups[1].Value;
        var offset = 0;
        byte alpha = 255;
        if (hex.Length == 8)
        {
            alpha = ParseByte(hex, 0);
            offset = 2;
        }

        color = System.Drawing.Color.FromArgb(
            alpha,
            ParseByte(hex, offset),
            ParseByte(hex, offset + 2),
            ParseByte(hex, offset + 4));
        return true;
    }

    private static byte ParseByte(string hex, int start)
        => byte.Parse(hex.AsSpan(start, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
