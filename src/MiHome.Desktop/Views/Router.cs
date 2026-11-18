using System.Windows;

namespace MiHome.Desktop.Views;

/// <summary>导航 Tag → 页面实例（每次进入都新建，与原来的 Frame 行为一致）。</summary>
public static class Router
{
    /// <summary>按导航 Tag 创建页面。</summary>
    public static FrameworkElement Create(string tag) => tag switch
    {
        "ihome" => new InterconnectOverviewPage(),
        "environment" => new InterconnectEnvironmentPage(),
        "scenes" => new ScenesPage(),
        "automation" => new AutomationPage(),
        "notifications" => new NotificationsPage(),
        "logs" => new LogsPage(),
        "settings" => new SettingsPage(),
        _ => new DevicesPage(),
    };
}
