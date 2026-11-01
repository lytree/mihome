using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.HyperConnect.Views.Controls;

/// <summary>互联页左侧的设备面板（设备名 + 手机示意图 + 常用/响铃动作）。</summary>
public sealed partial class DevicePanelControl : UserControl
{
    public DevicePanelControl() => InitializeComponent();

    /// <summary>跳转到设备互联设置页（局域网优先 / 节能 / 应用接续 / 低电量通知）。</summary>
    private void OnConnectSettingsClick(object sender, RoutedEventArgs e)
        => App.MainWindow?.SelectNav("connect");
}
