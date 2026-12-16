using System.Windows;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>导航 Tag → 页面实例（每次进入都新建，与原来的 Frame 行为一致）。</summary>
/// <remarks>
/// 互联四个能力页与设备详情都是独立导航页（页面自持 VM 与生命周期）；
/// 详情页带控制中心点中的设备（<see cref="InterconnectHost.PendingDetailDevice"/>），
/// 页内「互传」等入口直接切主窗口导航（不走宿主栈）。
/// </remarks>
public static class Router
{
    /// <summary>按导航 Tag 创建页面。</summary>
    public static FrameworkElement Create(string tag) => tag switch
    {
        "environment" => new InterconnectEnvironmentPage(),
        "notifications" => new NotificationsPage(),
        "logs" => new LogsPage(),
        "settings" => new SettingsPage(),
        "transfers" => new TransfersView(),
        "screen" => new ScreenView(),
        "devices" => new DeviceCenterView(),
        "clipboard" => new ClipboardView(),
        "detail" => new DeviceDetailView(
            new DevicesViewModel(),
            InterconnectHost.PendingDetailDevice,
            navigate: App.NavigateMain),
        _ => new InterconnectOverviewPage(),
    };
}
