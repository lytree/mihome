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
        _clipboard.StateChanged += OnClipboardStateChanged;
        AppServices.Interconnect.StateChanged += OnSessionStateChanged;

        _ = SyncAccountHeaderAsync();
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
        _clipboard.StateChanged -= OnClipboardStateChanged;
        AppServices.Interconnect.StateChanged -= OnSessionStateChanged;

        ViewModel.Detach();
        ViewModel.Screen.Detach();
        ViewModel.Transfers.Detach();
    }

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
            Dispatcher.BeginInvoke(() =>
            {
                SyncConnectionTip();
                _ = SyncAccountHeaderAsync();
            }, DispatcherPriority.Background);
            return;
        }

        SyncConnectionTip();
        _ = SyncAccountHeaderAsync();
    }

    /// <summary>连接正常时收起提示条；未连接时露出，正文由 VM 的 StatusMessage 给出原因。</summary>
    private void SyncConnectionTip()
        => StatusTipBar.Visibility = AppServices.Interconnect.IsConnected
            ? Visibility.Collapsed
            : Visibility.Visible;

    /// <summary>
    /// 账号头：取小米电脑管家账号（<c>get_login_info</c>），宿主未运行时显示未登录。
    /// 桌面端不再有米家扫码登录，账号身份统一到电脑管家的那个小米账号。
    /// </summary>
    private async Task SyncAccountHeaderAsync()
    {
        var account = await AppServices.Interconnect.GetPcAccountAsync();
        var loggedIn = account?.IsLoggedIn == true;
        var nickName = loggedIn ? account!.NickName : null;

        NicknameText.Text = !loggedIn
            ? "未登录"
            : string.IsNullOrWhiteSpace(nickName) ? "已登录" : nickName!;
        AccountSubtitle.Text = loggedIn ? "小米电脑管家账号已登录" : "登录后可以连接手机 / 平板";
        AvatarInitial.Text = !loggedIn || string.IsNullOrWhiteSpace(nickName) ? "米" : nickName![..1];
        AccountEditButton.ToolTip = loggedIn ? "打开运行环境" : "登录小米账号";

        AvatarBrush.ImageSource = null;
        AvatarInitial.Visibility = Visibility.Visible;

        if (!loggedIn || string.IsNullOrWhiteSpace(account!.AvatarUrl))
        {
            return;
        }

        try
        {
            // 头像是远端地址：交给 WPF 异步解码，失败就保留首字
            var image = new BitmapImage();
            image.BeginInit();
            image.DecodePixelWidth = 96;
            image.UriSource = new Uri(account.AvatarUrl!, UriKind.Absolute);
            image.EndInit();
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

    private async void OnAccountEditClick(object sender, RoutedEventArgs e)
    {
        if (await AppServices.Interconnect.GetPcAccountAsync() is { IsLoggedIn: true })
        {
            InterconnectHost.Open("environment");
            return;
        }

        AccountSubtitle.Text = "请在官方登录窗里完成登录…";
        if (await AppServices.Interconnect.RequestPcLoginAsync() is not { IsLoggedIn: true })
        {
            AccountSubtitle.Text = "登录未完成，可以稍后再试";
            return;
        }

        await SyncAccountHeaderAsync();
        _ = ViewModel.RefreshAsync();
    }

    private void OnFunctionClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag })
        {
            InterconnectHost.Open(tag);
        }
    }

    private void OnDeviceTileClick(object sender, RoutedEventArgs e)
    {
        // 与电脑管家一致：点设备进设备详情，设备列表走「更多」。
        if (sender is FrameworkElement { DataContext: MiHome.Interconnect.Client.InterconnectDevice device })
        {
            ViewModel.SelectedDevice = device;
        }

        InterconnectHost.Open("detail");
    }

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
