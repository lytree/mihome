using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace MiHome.Desktop.Services;

/// <summary>
/// 自定义强调色：把 WinUI 主题里的几个强调色画刷换成用户选的颜色。
/// 跟随系统时移除覆盖，交还给系统主题。
/// </summary>
public static class AccentColorService
{
    private static readonly string[] BrushKeys =
    {
        "AccentFillColorDefaultBrush",
        "AccentFillColorSecondaryBrush",
        "AccentFillColorTertiaryBrush",
        "AccentFillColorDisabledBrush",
        "AccentButtonBackground",
        "AccentButtonBackgroundPointerOver",
        "AccentButtonBackgroundPressed",
        "ToggleSwitchFillOn",
        "ToggleSwitchFillOnPointerOver",
        "ToggleSwitchFillOnPressed",
        "SystemControlHighlightAccentBrush",
        "ProgressBarForeground",
    };

    private static bool _applied;

    /// <summary>常用预设（名称 → <c>#RRGGBB</c>）。</summary>
    public static IReadOnlyList<(string Name, string Hex)> Presets { get; } = new[]
    {
        ("绿色", "#107C10"),
        ("粉色", "#E3008C"),
        ("黄色", "#FFB900"),
        ("蓝色", "#0078D4"),
    };

    /// <summary>当前是否覆盖了系统强调色。</summary>
    public static bool IsOverridden => _applied;

    /// <summary>应用强调色；<paramref name="hex"/> 为空或非法时恢复系统色。</summary>
    public static bool Apply(string? hex)
    {
        var resources = Application.Current?.Resources;
        if (resources is null)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(hex) || !TryParse(hex, out var color))
        {
            Restore(resources);
            return true;
        }

        var primary = new SolidColorBrush(color);
        resources["AccentFillColorDefaultBrush"] = primary;
        resources["AccentFillColorSecondaryBrush"] = new SolidColorBrush(WithAlpha(color, 0.9));
        resources["AccentFillColorTertiaryBrush"] = new SolidColorBrush(WithAlpha(color, 0.8));
        resources["AccentFillColorDisabledBrush"] = new SolidColorBrush(WithAlpha(color, 0.4));
        resources["AccentButtonBackground"] = primary;
        resources["AccentButtonBackgroundPointerOver"] = new SolidColorBrush(WithAlpha(color, 0.9));
        resources["AccentButtonBackgroundPressed"] = new SolidColorBrush(WithAlpha(color, 0.8));
        resources["ToggleSwitchFillOn"] = primary;
        resources["ToggleSwitchFillOnPointerOver"] = new SolidColorBrush(WithAlpha(color, 0.9));
        resources["ToggleSwitchFillOnPressed"] = new SolidColorBrush(WithAlpha(color, 0.8));
        resources["SystemControlHighlightAccentBrush"] = primary;
        resources["ProgressBarForeground"] = primary;

        _applied = true;
        return true;
    }

    /// <summary>解析 <c>#RRGGBB</c> / <c>#AARRGGBB</c>。</summary>
    public static bool TryParse(string value, out Color color)
    {
        color = default;
        var match = Regex.Match(value.Trim(), @"^#?([0-9a-fA-F]{6}|[0-9a-fA-F]{8})$");
        if (!match.Success)
        {
            return false;
        }

        var hex = match.Groups[1].Value;
        byte a = 255;
        var offset = 0;
        if (hex.Length == 8)
        {
            a = ParseByte(hex, 0);
            offset = 2;
        }

        color = Color.FromArgb(a, ParseByte(hex, offset), ParseByte(hex, offset + 2), ParseByte(hex, offset + 4));
        return true;
    }

    private static byte ParseByte(string hex, int start)
        => byte.Parse(hex.AsSpan(start, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static Color WithAlpha(Color color, double alpha)
        => Color.FromArgb((byte)Math.Round(alpha * 255), color.R, color.G, color.B);

    private static void Restore(ResourceDictionary resources)
    {
        if (!_applied)
        {
            return;
        }

        foreach (var key in BrushKeys)
        {
            resources.Remove(key);
        }

        _applied = false;
    }
}
