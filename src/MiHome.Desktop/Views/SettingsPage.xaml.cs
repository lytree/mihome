using System.Diagnostics;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MiHome.Desktop.Views;

/// <summary>设置页：主题、列表过滤、通道、定时开关、自定义名称与账号。</summary>
public sealed partial class SettingsPage : Page
{
    /// <summary>创建设置页。</summary>
    public SettingsPage()
    {
        // 先建 ViewModel：XAML 里的取色板等控件在加载时可能先触发事件
        ViewModel = new SettingsPageViewModel(App.Current.Hub, App.Current.Settings);
        InitializeComponent();

        VersionText.Text = $"MiHome.Desktop {UpdateService.CurrentVersion}";

        // 设置页每次导航都是新实例：卸载时摘掉剪贴板分组的全局事件订阅
        Unloaded += (_, _) => ViewModel.Clipboard.Detach();
    }

    /// <summary>视图模型。</summary>
    public SettingsPageViewModel ViewModel { get; }

    /// <inheritdoc />
    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        ThemeButtons.SelectedIndex = ViewModel.ThemeIndex;
        await ViewModel.LoadDevicesAsync();
        ViewModel.ReloadCustomNames();
        ViewModel.ReloadManualLanDevices();
    }

    private void OnAddLanDeviceClick(object sender, RoutedEventArgs e) => ViewModel.AddManualLanDevice();

    private void OnRemoveLanDeviceClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string did })
        {
            return;
        }

        var entry = ViewModel.ManualLanDevices.FirstOrDefault(item => item.Did == did);
        if (entry is not null)
        {
            ViewModel.RemoveManualLanDevice(entry);
        }
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeButtons.SelectedIndex < 0)
        {
            return;
        }

        ViewModel.ThemeIndex = ThemeButtons.SelectedIndex;
    }

    private void OnAccentPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AccentPresetBox.SelectedIndex >= 0 && AccentPresetBox.SelectedIndex != ViewModel.AccentPresetIndex)
        {
            ViewModel.AccentPresetIndex = AccentPresetBox.SelectedIndex;
        }
    }

    private void OnAccentColorChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        // 预设色生效时取色板也会跟着变，这里只在用户真的挑了新颜色时才写回
        if (args.NewColor != ViewModel.AccentColorValue)
        {
            ViewModel.SetAccentFromColor(args.NewColor);
        }
    }

    private void OnResetRoomOrderClick(object sender, RoutedEventArgs e) => ViewModel.ResetRoomOrder();

    private void OnTestNotificationClick(object sender, RoutedEventArgs e)
    {
        var notifications = AppServices.Notifications;
        notifications.ShowTest();
        NotificationStatusText.Text = notifications.IsAvailable
            ? "已发送测试通知，请检查系统通知中心。"
            : $"系统通知不可用：{notifications.LastError ?? "未注册"}；已改用托盘气泡提示。";
    }

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.CheckForUpdatesAsync();
    }

    private void OnAddScheduleClick(object sender, RoutedEventArgs e)
    {
        if (ScheduleDeviceBox.SelectedItem is not DeviceOption device)
        {
            ViewModel.Status = "先选择一台设备";
            return;
        }

        var time = ScheduleTimePicker.SelectedTime ?? TimeSpan.FromHours(7);
        var turnOn = ScheduleActionBox.SelectedIndex != 1;
        ViewModel.AddSchedule(device, time, turnOn);

        ScheduleHintText.Text = ViewModel.ScheduleHint;
    }

    private async void OnRunScheduleClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ScheduleEntryViewModel entry })
        {
            await ViewModel.RunScheduleNowAsync(entry);
        }
    }

    private void OnDeleteScheduleClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ScheduleEntryViewModel entry })
        {
            ViewModel.RemoveSchedule(entry);
            ScheduleHintText.Text = ViewModel.ScheduleHint;
        }
    }

    private void OnResetNameClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CustomNameEntryViewModel entry })
        {
            ViewModel.RemoveCustomName(entry);
            CustomNameHintText.Text = ViewModel.CustomNameHint;
        }
    }

    private void OnOpenDataDirectoryClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.DataDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = SettingsStore.DataDirectory,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            ViewModel.Status = $"打不开目录：{ex.Message}";
        }
    }

    /// <summary>扫码登录：和启动时同一层对话框，不切页也不开新窗口。</summary>
    private void OnSignInClick(object sender, RoutedEventArgs e) => App.Current.ShowLogin();

    private async void OnSignOutClick(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "退出登录",
            Content = "会删除本机保存的米家凭据，下次需要重新扫码。本地设置与定时规则保留。",
            PrimaryButtonText = "退出",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            ViewModel.SignOut();
        }
    }
}
