using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MiHome.Desktop.Services;

/// <summary>
/// AwAUI 界面的主题色板：浅色 / 深色两套数值与 WPF 的 Colors.*.xaml 一一对应，
/// 以 CSS 自定义属性（<c>--xxx</c>）注入到每个窗口的根节点。
/// </summary>
public static class UiTheme
{
    private const string DefaultAccent = "#3482FF";

    private static string _accent = DefaultAccent;

    /// <summary>当前是否为深色。</summary>
    public static bool IsDark { get; private set; } = true;

    /// <summary>当前窗口背景图（相对输出目录的路径）。</summary>
    public static string BackgroundImagePath => IsDark
        ? "Assets/background/mainwindowacrylicdark.png"
        : "Assets/background/mainwindowacryliclight.png";

    /// <summary>主题或强调色变化后触发。</summary>
    public static event EventHandler? Changed;

    /// <summary>根节点内联样式：一次性声明全部 CSS 变量。</summary>
    public static string CssVariables { get; private set; } = Build(IsDark, _accent);

    /// <summary>当前强调色的 <c>#RRGGBB</c>。</summary>
    public static string AccentHex => _accent;

    /// <summary>切换深浅色；颜色没变化时不触发事件。</summary>
    public static void SetDark(bool dark)
    {
        if (dark == IsDark)
        {
            return;
        }

        IsDark = dark;
        Rebuild();
    }

