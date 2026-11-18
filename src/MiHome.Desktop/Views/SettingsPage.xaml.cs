using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>「设置」页：账号、外观、通知、托盘与启动、设备与界面、跨设备剪贴板、关于。</summary>
/// <remarks>
/// 只绑定 <see cref="SettingsPageViewModel"/> 里真实存在的属性；互传两个通知开关与「默认提权」
/// 在 ViewModel 里没有对应属性，页面直接读写 AppSettings / SettingsService，避免为了三个开关改 ViewModel。
/// 强调色色块按 <see cref="AccentColorService.Presets"/> 在代码里生成，XAML 不写死颜色。
/// </remarks>
public sealed partial class SettingsPage : UserControl, IRefreshablePage
{
    /// <summary>色块外圈：按 hex 索引，切换强调色时只改描边，不重建控件。</summary>
    private readonly Dictionary<string, Border> _accentRings = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>创建设置页。</summary>
    public SettingsPage()
    {
        ViewModel = new SettingsPageViewModel(App.Current.Hub, App.Current.Settings);

        InitializeComponent();
        DataContext = ViewModel;

        BuildAccentSwatches();
        RefreshAccount();
        RefreshAccentSelection();
        RefreshNotificationStatus();

        App.Current.AuthChanged += OnAuthChanged;
        App.Current.Hub.ProfileChanged += OnProfileChanged;

        // 主壳切页时只替换 ContentHost.Content，不会主动调 Detach：页面自己按 Unloaded 退订，
        // 否则每次进设置页都会多挂一份处理器（事件源是常驻的 App / Hub）。
        Unloaded += (_, _) => Detach();
    }

    /// <summary>页面 ViewModel。</summary>
    public SettingsPageViewModel ViewModel { get; }

    /// <inheritdoc />
    public string PageTag => "settings";

    /// <summary>默认以管理员权限运行：只影响下次启动（本次启动路径见 App.OnStartup）。</summary>
    public bool RunElevated
    {
        get => App.Current.Settings.RunElevated;
        set
        {
            if (App.Current.Settings.RunElevated == value)
            {
                return;
            }

            App.Current.Settings.RunElevated = value;
            App.Current.ApplySettings();
            App.Current.Notify(value
                ? "已开启：下次启动会重启为管理员（拖拽发送将不可用）"
                : "已关闭：下次启动按普通权限运行");
        }
    }

    /// <summary>小米互传到达 / 完成通知（存在 InterconnectSettings 节）。</summary>
    public bool NotifyOnTransfer
    {
        get => AppServices.Settings.NotifyOnTransfer;
        set
        {
            if (AppServices.Settings.NotifyOnTransfer == value)
            {
                return;
            }

            AppServices.Settings.NotifyOnTransfer = value;
            App.Current.Notify(value ? "已开启互传通知" : "已关闭互传通知");
        }
    }

    /// <summary>互联设备上线 / 下线通知。</summary>
    public bool NotifyOnDeviceChange
    {
        get => AppServices.Settings.NotifyOnDeviceChange;
        set
        {
            if (AppServices.Settings.NotifyOnDeviceChange == value)
            {
                return;
            }

            AppServices.Settings.NotifyOnDeviceChange = value;
            App.Current.Notify(value ? "已开启设备上下线通知" : "已关闭设备上下线通知");
        }
    }

    /// <summary>日志目录（关于卡片里展示，按钮用资源管理器打开）。</summary>
    public string LogDirectory => AppLog.LogDirectory;

    /// <inheritdoc />
    public void Refresh()
    {
        RefreshAccount();
        RefreshAccentSelection();
        RefreshNotificationStatus();
        _ = ViewModel.Clipboard.RefreshAsync();
    }

    /// <inheritdoc />
    public void Detach()
    {
        App.Current.AuthChanged -= OnAuthChanged;
        App.Current.Hub.ProfileChanged -= OnProfileChanged;
        ViewModel.Clipboard.Detach();
    }

    // ---------------------------------------------------------------- 账号

    private void RefreshAccount()
    {
        var hub = App.Current.Hub;
        if (!hub.HasCredentials)
        {
            SignedInPanel.Visibility = Visibility.Collapsed;
            SignedOutPanel.Visibility = Visibility.Visible;
            AvatarBrush.ImageSource = null;
            return;
        }

        SignedInPanel.Visibility = Visibility.Visible;
        SignedOutPanel.Visibility = Visibility.Collapsed;

        var nickName = hub.NickName;
        AccountNameText.Text = string.IsNullOrWhiteSpace(nickName) ? "已登录" : nickName;
        AvatarInitial.Text = string.IsNullOrWhiteSpace(nickName) ? "米" : nickName[..1];

        var userId = hub.Api.AuthData.UserId;
        AccountIdText.Text = string.IsNullOrWhiteSpace(userId) ? "米家账号" : $"米家账号 ID {userId}";

        LoadAvatar(hub.AvatarPath);
    }

