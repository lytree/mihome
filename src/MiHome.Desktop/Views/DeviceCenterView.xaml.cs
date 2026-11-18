using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using MiHome.Desktop.ViewModels;
using MiHome.Interconnect.Client;

namespace MiHome.Desktop.Views;

/// <summary>设备互联子页：设备列表、响铃查找、置顶与连接状态。</summary>
/// <remarks>
/// 行内动作全部落到 <see cref="DevicesViewModel"/> 已有的命令 / 方法：
/// 响铃 = 先选中该行再执行 <see cref="DevicesViewModel.RingCommand"/>（VM 的响铃只针对当前设备），
/// 置顶 = <see cref="DevicesViewModel.PinDeviceAsync"/>（电脑管家侧就是设备置顶）；
/// 连接 / 断开在该后端没有契约，按钮保持禁用并在提示里说明。
/// </remarks>
public sealed partial class DeviceCenterView : UserControl
{
    public DeviceCenterView()
    {
        InitializeComponent();
        ViewModel = new DevicesViewModel();
        DataContext = ViewModel;

        // 视图按导航重建，VM 在构造时订阅了常驻会话事件；离开时必须摘掉，否则旧视图不会释放
        Unloaded += (_, _) =>
        {
            ViewModel.Detach();
            ViewModel.Screen.Detach();
            ViewModel.Transfers.Detach();
        };

        _ = ViewModel.RefreshAsync();
    }

    /// <summary>设备互联 ViewModel。</summary>
    public DevicesViewModel ViewModel { get; }

    private void OnRingClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: InterconnectDevice device })
        {
            return;
        }

        ViewModel.SelectedDevice = device;
        if (!ViewModel.CanRing)
        {
            App.Current.Notify("当前设备不可响铃：需要在线、对方开放响铃且宿主的响铃方法可用");
            return;
        }

        ViewModel.RingCommand.Execute(null);
    }

    private async void OnPinClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: InterconnectDevice device })
        {
            await ViewModel.PinDeviceAsync(device);
        }
    }
}

/// <summary>互联设备类型（<c>phone</c> / <c>pad</c> / <c>tv</c> …）→ <c>Assets/icons</c> 下的设备图标。</summary>
public sealed class DeviceCenterIconConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is string type
            ? type.ToLowerInvariant() switch
            {
                "pad" or "tablet" => "btnicon/pad",
                "tv" => "btnicon/tv",
                "earphone" or "earbuds" => "btnicon/earphone",
                _ => "btnicon/phone",
            }
            : "btnicon/phone";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