    /// <summary>设置强调色（非法或为空时恢复默认）。返回是否发生颜色变化。</summary>
    public static bool SetAccent(string? hex)
    {
        var normalized = AccentColorService.TryParse(hex, out var color)
            ? ColorToHex(color)
            : DefaultAccent;
        if (string.Equals(normalized, _accent, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        _accent = normalized;
        Rebuild();
        return true;
    }

    private static void Rebuild()
    {
        CssVariables = Build(IsDark, _accent);
        Changed?.Invoke(null, EventArgs.Empty);
    }

    private static string Build(bool dark, string accentHex)
    {
        var sb = new StringBuilder(4096);
        void V(string name, string value)
        {
            sb.Append("--").Append(name).Append(':').Append(value).Append(';');
        }

        var accent = Parse(accentHex);
        var hover = Lighten(accent, 0.12);
        var pressed = Darken(accent, 0.12);
        var soft = dark ? Rgba(accent, 0.20) : Rgba(accent, 0.10);

        V("accent", Rgb(accent));
        V("accent-hover", Rgb(hover));
        V("accent-pressed", Rgb(pressed));
        V("accent-soft", soft);
        V("input-focus", Rgb(accent));
        V("main-bg", BackgroundImagePath);

        if (dark)
        {
            // ---------------- 深色（数值来自旧 Colors.Dark.xaml）
            V("window-bg", "#202124");
            V("window-frame-border", "rgba(255,255,255,0.16)");
            V("titlebar-text", "rgba(255,255,255,0.9)");
            V("caption-hover", "rgba(255,255,255,0.1)");
            V("caption-pressed", "rgba(255,255,255,0.15)");
            V("nav-rail-fg", "rgba(255,255,255,0.7)");
            V("nav-rail-hover", "rgba(255,255,255,0.27)");
            V("nav-rail-active", "rgba(255,255,255,0.2)");
            V("nav-rail-active-fg", "#478FFF");
            V("panel-bg", "#2C313B");
            V("panel-bg-alt", "#252A32");
            V("acrylic-base", "rgba(0,0,0,0.73)");
            V("acrylic-body", "rgba(39,39,39,0)");
            V("acrylic-lift", "rgba(255,255,255,0)");
            V("acrylic-tint", "rgba(109,109,109,0)");
            V("text-primary", "#E8E8E8");
            V("text-secondary", "#A0A0A0");
            V("text-tertiary", "#7A7F87");
            V("text-error", "#FF6A55");
            V("card-text-primary", "rgba(255,255,255,0.95)");
            V("cc-primary", "rgba(255,255,255,0.95)");
            V("cc-secondary", "rgba(255,255,255,0.5)");
            V("cc-label", "rgba(255,255,255,0.5)");
            V("link", "#5AA2FF");
            V("success", "#05C575");
            V("warning", "#FFB020");
            V("error", "#FF6A55");
            V("danger", "#FE3333");
            V("card-fill", "rgba(255,255,255,0.1)");
            V("card-fill-solid", "#262A30");
            V("card-border", "rgba(255,255,255,0.08)");
            V("card-hover", "rgba(255,255,255,0.08)");
            V("divider", "rgba(255,255,255,0.08)");
            V("separator", "rgba(255,255,255,0.08)");
            V("icon-bg", "rgba(255,255,255,0.08)");
            V("avatar-fill", "rgba(255,255,255,0.08)");
            V("nav-panel", "rgba(255,255,255,0.1)");
            V("nav-item-hover", "rgba(255,255,255,0.08)");
            V("nav-item-selected", "rgba(52,130,255,0.2)");
            V("nav-item-selected-fg", "rgba(255,255,255,0.95)");
            V("nav-item-fg", "#C3C8D0");
            V("nav-group-fg", "#8A8F97");
            V("input-bg", "#3D3D3D");
            V("input-border", "#555555");
            V("btn-disabled", "#555555");
            V("btn-normal", "#2D2D2D");
            V("btn-hover", "#3D3D3D");
            V("btn-click", "#252525");
            V("progress-track", "rgba(255,255,255,0.12)");
            V("tooltip-bg", "#2D2D2D");
            V("tooltip-border", "rgba(255,255,255,0.15)");
            V("tooltip-fg", "rgba(255,255,255,0.95)");
            V("cc-device-fill", "rgba(255,255,255,0.04)");
            V("cc-device-hover", "rgba(255,255,255,0.1)");
            V("cc-device-pressed", "rgba(255,255,255,0.06)");
            V("cc-segment-track", "rgba(255,255,255,0.1)");
            V("cc-tip-bg", "rgba(52,130,255,0.12)");
            V("cc-tip-border", "rgba(52,130,255,0.4)");
            V("cc-card-border", "rgba(255,255,255,0.67)");
            V("func-bg", "#2D2D2D");
            V("func-hover", "#3D3D3D");
            V("func-pressed", "#252525");
            V("func-border", "rgba(255,255,255,0.15)");
            V("func-checked-icon-bg", "rgba(255,255,255,0.15)");
            V("func-desc", "rgba(204,204,204,0.5)");
            V("device-icon-fill", "#1F2A30");
            V("device-center-status", "#6FA8FF");
            V("circle-dark-fill", "rgba(255,255,255,0.09)");
            V("circle-hover", "rgba(255,255,255,0.19)");
            V("subtoast-bg", "rgba(255,255,255,0.06)");
            V("subtoast-text", "rgba(255,255,255,0.95)");
            V("subtoast-error", "#FE6666");
            V("midrop-primary", "rgba(255,255,255,0.95)");
            V("midrop-secondary", "rgba(255,255,255,0.5)");
            V("midrop-size", "rgba(255,255,255,0.3)");
            V("midrop-divider", "rgba(255,255,255,0.14)");
            V("midrop-accent", "#478FFF");
            V("midrop-progress-track", "rgba(255,255,255,0.2)");
            V("midrop-hover-track", "rgba(255,255,255,0.2)");
            V("midrop-device-card", "rgba(255,255,255,0.08)");
            V("midrop-card-hover", "rgba(255,255,255,0.12)");
            V("midrop-file-icon-bg", "rgba(255,255,255,0.1)");
            V("midrop-error", "#FE3333");
            V("midrop-badge", "#66A1FF");
            V("midrop-badge-border", "#EDF1F7");
            V("cancel-bg", "#2C313B");
            V("cancel-primary", "rgba(255,255,255,0.95)");
            V("cancel-title", "rgba(255,255,255,0.6)");
            V("cancel-secondary", "rgba(255,255,255,0.4)");
            V("cancel-close-btn", "rgba(255,255,255,0.1)");
            V("cancel-close-icon", "rgba(255,255,255,0.5)");
            V("cancel-secondary-btn", "rgba(255,255,255,0.08)");
            V("cancel-secondary-fg", "rgba(255,255,255,0.95)");
            V("cancel-primary-btn", "#478FFF");
            V("cancel-primary-fg", "#FFFFFF");
            V("tray-bg", "#2C313B");
            V("tray-primary", "rgba(255,255,255,0.95)");
            V("tray-secondary", "rgba(255,255,255,0.5)");
            V("tray-separator", "rgba(255,255,255,0.2)");
            V("tray-hover", "#3D3D3D");
            V("tray-press", "#252525");
            V("toast-bg", "#2B3038");
            V("toast-text", "#E8E8E8");
            V("toast-border", "rgba(255,255,255,0.15)");
        }
        else
        {
            // ---------------- 浅色（数值来自旧 Colors.Light.xaml）
            V("window-bg", "#F3F3F3");
            V("window-frame-border", "rgba(0,0,0,0.16)");
            V("titlebar-text", "rgba(0,0,0,0.8)");
            V("caption-hover", "rgba(0,0,0,0.04)");
            V("caption-pressed", "rgba(0,0,0,0.08)");
            V("nav-rail-fg", "rgba(0,0,0,0.6)");
            V("nav-rail-hover", "rgba(0,0,0,0.04)");
            V("nav-rail-active", "rgba(255,255,255,0.4)");
            V("nav-rail-active-fg", "#3482FF");
            V("panel-bg", "#F3F3F3");
            V("panel-bg-alt", "#FFFFFF");
            V("acrylic-base", "rgba(0,0,0,0.04)");
            V("acrylic-body", "rgba(255,255,255,0.8)");
            V("acrylic-lift", "rgba(255,255,255,0.4)");
            V("acrylic-tint", "rgba(109,109,109,0.1)");
            V("text-primary", "#1D2129");
            V("text-secondary", "#888C94");
            V("text-tertiary", "#A6ABB3");
            V("text-error", "#FA311B");
            V("card-text-primary", "#1D2129");
            V("cc-primary", "rgba(0,0,0,0.8)");
            V("cc-secondary", "rgba(0,0,0,0.6)");
            V("cc-label", "rgba(0,0,0,0.7)");
            V("link", "#0D84FF");
            V("success", "#05C575");
            V("warning", "#FF9800");
            V("error", "#FA311B");
            V("danger", "#FE3333");
            V("card-fill", "rgba(255,255,255,0.7)");
            V("card-fill-solid", "#FFFFFF");
            V("card-border", "rgba(0,0,0,0.08)");
            V("card-hover", "rgba(0,0,0,0.04)");
            V("divider", "rgba(0,0,0,0.08)");
            V("separator", "rgba(0,0,0,0.08)");
            V("icon-bg", "rgba(0,0,0,0.05)");
            V("avatar-fill", "rgba(0,0,0,0.04)");
            V("nav-panel", "rgba(255,255,255,0.4)");
            V("nav-item-hover", "rgba(0,0,0,0.06)");
            V("nav-item-selected", "rgba(52,130,255,0.1)");
            V("nav-item-selected-fg", "#1D2129");
            V("nav-item-fg", "#4A4F57");
            V("nav-group-fg", "#8A8F97");
            V("input-bg", "#FFFFFF");
            V("input-border", "#C9CDD4");
            V("btn-disabled", "#CCCCCC");
            V("btn-normal", "#F7FBFE");
            V("btn-hover", "#F0F0F0");
            V("btn-click", "#E8E8E8");
            V("progress-track", "rgba(0,0,0,0.12)");
            V("tooltip-bg", "#FFFFFF");
            V("tooltip-border", "rgba(0,0,0,0.08)");
            V("tooltip-fg", "rgba(0,0,0,0.8)");
            V("cc-device-fill", "rgba(0,0,0,0.06)");
            V("cc-device-hover", "rgba(0,0,0,0.08)");
            V("cc-device-pressed", "rgba(0,0,0,0.04)");
            V("cc-segment-track", "rgba(0,0,0,0.04)");
            V("cc-tip-bg", "rgba(230,239,255,0.9)");
            V("cc-tip-border", "rgba(153,192,255,0.6)");
            V("cc-card-border", "#FFFFFF");
            V("func-bg", "#FFFFFF");
            V("func-hover", "#F5F5F5");
            V("func-pressed", "#EBEBEB");
            V("func-border", "rgba(0,0,0,0.1)");
            V("func-checked-icon-bg", "rgba(255,255,255,0.15)");
            V("func-desc", "rgba(51,51,51,0.6)");
            V("device-icon-fill", "#F0F2F2");
            V("device-center-status", "#3482FF");
            V("circle-dark-fill", "rgba(255,255,255,0.7)");
            V("circle-hover", "rgba(0,0,0,0.09)");
            V("subtoast-bg", "#F2F7FF");
            V("subtoast-text", "rgba(29,33,41,0.8)");
            V("subtoast-error", "#FE3333");
            V("midrop-primary", "rgba(0,0,0,0.8)");
            V("midrop-secondary", "rgba(0,0,0,0.4)");
            V("midrop-size", "rgba(0,0,0,0.2)");
            V("midrop-divider", "rgba(0,0,0,0.08)");
            V("midrop-accent", "#3482FF");
            V("midrop-progress-track", "rgba(0,0,0,0.12)");
            V("midrop-hover-track", "rgba(0,0,0,0.04)");
            V("midrop-device-card", "#FFFFFF");
            V("midrop-card-hover", "rgba(0,0,0,0.04)");
            V("midrop-file-icon-bg", "rgba(0,0,0,0.06)");
            V("midrop-error", "#FA311B");
            V("midrop-badge", "#66A1FF");
            V("midrop-badge-border", "#F5F7FF");
            V("cancel-bg", "#F2F7FF");
            V("cancel-primary", "rgba(0,0,0,0.8)");
            V("cancel-title", "rgba(0,0,0,0.6)");
            V("cancel-secondary", "rgba(0,0,0,0.4)");
            V("cancel-close-btn", "rgba(0,0,0,0.06)");
            V("cancel-close-icon", "rgba(0,0,0,0.4)");
            V("cancel-secondary-btn", "rgba(0,0,0,0.04)");
            V("cancel-secondary-fg", "rgba(0,0,0,0.8)");
            V("cancel-primary-btn", "#3482FF");
            V("cancel-primary-fg", "#FFFFFF");
            V("tray-bg", "#F7FBFE");
            V("tray-primary", "#1D2129");
            V("tray-secondary", "#8691A7");
            V("tray-separator", "#DDDDDD");
            V("tray-hover", "#F0F0F0");
            V("tray-press", "#F7F7F7");
            V("toast-bg", "#F2F7FF");
            V("toast-text", "rgba(29,33,41,0.8)");
            V("toast-border", "rgba(0,0,0,0.08)");
        }

        V("white", "#FFFFFF");
        return sb.ToString();
    }

    private static (byte R, byte G, byte B) Parse(string hex)
    {
        var h = hex.Trim().TrimStart('#');
        if (h.Length == 8)
        {
            h = h[2..];
        }

        return (
            byte.Parse(h.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(h.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(h.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    private static string ColorToHex(System.Drawing.Color color)
        => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static string Rgb((byte R, byte G, byte B) c) => $"rgb({c.R},{c.G},{c.B})";

    private static string Rgba((byte R, byte G, byte B) c, double alpha) => $"rgba({c.R},{c.G},{c.B},{alpha:0.##})";

    private static (byte R, byte G, byte B) Lighten((byte R, byte G, byte B) c, double amount) => (
        (byte)Math.Clamp(c.R + (255 - c.R) * amount, 0, 255),
        (byte)Math.Clamp(c.G + (255 - c.G) * amount, 0, 255),
        (byte)Math.Clamp(c.B + (255 - c.B) * amount, 0, 255));

    private static (byte R, byte G, byte B) Darken((byte R, byte G, byte B) c, double amount) => (
        (byte)(c.R * (1 - amount)),
        (byte)(c.G * (1 - amount)),
        (byte)(c.B * (1 - amount)));
}
