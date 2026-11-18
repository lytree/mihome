using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>
/// 控制中心首页：账号头 + 设备面板 + 四项功能宫格（对齐电脑管家的 MainViewPage 形态）。
/// </summary>
/// <remarks>
/// 四项宫格的连线 / 开启状态全部取自 ViewModel 的真实字段（互传任务数、妙享桌面状态、设备台数）；
/// 剪贴板开关不在设备 VM 里，改为从互联设置服务回读，避免写死「已开启」。
/// </remarks>
public sealed partial class InterconnectHomeView : UserControl
{
    private readonly ClipboardSyncService _clipboard = AppServices.Clipboard;

    /// <summary>创建控制中心首页。</summary>
    public InterconnectHomeView()
    {
        InitializeComponent();
        ViewModel = new DevicesViewModel();
        DataContext = ViewModel;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;

        _ = ViewModel.RefreshAsync();
    }

    /// <summary>首页 ViewModel（设备面板与四项能力共用）。</summary>
    public DevicesViewModel ViewModel { get; }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.Current.AuthChanged += OnAuthChanged;
        App.Current.Hub.ProfileChanged += OnProfileChanged;
        _clipboard.StateChanged += OnClipboardStateChanged;
        AppServices.Interconnect.StateChanged += OnSessionStateChanged;

        SyncAccountHeader();
        SyncClipboardState();
        SyncConnectionTip();

        _ = ViewModel.RefreshAsync();
        _ = ViewModel.Screen.RefreshAsync();
        _ = ViewModel.Transfers.RefreshAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        // 控制中心每次切页都会重建视图，订阅必须按 Loaded / Unloaded 成对摘掉，
        // 否则旧的首页会把已关闭的浮层一直钉在内存里。
        App.Current.AuthChanged -= OnAuthChanged;
        App.Current.Hub.ProfileChanged -= OnProfileChanged;
        _clipboard.StateChanged -= OnClipboardStateChanged;
        AppServices.Interconnect.StateChanged -= OnSessionStateChanged;

        ViewModel.Detach();
        ViewModel.Screen.Detach();
        ViewModel.Transfers.Detach();
    }

    private void OnAuthChanged(object? sender, EventArgs e) => SyncAccountHeader();

    private void OnProfileChanged(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(SyncAccountHeader, DispatcherPriority.Background);

    private void OnClipboardStateChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(SyncClipboardState, DispatcherPriority.Background);
            return;
        }

        SyncClipboardState();
    }

    private void OnSessionStateChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(SyncConnectionTip, DispatcherPriority.Background);
            return;
        }

        SyncConnectionTip();
    }

    /// <summary>连接正常时收起提示条；未连接时露出，正文由 VM 的 StatusMessage 给出原因。</summary>
    private void SyncConnectionTip()
        => StatusTipBar.Visibility = AppServices.Interconnect.IsConnected
            ? Visibility.Collapsed
            : Visibility.Visible;

    /// <summary>账号头：头像 / 昵称 / 副标题三处一起刷新，登录态与资料变更都走这里。</summary>
    private void SyncAccountHeader()
    {
        var hub = App.Current.Hub;
        var loggedIn = hub.HasCredentials;

        NicknameText.Text = !loggedIn
            ? "未登录"
            : string.IsNullOrWhiteSpace(hub.NickName) ? "已登录" : hub.NickName;
        AccountSubtitle.Text = loggedIn ? "米家账号已登录" : "登录后可以控制米家设备";
        AvatarInitial.Text = !loggedIn || string.IsNullOrWhiteSpace(hub.NickName)
            ? "米"
            : hub.NickName[..1];
        AccountEditButton.ToolTip = loggedIn ? "打开设置" : "扫码登录米家账号";

        AvatarBrush.ImageSource = null;
        AvatarInitial.Visibility = Visibility.Visible;

        if (!loggedIn || string.IsNullOrWhiteSpace(hub.AvatarPath) || !File.Exists(hub.AvatarPath))
        {
            return;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(hub.AvatarPath, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            AvatarBrush.ImageSource = image;
            AvatarInitial.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException)
        {
            AppLog.Warn($"控制中心头像加载失败：{ex.Message}");
        }
    }

    /// <summary>剪贴板入口的状态：只有原生回读为开启且目标设备在线支持时才显示「已开启」。</summary>
    private void SyncClipboardState()
        => ClipboardStateText.Text = _clipboard.IsEnabled
            ? "已开启"
            : _clipboard.Confirmed.Enabled ? "未生效" : "已关闭";

    private void OnAccountEditClick(object sender, RoutedEventArgs e)
    {
        if (App.Current.Hub.HasCredentials)
        {
            App.Current.OpenSettings();
            return;
        }

        App.Current.ShowLogin();
    }

    private void OnFunctionClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag })
        {
            InterconnectHost.Open(tag);
        }
    }

    private void OnDeviceTileClick(object sender, RoutedEventArgs e) => InterconnectHost.Open("devices");

    private void OnMoreDevicesClick(object sender, RoutedEventArgs e) => InterconnectHost.Open("devices");

    private void OnEnvironmentClick(object sender, RoutedEventArgs e)
        => InterconnectHost.Open("environment");
}

/// <summary>
/// 互联设备类型（<c>phone</c> / <c>pad</c> / <c>tv</c> …）→ <c>Assets/icons</c> 下的设备图标。
/// </summary>
/// <remarks>
/// 电脑管家用产品图区分设备，本项目只有类型字段，按类型取同一套图标；
/// 首页图标行与概览页设备列表共用这一份映射。
/// </remarks>
public sealed class DeviceTypeIconConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is string type
            ? type.ToLowerInvariant() switch
            {
                "pad" or "tablet" => "device/midropPad",
                "pc" or "computer" => "device/midropPc",
                "tv" => "btnicon/tv",
                "earphone" or "earbuds" => "btnicon/earphone",
                _ => "device/midropPhone",
            }
            : "device/midropPhone";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
