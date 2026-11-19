using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>「设置」页：软件设置（外观 / 通知 / 托盘与启动）+ 互联功能（小米互传 / 妙享桌面 / 跨设备剪贴板）。</summary>
/// <remarks>
/// 只绑定 <see cref="SettingsPageViewModel"/> 里真实存在的属性；互传两个通知开关与「默认提权」
/// 在 ViewModel 里没有对应属性，页面直接读写 AppSettings / SettingsService，避免为了三个开关改 ViewModel。
/// 互联三项的设置只在本页维护：能力页（互传 / 妙享桌面 / 剪贴板）不再各放一份。
/// 强调色色块按 <see cref="AccentColorService.Presets"/> 在代码里生成，XAML 不写死颜色。
/// </remarks>
public sealed partial class SettingsPage : UserControl, IRefreshablePage
{
    /// <summary>色块外圈：按 hex 索引，切换强调色时只改描边，不重建控件。</summary>
    private readonly Dictionary<string, Border> _accentRings = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>创建设置页。</summary>
    public SettingsPage()
    {
        ViewModel = new SettingsPageViewModel(App.Current.Settings);

        InitializeComponent();
        DataContext = ViewModel;

        BuildAccentSwatches();
        RefreshAccentSelection();
        RefreshNotificationStatus();

        // 主壳切页时只替换 ContentHost.Content，不会主动调 Detach：页面自己按 Unloaded 退订，
        // 否则每次进设置页都会多挂一份处理器。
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
        RefreshAccentSelection();
        RefreshNotificationStatus();
        _ = ViewModel.Clipboard.RefreshAsync();
    }

    /// <inheritdoc />
    public void Detach() => ViewModel.Clipboard.Detach();

    // ---------------------------------------------------------------- 小米互传

    /// <summary>接收目录：文件夹选择器 → 本地设置 + <c>setFeatureSetting</c>（未连接时只落本机）。</summary>
    private async void OnChooseSaveDirectoryClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择接收文件的保存目录",
            Multiselect = false,
        };

        var owner = Window.GetWindow(this);
        var accepted = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        if (accepted != true || string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            return;
        }

        try
        {
            await ViewModel.Transfers.SetSaveDirectoryAsync(dialog.FolderName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            App.Current.Notify($"保存接收目录失败：{ex.Message}", error: true);
        }
    }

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

            var fill = new System.Windows.Media.SolidColorBrush(color);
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
            NotificationStateText.Text = "系统通知可用：互传与设备上下线都会弹桌面通知。";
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
