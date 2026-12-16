using AwAUI.UI;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>导航 Tag → 页面实例（每次进入都新建，与旧 Frame / 导航行为一致）。</summary>
/// <remarks>
/// 互联四个能力页与设备详情都是独立导航页（页面自持 VM 与生命周期）；
/// 详情页带控制中心点中的设备（<see cref="InterconnectHost.PendingDetailDevice"/>）。
/// </remarks>
public static class Router
{
    /// <summary>按导航 Tag 创建页面组件。</summary>
    public static Component Create(string tag) => tag switch
    {
        "environment" => new EnvironmentPage(),
        "notifications" => new NotificationsPage(),
        "logs" => new LogsPage(),
        "settings" => new SettingsPage(),
        "transfers" => new TransfersPage(),
        "screen" => new ScreenPage(),
        "devices" => new DeviceCenterPage(),
        "clipboard" => new ClipboardPage(),
        "detail" => new DeviceDetailPage(),
        _ => new OverviewPage(),
    };
}

/// <summary>可刷新的导航页：同一 Tag 再次进入时不重建页面，只刷新数据。</summary>
public interface IRefreshablePage
{
    /// <summary>该页对应的导航 Tag。</summary>
    string PageTag { get; }

    /// <summary>重新读一次数据。</summary>
    void Refresh();

    /// <summary>页面离开 / 窗口退出时摘掉事件订阅与定时器。</summary>
    void Detach();
}
