using MiHome.Cloud.Models;
using MiHome.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views;

/// <summary>主壳：左侧导航 + 内容 Frame。</summary>
public sealed partial class ShellPage : Page
{
    /// <summary>创建主壳。</summary>
    public ShellPage()
    {
        InitializeComponent();
        // 页面构造抛异常时 Frame 只会静默停下（点导航项像"没反应"），这里落一条日志
        ContentFrame.NavigationFailed += OnNavigationFailed;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private static void OnNavigationFailed(object sender, Microsoft.UI.Xaml.Navigation.NavigationFailedEventArgs e)
        => AppLog.Write(
            $"导航失败：{e.SourcePageType?.Name} — {e.Exception.GetType().Name}: {e.Exception.Message}");

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 详情页要用它跳转，放进 App 让页面之间不必互相持有引用
        App.Current.ShellFrame = ContentFrame;
        App.Current.SettingsApplied += OnSettingsApplied;
        ApplyNavigationSettings();

        var center = App.Current.NotificationCenter;
        center.Changed += OnNotificationsChanged;
        RefreshNotificationsBadge();

        // 启动默认进入「概览」（导航顶部第一项），选中项与页面内容一起由这一处决定
        Nav.SelectedItem = OverviewNavItem;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.Current.SettingsApplied -= OnSettingsApplied;
        App.Current.NotificationCenter.Changed -= OnNotificationsChanged;
    }

    private void OnNotificationsChanged() => RefreshNotificationsBadge();

    /// <summary>导航项上的未读角标：0 条时隐藏。</summary>
    private void RefreshNotificationsBadge()
    {
        var unread = App.Current.NotificationCenter.UnreadCount;
        NotificationsBadge.Value = unread;
        NotificationsBadge.Visibility = unread > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSettingsApplied(object? sender, EventArgs e) => ApplyNavigationSettings();

    /// <summary>按 Tag 切换到某个导航页（页内快捷入口与托盘菜单共用）。</summary>
    public void SelectPage(string tag)
    {
        // 页内快捷入口沿用合并前的语义化 Tag（transfers / connect / keyboard / clipboard），
        // 导航项统一带 i 前缀；这里归一化一次，避免入口点了没反应。
        var normalized = tag switch
        {
            // 「妙享桌面」页已合并进概览：旧的 screen / iscreen 一律落到概览
            "screen" or "iscreen" => "ihome",
            // 文件互传页已并入概览卡片；设备互联设置 / 跨设备剪贴板设置已并入设置页
            "transfers" or "itransfers" => "ihome",
            "connect" or "iconnect" or "keyboard" or "clipboard" or "ikeyboard" => "settings",
            _ => tag,
        };

        var item = Nav.MenuItems.Concat(Nav.FooterMenuItems)
            .OfType<NavigationViewItem>()
            .FirstOrDefault(entry => entry.Tag is string value && value == normalized);

        if (item is null)
        {
            return;
        }

        Nav.SelectedItem = item;
    }

    /// <summary>登录态变化后重读设备目录：停在设备页就原地刷新，否则切回设备页。</summary>
    public void RefreshAfterAuthChanged()
    {
        if (ContentFrame.Content is DevicesPage page)
        {
            _ = page.ViewModel.LoadAsync(force: true);
            return;
        }

        Nav.SelectedItem = DevicesNavItem;
    }

    private void ApplyNavigationSettings()
    {
        var showScenes = App.Current.Settings.ShowScenesEntry;
        ScenesNavItem.Visibility = showScenes ? Visibility.Visible : Visibility.Collapsed;

        // 当前正停在场景页而被隐藏时，退回设备页，避免留在没有入口的页面
        if (!showScenes && ContentFrame.CurrentSourcePageType == typeof(ScenesPage))
        {
            Nav.SelectedItem = DevicesNavItem;
        }
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem item || item.Tag is not string tag)
        {
            return;
        }

        // 小爱语音是动作不是页面：弹指令对话框，选中态还给当前页，导航高亮不落在它身上
        if (tag == "voice")
        {
            RestoreNavSelection();
            _ = ShowVoiceDialogAsync();
            return;
        }

        // 跨设备剪贴板已并入设置页，交由常规路由处理

        var pageType = tag switch
        {
            "scenes" => typeof(ScenesPage),
            "automation" => typeof(AutomationPage),
            "notifications" => typeof(NotificationsPage),
            "logs" => typeof(LogsPage),
            "settings" => typeof(SettingsPage),
            // 概览就是「互联设备」页：设备面板 + 能力卡片（2026-11-04 合并，导航里不再单列）
            "ihome" => typeof(InterconnectDevicesPage),
            // 运行环境检测从设置页独立成页（只读检测 + 管家更新 + 官方卸载入口）
            "environment" => typeof(InterconnectEnvironmentPage),
            // 设备互联设置页已并入设置页
            "iconnect" => typeof(SettingsPage),
            // 旧标签保留映射，避免老配置或残留调用落到 MiHome 设备页
            "idevices" => typeof(InterconnectDevicesPage),
            // 文件互传页已并入概览，旧标签回落到概览页
            "itransfers" => typeof(InterconnectDevicesPage),
            // 妙享桌面页已并入概览，旧标签回落到概览页
            "iscreen" => typeof(InterconnectDevicesPage),
            _ => typeof(DevicesPage),
        };

        if (ContentFrame.CurrentSourcePageType == pageType)
        {
            return;
        }

        ContentFrame.Navigate(pageType);
    }

