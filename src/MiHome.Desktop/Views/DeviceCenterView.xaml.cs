using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using MiHome.Desktop.ViewModels;
using MiHome.Interconnect.Client;

namespace MiHome.Desktop.Views;

/// <summary>设备互联子页：设备卡片列表、置顶与连接状态。</summary>
/// <remarks>
/// 形态照小米电脑管家的 <c>DeviceCenterListItemControl</c>：67 高的圆角卡片行、
/// 36 圆形设备图标、右侧悬停才浮出的「置顶」（主窗口较宽时卡片放宽到 420）。响铃查找在设备详情页（与官方一致），
/// 列表行只负责选中设备；连接 / 断开在该后端没有契约，不提供按钮。
/// 既是控制中心的子页，也是主窗口的独立导航页（<see cref="IRefreshablePage"/>）。
/// </remarks>
public sealed partial class DeviceCenterView : UserControl, IRefreshablePage
{
    public DeviceCenterView()
    {
        InitializeComponent();
        ViewModel = new DevicesViewModel();
        DataContext = ViewModel;

        // 分组视图（常用设备 / 我的设备）在资源里建，Source 在这里挂到 VM 的集合上
        if (Resources["GroupedDevices"] is CollectionViewSource grouped)
        {
            grouped.Source = ViewModel.Devices;
        }

        // 视图按导航重建，VM 在构造时订阅了常驻会话事件；离开时必须摘掉，否则旧视图不会释放
        Unloaded += (_, _) => Detach();

        _ = ViewModel.RefreshAsync();
    }

    /// <summary>设备互联 ViewModel。</summary>
    public DevicesViewModel ViewModel { get; }

    /// <inheritdoc />
    public string PageTag => "devices";

    /// <inheritdoc />
    public void Refresh() => _ = ViewModel.RefreshAsync();

    /// <inheritdoc />
    public void Detach()
    {
        ViewModel.Detach();
        ViewModel.Screen.Detach();
        ViewModel.Transfers.Detach();
    }

    /// <summary>点整行选中该设备；主窗口里接着进设备详情页，控制中心浮层里保持就地选中。</summary>
    private void OnDeviceRowClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: InterconnectDevice device })
        {
            ViewModel.SelectedDevice = device;
            if (Window.GetWindow(this) is not ControlCenterWindow)
            {
                InterconnectHost.PendingDetailDevice = device;
                App.NavigateMain("detail");
            }
        }
    }

    private async void OnPinClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: InterconnectDevice device })
        {
            await ViewModel.PinDeviceAsync(device);
        }
    }
}

/// <summary>把「是否常用（置顶）」映射成官方分组标题：常用设备 / 我的设备。</summary>
public sealed class DeviceGroupNameConverter : IValueConverter
{
    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? "常用设备" : "我的设备";

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
