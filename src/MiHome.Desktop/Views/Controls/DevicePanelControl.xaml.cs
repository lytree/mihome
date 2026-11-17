using MiHome.Interconnect.Client;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace MiHome.Desktop.Views.Controls;

/// <summary>
/// 互联页左侧的设备面板：设备列表（每台一张小卡，对齐电脑管家外壳的形态）+ 所选设备示意图 + 快捷能力。
/// </summary>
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

    /// <summary>按行「设为常用」= <c>switchDevice</c>（原页头那枚胶囊按钮，现在跟着设备行走）。</summary>
    private void OnPinDeviceClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: InterconnectDevice device })
        {
            _ = (DataContext as ViewModels.DevicesViewModel)?.PinDeviceAsync(device);
        }
    }

    private void OnDeviceRowPointerEntered(object sender, PointerRoutedEventArgs e)
        => SetRowPinVisible(sender, visible: true);

    private void OnDeviceRowPointerExited(object sender, PointerRoutedEventArgs e)
        => SetRowPinVisible(sender, visible: false);

    /// <summary>
    /// 行内「设为常用」位置常驻但平时透明，hover 进这一行才浮出来（外壳同样是 hover 才显示置顶操作）。
    /// 按钮在 DataTemplate 里取不到名字，用 <c>Tag="RowPin"</c> 认人；
    /// 已经是常用（设备 <c>Selected</c>）的那行没有这条操作，不浮出。
    /// </summary>
    private static void SetRowPinVisible(object sender, bool visible)
    {
        if (sender is not Panel row)
        {
            return;
        }

        var selectable = row.DataContext is not InterconnectDevice { Selected: true };
        foreach (var child in row.Children)
        {
            if (child is not Button { Tag: "RowPin" } pin)
            {
                continue;
            }

            var show = visible && selectable;
            pin.Opacity = show ? 1 : 0;
            pin.IsHitTestVisible = show;
        }
    }
}