    /// <summary>把导航选中态还给内容区当前页（用于动作型页脚项点完之后的回位）。</summary>
    private void RestoreNavSelection()
    {
        var tag = ContentFrame.CurrentSourcePageType?.Name switch
        {
            nameof(ScenesPage) => "scenes",
            nameof(AutomationPage) => "automation",
            nameof(NotificationsPage) => "notifications",
            nameof(LogsPage) => "logs",
            nameof(SettingsPage) => "settings",
            nameof(InterconnectDevicesPage) => "ihome",
            nameof(InterconnectEnvironmentPage) => "environment",
            _ => "devices",
        };

        SelectPage(tag);
    }

    private async Task ShowVoiceDialogAsync()
    {
        var hub = App.Current.Hub;

        try
        {
            await hub.EnsureLoadedAsync();
        }
        catch (Exception ex)
        {
            App.Current.Notify($"读取设备失败：{ex.Message}", error: true);
            return;
        }

        var speakers = hub.Speakers.ToList();
        if (speakers.Count == 0)
        {
            App.Current.Notify("没有找到小爱音箱：需要账号里有一台音箱设备", error: true);
            return;
        }

        // 音箱离线时指令发不出去，只列在线的；全离线就直说，别让人发完没反应
        var online = speakers.Where(s => s.IsOnline != false).ToList();
        if (online.Count == 0)
        {
            var names = string.Join("、", speakers.Select(s => s.Name));
            App.Current.Notify($"小爱音箱都不在线（{names}），请先通电并联网后再试", error: true);
            return;
        }

        speakers = online;

        var speakerBox = new ComboBox
        {
            ItemsSource = speakers,
            DisplayMemberPath = "Name",
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var input = new TextBox
        {
            PlaceholderText = "例如：打开卧室台灯",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 76,
        };

        var mode = new RadioButtons
        {
            MaxColumns = 2,
            SelectedIndex = 0,
        };
        mode.Items.Add("执行指令");
        mode.Items.Add("朗读文本");

        var quiet = new ToggleSwitch
        {
            Header = "静默执行（不语音播报）",
            IsOn = true,
        };

        // 朗读文本没有「静默」这个选项，只在执行指令时显示
        mode.SelectionChanged += (_, _) =>
            quiet.Visibility = mode.SelectedIndex == 1 ? Visibility.Collapsed : Visibility.Visible;

        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(new TextBlock { Text = "小爱音箱" });
        content.Children.Add(speakerBox);
        content.Children.Add(new TextBlock { Text = "内容" });
        content.Children.Add(input);
        content.Children.Add(mode);
        content.Children.Add(quiet);

        var dialog = new ContentDialog
        {
            Title = "小爱语音",
            PrimaryButtonText = "发送",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
            Content = content,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var prompt = input.Text.Trim();
        if (prompt.Length == 0)
        {
            App.Current.Notify("内容不能为空", error: true);
            return;
        }

        if (speakerBox.SelectedItem is not DeviceInfo speaker || speaker.Did is null)
        {
            App.Current.Notify("请选择一台小爱音箱", error: true);
            return;
        }

        try
        {
            if (mode.SelectedIndex == 1)
            {
                await hub.SpeakerPlayAsync(speaker.Did, prompt);
                App.Current.Notify($"已让「{speaker.Name}」朗读：{prompt}");
            }
            else
            {
                await hub.RunSpeakerCommandAsync(speaker.Did, prompt, quiet.IsOn);
                App.Current.Notify($"已发送给「{speaker.Name}」：{prompt}");
            }
        }
        catch (Exception ex)
        {
            App.Current.Notify($"小爱音箱执行失败：{ex.Message}", error: true);
        }
    }
}
