using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace MiHome.Desktop.Services;

/// <summary>
/// 自定义强调色：覆盖色板里的强调色家族（AccentBrush / Hover / Pressed / Soft）。
/// 跟随系统时移除覆盖，交还给主题字典默认值（XPM 的 #3482FF）。
/// </summary>
public static class AccentColorService
{
    private static readonly string[] Keys =
    {
        "AccentBrush",
        "AccentHoverBrush",
        "AccentPressedBrush",
        "AccentSoftBrush",
        "InputFocusBrush",
    };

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
        if (Application.Current is not { } app)
        {
            return false;
        }

        var resources = app.Resources;

        if (string.IsNullOrWhiteSpace(hex) || !TryParse(hex, out var color))
        {
            if (!IsOverridden)
            {
                return true;
            }

            // 覆盖过的键消失后，DynamicResource 会回落到主题字典里的同键（这里保持键存在值不同，
            // 所以恢复时按当前主题重新赋值一次即可）
            var fallback = ThemeService.IsDark ? "#3482FF" : "#3482FF";
            if (TryParse(fallback, out var restored))
            {
                Assign(resources, restored);
            }

            IsOverridden = false;
            return true;
        }

        Assign(resources, color);
        IsOverridden = true;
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
        byte alpha = 255;
        var offset = 0;
        if (hex.Length == 8)
        {
            alpha = ParseByte(hex, 0);
            offset = 2;
        }

        color = Color.FromArgb(alpha, ParseByte(hex, offset), ParseByte(hex, offset + 2), ParseByte(hex, offset + 4));
        return true;
    }

    private static void Assign(ResourceDictionary resources, Color color)
    {
        resources["AccentBrush"] = Freeze(color, 1);
        resources["AccentHoverBrush"] = Freeze(Lighten(color, 0.12), 1);
        resources["AccentPressedBrush"] = Freeze(Darken(color, 0.12), 1);
        resources["AccentSoftBrush"] = Freeze(color, 0.16);
        resources["InputFocusBrush"] = Freeze(color, 1);
    }

    private static SolidColorBrush Freeze(Color color, double alpha)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(alpha * 255), color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    private static Color Lighten(Color color, double amount) => Color.FromRgb(
        (byte)Math.Clamp(color.R + (255 - color.R) * amount, 0, 255),
        (byte)Math.Clamp(color.G + (255 - color.G) * amount, 0, 255),
        (byte)Math.Clamp(color.B + (255 - color.B) * amount, 0, 255));

    private static Color Darken(Color color, double amount) => Color.FromRgb(
        (byte)(color.R * (1 - amount)),
        (byte)(color.G * (1 - amount)),
        (byte)(color.B * (1 - amount)));

    private static byte ParseByte(string hex, int start)
        => byte.Parse(hex.AsSpan(start, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
