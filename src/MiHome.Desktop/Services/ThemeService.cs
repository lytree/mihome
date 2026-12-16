using Microsoft.Win32;
using System.Windows;

namespace MiHome.Desktop.Services;

/// <summary>
/// 浅色 / 深色主题切换：整套替换 App.xaml 合并字典里的第 0 本（色板）。
/// </summary>
/// <remarks>
/// 页面只写 <c>{DynamicResource ...}</c>，切换时不需要重建界面；SVG 图标有明暗两套变体，
/// 由 <see cref="ThemeChanged"/> 通知 <c>SvgIcon</c> 重新取图。
/// </remarks>
public static class ThemeService
{
    private const string LightUri = "Themes/Colors.Light.xaml";
    private const string DarkUri = "Themes/Colors.Dark.xaml";

    private static bool _applied;

    /// <summary>当前是否为深色。</summary>
    public static bool IsDark { get; private set; } = true;

    /// <summary>主题变化后触发（图标等非画刷资源需要主动刷新）。</summary>
    public static event EventHandler? ThemeChanged;

    /// <summary>按设置值（<c>system</c> / <c>light</c> / <c>dark</c>）应用主题。</summary>
    public static void Apply(string theme)
    {
        var dark = theme switch
        {
            "light" => false,
            "dark" => true,
            _ => IsSystemDark(),
        };

        if (_applied && dark == IsDark)
        {
            return;
        }

        var dictionaries = Application.Current?.Resources.MergedDictionaries;
        if (dictionaries is null || dictionaries.Count == 0)
        {
            return;
        }

        dictionaries[0] = new ResourceDictionary
        {
            Source = new Uri(dark ? DarkUri : LightUri, UriKind.Relative),
        };

        IsDark = dark;
        _applied = true;
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>强制重放一次（启动时第一次调用就走完整的替换流程）。</summary>
    public static void ApplyInitial(string theme)
    {
        _applied = false;
        Apply(theme);
    }

    /// <summary>读注册表判断系统是否为深色（读不到时按浅色）。</summary>
    private static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"读取系统主题失败：{ex.Message}");
            return false;
        }
    }
}
