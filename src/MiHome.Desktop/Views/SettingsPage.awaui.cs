using System.ComponentModel;
using System.Diagnostics;
using AwAUI.UI;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>「设置」页：软件设置（外观 / 通知 / 托盘与启动）+ 关于。</summary>
public partial class SettingsPage : AwAUI.UI.Component, IRefreshablePage
{
    private readonly State<int> _rev = new(0);
    private static readonly string[] ThemeOptions = ["跟随系统", "浅色", "深色"];

    /// <summary>页面 ViewModel。</summary>
    public SettingsPageViewModel ViewModel { get; } = new(App.Current.Settings);

    /// <inheritdoc />
    public string PageTag => "settings";

    protected override void OnMount()
    {
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        UiTheme.Changed += OnThemeChanged;
        App.Current.SettingsApplied += OnSettingsApplied;
        Refresh();
    }

    protected override void OnUnmount() => Detach();

    /// <inheritdoc />
    public void Refresh()
    {
        RefreshNotificationStatus();
        _rev.Value++;
    }

    /// <inheritdoc />
    public void Detach()
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        UiTheme.Changed -= OnThemeChanged;
        App.Current.SettingsApplied -= OnSettingsApplied;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        IconLoader.ClearCache();
        _rev.Value++;
    }

    private void OnSettingsApplied(object? sender, EventArgs e) => Refresh();

    private void OnThemeChanged(int index)
    {
        ViewModel.ThemeIndex = index;
        Refresh();
    }

    // ---------------------------------------------------------------- 强调色

    private bool IsAccentFollowing => string.IsNullOrWhiteSpace(App.Current.Settings.AccentColor);

    private bool IsAccentSelected(string hex)
        => !IsAccentFollowing && string.Equals(hex, App.Current.Settings.AccentColor, StringComparison.OrdinalIgnoreCase);

    private string AccentStatusText => $"当前：{DescribeAccent(App.Current.Settings.AccentColor)}";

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

    private void OnAccentPresetClick(string hex)
    {
        if (AccentColorService.TryParse(hex, out var color))
        {
            ViewModel.SetAccentFromColor(color);
            Refresh();
        }
    }

    private void OnAccentFollowSystemClick()
    {
        ViewModel.AccentPresetIndex = 0;
        Refresh();
    }

    // ---------------------------------------------------------------- 通知

    private bool NotificationsAvailable => AppServices.Notifications.IsAvailable;

    private string NotificationStateText
    {
        get
        {
            var notifications = AppServices.Notifications;
            return notifications.IsAvailable
                ? "系统通知可用：互传与设备上下线都会弹桌面通知。"
                : $"系统通知不可用：{notifications.LastError ?? "通知通道尚未注册"}；提醒会改用托盘气泡。";
        }
    }

    private void RefreshNotificationStatus() => _rev.Value++;

    private void OnSendTestNotificationClick()
    {
        var notifications = AppServices.Notifications;
        notifications.ShowTest();
        RefreshNotificationStatus();
        App.Current.Notify(
            notifications.IsAvailable
                ? "已发送测试通知"
                : $"系统通知不可用：{notifications.LastError ?? "未注册"}；已改用托盘气泡提示",
            error: !notifications.IsAvailable);
    }

    // ---------------------------------------------------------------- 托盘与启动

    /// <summary>默认以管理员权限运行：只影响下次启动。</summary>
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
            Refresh();
        }
    }

    private string LogDirectory => AppLog.LogDirectory;

    // ---------------------------------------------------------------- 关于

    private async Task OnCheckUpdatesClickAsync() => await ViewModel.CheckForUpdatesAsync().ConfigureAwait(true);

    private void OnOpenLogDirectoryClick()
    {
        try
        {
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
