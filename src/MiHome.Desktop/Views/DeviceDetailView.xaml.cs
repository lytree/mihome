using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using MiHome.Desktop.ViewModels;
using MiHome.Interconnect.Client;

namespace MiHome.Desktop.Views;

/// <summary>
/// 设备详情子页：复刻小米电脑管家的 PhoneDevicePage / PadDevicePage——
/// 132 图标 + 设备名 + 电量，下面是响铃查找与妙享桌面两条功能条。
/// </summary>
/// <remarks>
/// 与官方一致：点设备进的是这一页，而不是「设备互联」设备列表；
/// 顶部的 46×46 圆点是官方控制中心 DevicePanel 的形态，用来就地切换设备
/// （切换直接写回同一台 <see cref="DevicesViewModel"/>，概览右侧卡片会一起跟过去）。
/// </remarks>
public sealed partial class DeviceDetailView : UserControl
{
    private readonly Action<string>? _navigate;

    /// <summary>官方的 toast 停留 3 秒（DeviceDetailViewModelBase.HideDeviceToastAsync）。</summary>
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    /// <summary>用宿主的设备 VM 建详情页（概览页与控制中心共用同一套形态）。</summary>
    /// <param name="viewModel">设备 VM。</param>
    /// <param name="preferred">
    /// 控制中心每次都会重建首页 VM：把点中的那台先带上，页面加载后按 id 补一次刷新。
    /// 概览页传 <c>null</c>，直接沿用已有选中。
    /// </param>
    /// <param name="navigate">
    /// 打开其它互联子页的动作。概览页传自己的页内切换（控制中心浮层是隐藏不是关闭，
    /// 交给 <see cref="InterconnectHost"/> 转发会把子页开进看不见的窗口）；控制中心传 <c>null</c>，走全局宿主。
    /// </param>
    public DeviceDetailView(DevicesViewModel viewModel, InterconnectDevice? preferred = null,
        Action<string>? navigate = null)
    {
        InitializeComponent();
        ViewModel = viewModel;
        _navigate = navigate;
        DataContext = viewModel;

        // 响铃 / 妙享桌面失败走顶部浮层提示（与官方 SubViewPage 的 toast 同一位置）
        viewModel.ToastRequested += OnToastRequested;
        viewModel.Screen.ToastRequested += OnToastRequested;
        _toastTimer.Tick += OnToastTimerTick;
        Unloaded += OnUnloaded;

        if (preferred is not null)
        {
            viewModel.SelectedDevice = preferred;
            Loaded += OnLoadedRefresh;
        }
    }

    /// <summary>宿主页面的设备 VM。</summary>
    public DevicesViewModel ViewModel { get; }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.ToastRequested -= OnToastRequested;
        ViewModel.Screen.ToastRequested -= OnToastRequested;
        _toastTimer.Stop();
    }

    private void OnToastRequested(string text)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => ShowToast(text));
            return;
        }

        ShowToast(text);
    }

    private void ShowToast(string text)
    {
        ToastText.Text = text;
        ToastBar.Visibility = Visibility.Visible;

        // 连续失败时重新计时，而不是让上一条的计时把新提示提前收掉
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void OnToastTimerTick(object? sender, EventArgs e)
    {
        _toastTimer.Stop();
        ToastBar.Visibility = Visibility.Collapsed;
    }

    private void OnLoadedRefresh(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoadedRefresh;
        _ = ViewModel.RefreshAsync();
        _ = ViewModel.Screen.RefreshAsync();
    }

    private void OnSwitchDeviceClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: InterconnectDevice device })
        {
            ViewModel.SelectedDevice = device;
        }
    }

    private void OnTransfersClick(object sender, RoutedEventArgs e)
    {
        if (_navigate is not null)
        {
            _navigate("transfers");
            return;
        }

        InterconnectHost.Open("transfers");
    }

    private void OnRingClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.RingCommand.CanExecute(null))
        {
            ViewModel.RingCommand.Execute(null);
        }
    }

    private void OnDesktopClick(object sender, RoutedEventArgs e)
    {
        var screen = ViewModel.Screen;
        var command = screen.DesktopStatus == "open" ? screen.DisconnectCommand : screen.OpenCommand;
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }
    }
}

/// <summary>
/// 详情页 132 大图标：用彩色产品图（<c>device/my_*</c>），
/// 设备列表与切换圆点仍用灰色小图标，与官方「小图标灰、详情页彩色」的分工一致。
/// </summary>
public sealed class DeviceProductIconConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is string type
            ? type.ToLowerInvariant() switch
            {
                "pad" or "tablet" => "device/my_midroppad",
                "pc" or "computer" => "device/my_midroppc",
                _ => "device/my_midropphone",
            }
            : "device/my_midropphone";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>妙享桌面状态 → 功能条图标（共享中 / 连接中用已打开的那套图标）。</summary>
public sealed class DesktopStatusIconConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is string status && status is "open" or "opening"
            ? "btnicon/SmartShareDesktop_Opened"
            : "btnicon/SmartShareDesktop_Normal";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