    /// <summary>头像文件由账号服务落盘后才可读；读失败只退回首字，不打扰用户。</summary>
    private void LoadAvatar(string? path)
    {
        AvatarInitial.Visibility = Visibility.Visible;
        AvatarBrush.ImageSource = null;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();

            AvatarBrush.ImageSource = image;
            AvatarInitial.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException)
        {
            AppLog.Warn($"设置页头像加载失败：{ex.Message}");
        }
    }

    private void OnAuthChanged(object? sender, EventArgs e) => RefreshAccount();

    /// <summary>头像下载是登录后的异步动作，晚一拍再读，避免读到还没落盘的文件。</summary>
    private void OnProfileChanged(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(RefreshAccount));

    private void OnSignInClick(object sender, RoutedEventArgs e) => App.Current.ShowLogin();

    private void OnSignOutClick(object sender, RoutedEventArgs e) => App.Current.SignOut();

    // ---------------------------------------------------------------- 强调色

    private void BuildAccentSwatches()
    {
        AccentSwatchPanel.Children.Clear();
        _accentRings.Clear();

        foreach (var (name, hex) in AccentColorService.Presets)
        {
            if (!AccentColorService.TryParse(hex, out var color))
            {
                continue;
            }

            var fill = new SolidColorBrush(color);
            fill.Freeze();

            var ring = new Border
            {
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(18),
                BorderThickness = new Thickness(2),
                Child = new Border
                {
                    Width = 26,
                    Height = 26,
                    CornerRadius = new CornerRadius(13),
                    Background = fill,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };

            var button = new Button
            {
                Style = (Style)FindResource("GhostButtonStyle"),
                Content = ring,
                Width = 40,
                Height = 40,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 4, 0),
                Tag = hex,
                ToolTip = name,
            };
            button.Click += OnAccentPresetClick;

            _accentRings[hex] = ring;
            AccentSwatchPanel.Children.Add(button);
        }
    }

    private void RefreshAccentSelection()
    {
        var current = App.Current.Settings.AccentColor;
        var following = string.IsNullOrWhiteSpace(current);

        foreach (var (hex, ring) in _accentRings)
        {
            var selected = !following && string.Equals(hex, current, StringComparison.OrdinalIgnoreCase);
            ring.SetResourceReference(Border.BorderBrushProperty, selected ? "TextPrimaryBrush" : "CardBorderBrush");
        }

        AccentFollowButton.SetResourceReference(Control.BackgroundProperty,
            following ? "AccentSoftBrush" : "ButtonNormalBrush");
        AccentStatusText.Text = $"当前：{DescribeAccent(current)}";
    }

    private void OnAccentPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string hex } && AccentColorService.TryParse(hex, out var color))
        {
            ViewModel.SetAccentFromColor(color);
            RefreshAccentSelection();
        }
    }

    private void OnAccentFollowSystemClick(object sender, RoutedEventArgs e)
    {
        ViewModel.AccentPresetIndex = 0;
        RefreshAccentSelection();
    }

    private static string DescribeAccent(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return "跟随系统";
        }

        foreach (var (name, preset) in AccentColorService.Presets)
        {
            if (string.Equals(preset, hex, StringComparison.OrdinalIgnoreCase))
            {
                return name;
            }
        }

        return hex;
    }

    // ---------------------------------------------------------------- 通知

    private void RefreshNotificationStatus()
    {
        var notifications = AppServices.Notifications;
        if (notifications.IsAvailable)
        {
            NotificationStateText.Text = "系统通知可用：定时、自动化与设备告警都会弹桌面通知。";
            NotificationStateText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
            return;
        }

        NotificationStateText.Text =
            $"系统通知不可用：{notifications.LastError ?? "通知通道尚未注册"}；提醒会改用托盘气泡。";
        NotificationStateText.SetResourceReference(TextBlock.ForegroundProperty, "ErrorBrush");
    }

    private void OnSendTestNotificationClick(object sender, RoutedEventArgs e)
    {
        var notifications = AppServices.Notifications;

        // 绕开各项开关：用户可能刚在系统设置里改过通知开关，这里重新读真实状态
        notifications.ShowTest();
        RefreshNotificationStatus();

        App.Current.Notify(
            notifications.IsAvailable
                ? "已发送测试通知"
                : $"系统通知不可用：{notifications.LastError ?? "未注册"}；已改用托盘气泡提示",
            error: !notifications.IsAvailable);
    }

    // ---------------------------------------------------------------- 关于

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
        => await ViewModel.CheckForUpdatesAsync();

    private void OnOpenLogDirectoryClick(object sender, RoutedEventArgs e)
    {
        try
        {
            // 目录要等第一条日志才创建，这里先补一次，免得资源管理器报「找不到路径」
            Directory.CreateDirectory(AppLog.LogDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppLog.LogDirectory}\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            App.Current.Notify($"打开日志目录失败：{ex.Message}", error: true);
        }
    }
}
