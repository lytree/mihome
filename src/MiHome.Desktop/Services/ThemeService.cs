using Microsoft.Win32;

namespace MiHome.Desktop.Services;

/// <summary>
/// 浅色 / 深色主题切换：更新 AwAUI 界面的 CSS 变量色板，并通知页面与图标刷新。
/// </summary>
public static class ThemeService
{
    /// <summary>当前是否为深色。</summary>
    public static bool IsDark => UiTheme.IsDark;

    /// <summary>主题变化后触发（AccentColorService 也走同一条刷新链路）。</summary>
    public static event EventHandler? ThemeChanged;

    private static bool _wired;

    /// <summary>按设置值（<c>system</c> / <c>light</c> / <c>dark</c>）应用主题。</summary>
    public static void Apply(string theme)
    {
        EnsureWired();
        var dark = theme switch
        {
            "light" => false,
            "dark" => true,
            _ => IsSystemDark(),
        };

        UiTheme.SetDark(dark);
    }

    /// <summary>强制重放一次（启动时第一次调用就应用设置）。</summary>
    public static void ApplyInitial(string theme)
    {
        EnsureWired();
        UiTheme.SetDark(theme switch
        {
            "light" => false,
            "dark" => true,
            _ => IsSystemDark(),
        });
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

    private static void EnsureWired()
    {
        if (_wired)
        {
            return;
        }

        _wired = true;
        UiTheme.Changed += (_, e) => ThemeChanged?.Invoke(null, e);
    }
}
