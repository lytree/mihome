using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views.Controls;

/// <summary>互联页左侧的设备面板（设备名 / 类型 / 示意图 + 常用/响铃/能力入口）。</summary>
public sealed partial class DevicePanelControl : UserControl
{
    public DevicePanelControl() => InitializeComponent();

    /// <summary>跳转到设备互联设置页（局域网优先 / 节能 / 应用接续 / 低电量通知）。</summary>
    private void OnConnectSettingsClick(object sender, RoutedEventArgs e)
        => App.Current.SelectNav("connect");

    private void OnOpenDesktopClick(object sender, RoutedEventArgs e)
        => App.Current.SelectNav("screen");

    private void OnSendFilesClick(object sender, RoutedEventArgs e)
        => App.Current.SelectNav("transfers");

    private void OnMirrorClick(object sender, RoutedEventArgs e)
        => App.Current.SelectNav("mirror");

    private void OnExtensionClick(object sender, RoutedEventArgs e)
        => App.Current.SelectNav("extension");

    private void OnKeyboardClick(object sender, RoutedEventArgs e)
        => App.Current.SelectNav("keyboard");
}
