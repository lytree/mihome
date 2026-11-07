using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views.Controls;

/// <summary>互联页左侧的设备面板（设备名 / 类型 / 示意图 + 常用 / 扫码添加入口）。</summary>
public sealed partial class DevicePanelControl : UserControl
{
    public DevicePanelControl() => InitializeComponent();

    /// <summary>跳转到设置页（互联设置已并入设置页的「设备互联」分组）。</summary>
    private void OnConnectSettingsClick(object sender, RoutedEventArgs e)
        => App.Current.SelectNav("settings");

    // HC 小米互传暂时禁用：OnSendFilesClick 与 XAML 里的「发送文件」按钮一起注释，
    // 只保留自行实现的 MiDrop 直连。

    /// <summary>直接打开妙享桌面（不再跳妙享桌面页，画面出在独立窗口「跨屏协作」）。</summary>
    private void OnOpenDesktopClick(object sender, RoutedEventArgs e)
        => (DataContext as ViewModels.DevicesViewModel)?.Screen.OpenCommand.Execute(null);
}
