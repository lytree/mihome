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

    /// <summary>直接打开妙享桌面（不再跳妙享桌面页，画面出在独立窗口「跨屏协作」）。</summary>
    private void OnOpenDesktopClick(object sender, RoutedEventArgs e)
        => (DataContext as ViewModels.DevicesViewModel)?.Screen.OpenCommand.Execute(null);

    /// <summary>选择文件并发送到当前设备（原「文件互传」页入口，收进概览）。</summary>
    private void OnSendFilesClick(object sender, RoutedEventArgs e)
        => _ = FileSendPicker.PickAndSendAsync(DataContext as ViewModels.DevicesViewModel);

    /// <summary>响铃查找 / 停止响铃。</summary>
    private void OnRingClick(object sender, RoutedEventArgs e)
        => (DataContext as ViewModels.DevicesViewModel)?.RingCommand.Execute(null);
}
