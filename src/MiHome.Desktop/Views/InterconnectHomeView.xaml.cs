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
        IsVisibleChanged += (_, _) =>
        {
            if (IsLoaded && IsVisible) _ = SyncAccountHeaderAsync();
        };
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

    private int _accountVersion;
    private bool _canLogin;

    private async Task SyncAccountHeaderAsync()
    {
        if (!IsVisible) return;
        var version = ++_accountVersion;
        var (account, available) = await AppServices.Interconnect.ReadAccountAsync();
        if (version != _accountVersion || !IsVisible) return;

        var loggedIn = account?.IsLoggedIn == true;
        _canLogin = available && !loggedIn;
        var nickName = loggedIn ? account!.NickName : null;
        NicknameText.Text = account is null ? "账号状态未知" : !loggedIn ? "未登录"
            : string.IsNullOrWhiteSpace(nickName) ? "小米账号" : nickName;
        AccountSubtitle.Text = account is null ? "打开运行环境检查连接"
            : loggedIn ? $"已登录 · {AppServices.Interconnect.BackendDisplayName}"
            : _canLogin ? "登录后连接手机或平板" : "请在官方客户端登录";
        AvatarInitial.Text = string.IsNullOrWhiteSpace(nickName) ? "米"
            : System.Globalization.StringInfo.GetNextTextElement(nickName);
        AccountEditButton.ToolTip = _canLogin ? "登录小米账号" : "打开运行环境";
        AccountEditButton.Content = _canLogin ? "登录" : "查看";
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
            // 头像覆盖首字，下载失败时仍保留底板。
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
        if (!_canLogin)
        {
            InterconnectHost.Open("environment");
            return;
        }

        AccountEditButton.IsEnabled = false;
        try
        {
            AccountSubtitle.Text = "请在官方窗口完成登录…";
            if (await AppServices.Interconnect.RequestPcLoginAsync() is not { IsLoggedIn: true })
            {
                AccountSubtitle.Text = "登录未完成，请重试";
                return;
            }

            await SyncAccountHeaderAsync();
            await AppServices.Interconnect.RefreshDevicesAsync();
        }
        catch (Exception ex) when (ex is MiHome.Interconnect.InterconnectException or IOException
            or TimeoutException or OperationCanceledException or InvalidOperationException)
        {
            AccountSubtitle.Text = "刷新失败，请检查运行环境";
        }
        finally
        {
            AccountEditButton.IsEnabled = true;
        }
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
        // 点设备只就地选中，不再跳设备详情页。
        if (sender is FrameworkElement { DataContext: MiHome.Interconnect.Client.InterconnectDevice device })
        {
            ViewModel.SelectedDevice = device;
        }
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
