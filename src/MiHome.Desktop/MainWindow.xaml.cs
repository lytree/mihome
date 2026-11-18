using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using MiHome.Desktop.Services;
using MiHome.Desktop.Views;

namespace MiHome.Desktop;

/// <summary>
/// 主窗口：自绘标题栏 + 左侧导航 + 内容区 + 底部提示条。
/// </summary>
/// <remarks>
/// 布局照小米电脑管家的桌面壳做：1160×756、默认居中、左导航固定 216 宽、
/// 卡片圆角 16、强调色 #3482FF。窗口外框自绘（<see cref="WindowChrome"/> 只保留系统的拖动 /
/// 吸附 / 改大小），最大化时去掉圆角与描边贴合屏幕。
/// </remarks>
public sealed partial class MainWindow : Window
{
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly Dictionary<string, RadioButton> _navItems = [];
    private bool _allowClose;
    private bool _hidingToTray;
    private bool _maximized;
    private string _currentTag = "ihome";

    /// <summary>创建主窗口。</summary>
    public MainWindow()
    {
        InitializeComponent();

        var chrome = new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(6),
            CornerRadius = new CornerRadius(8),
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false,
        };
        WindowChrome.SetWindowChrome(this, chrome);

        var settings = App.Current.Settings;
        WindowPlacement.Center(
            this,
            Math.Clamp(settings.WindowWidth, 900, 3840),
            Math.Clamp(settings.WindowHeight, 620, 2160));

        BuildNavigation();
        SyncLoginStatus();

        App.Current.AuthChanged += OnAuthChanged;
        App.Current.Hub.ProfileChanged += OnProfileChanged;
        App.Current.SettingsApplied += OnSettingsApplied;
        App.Current.NotificationCenter.Changed += OnNotificationsChanged;

        StateChanged += OnStateChanged;
        SizeChanged += OnSizeChanged;
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;

        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBar.Visibility = Visibility.Collapsed;
        };
    }

    /// <summary>当前停在哪一页（用于登录态变化后决定要不要换页）。</summary>
    public string CurrentTag => _currentTag;

    /// <summary>窗口句柄（文件选择器 / WinRT 交互用）。</summary>
    public nint Handle => new System.Windows.Interop.WindowInteropHelper(this).Handle;

    /// <summary>窗口是否真的显示在屏幕上（收进托盘时为 false）。</summary>
    public bool IsVisibleToUser => IsVisible && WindowState != WindowState.Minimized;

    /// <summary>按导航 Tag 切换页面（托盘菜单、页内快捷入口共用）。</summary>
    public void Navigate(string tag)
    {
        if (_navItems.TryGetValue(tag, out var item))
        {
            item.IsChecked = true;
            return;
        }

        ShowPage(tag);
    }

    /// <summary>登录态变化后重读设备目录：停在设备页就原地刷新，否则切回设备页。</summary>
    public void RefreshAfterAuthChanged()
    {
        if (ContentHost.Content is DevicesPage page)
        {
            _ = page.ViewModel.LoadAsync(force: true);
            return;
        }

        Navigate("devices");
    }

    /// <summary>从设备列表进入详情页（左侧导航仍停在「设备」）。</summary>
    public void ShowDeviceDetail(string did, string? name)
    {
        (ContentHost.Content as IRefreshablePage)?.Detach();
        ContentHost.Content = new DeviceDetailPage(did, name);
    }

    /// <summary>详情页返回设备列表。</summary>
    public void BackToDevices() => Navigate("devices");

    /// <summary>弹一条底部提示（窗口被收进托盘时不弹）。</summary>
    public void ShowNotification(string message, bool error)
    {
        if (!IsVisible)
        {
            return;
        }

        ToastText.Text = message;
        ToastDot.SetResourceReference(Border.BackgroundProperty, error ? "ErrorBrush" : "AccentBrush");
        ToastText.SetResourceReference(TextBlock.ForegroundProperty, error ? "TextErrorBrush" : "ToastTextBrush");
        ToastBar.Visibility = Visibility.Visible;

        _toastTimer.Stop();
        _toastTimer.Start();
    }

    /// <summary>收进托盘（不退出进程）。</summary>
    public void HideToTray() => Hide();

    /// <summary>从托盘恢复并把窗口叫到前台。</summary>
    public void RestoreFromTray()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Show();
        Activate();
        Topmost = true;
        Topmost = false;
    }

    /// <summary>允许真正关闭窗口（退出流程走这里，否则会先收进托盘）。</summary>
    public void AllowClose() => _allowClose = true;

    // ---------------------------------------------------------------- 导航

    private void BuildNavigation()
    {
        AddGroup("设备互联");
        AddItem("ihome", "概览", "btnicon/deviceCenterLogo");
        AddItem("environment", "运行环境", "btnicon/xiaomi_pc_host_information");

        AddGroup("米家设备");
        AddItem("devices", "设备", "btnicon/phone");
        AddItem("scenes", "场景", "btnicon/SmartShareDesktop_Normal", name: "scenes");
        AddItem("automation", "自动化", "btnicon/Ring");

        AddSpacer();

        AddItem("notifications", "通知", "btnicon/warning_blue", badge: true);
        AddItem("logs", "日志", "midrop/drop_txt");
        AddItem("settings", "设置", "btnicon/general-more");

        var voice = new Button
        {
            Style = (Style)FindResource("GhostButtonStyle"),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Height = 36,
            Margin = new Thickness(4, 10, 4, 0),
            Padding = new Thickness(12, 0, 12, 0),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new Controls.SvgIcon
                    {
                        Icon = "btnicon/XiaoaiApp",
                        Width = 17,
                        Height = 17,
                        Margin = new Thickness(0, 0, 10, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                    new TextBlock
                    {
                        Text = "小爱语音",
                        FontSize = 13,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                },
            },
        };
        voice.Click += (_, _) => App.Current.ShowVoiceDialog();
        NavStack.Children.Add(voice);
    }

    private void AddGroup(string title)
    {
        NavStack.Children.Add(new TextBlock
        {
            Text = title,
            Margin = new Thickness(12, 12, 12, 4),
            FontSize = 11,
            FontFamily = (FontFamily)FindResource("MiSans"),
            Foreground = (Brush)FindResource("NavGroupForegroundBrush"),
        });
    }

    private void AddSpacer() => NavStack.Children.Add(new Border { Height = 1, Margin = new Thickness(12, 10, 12, 6) });

    private void AddItem(string tag, string label, string icon, string? name = null, bool badge = false)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new Controls.SvgIcon
        {
            Icon = icon,
            Width = 17,
            Height = 17,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });

        var text = new TextBlock
        {
            Text = label,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
        };
        content.Children.Add(text);

        if (badge)
        {
            var badgeText = new TextBlock
            {
                Text = "0",
                FontSize = 10,
                FontFamily = (FontFamily)FindResource("MiSansMedium"),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
            };
            badgeText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            badgeText.Tag = "badge";
            content.Children.Add(badgeText);
        }

        var item = new RadioButton
        {
            Content = content,
            GroupName = "MainNav",
            Style = (Style)FindResource("NavItemButtonStyle"),
            Tag = tag,
            Margin = new Thickness(4, 1, 4, 1),
            MinHeight = 38,
        };

        item.Checked += (_, _) => ShowPage(tag);

        // 内容是自己拼的图标 + 文字，UIA 拿不到名字，这里补上（读屏与自动化都要靠它）
        System.Windows.Automation.AutomationProperties.SetName(item, label);

        if (name is not null)
        {
            item.Name = name.Replace("-", "_");
        }

        _navItems[tag] = item;
        NavStack.Children.Add(item);
    }

    /// <summary>切到某个页面（导航项与托盘入口最终都落到这里）。</summary>
    private void ShowPage(string tag)
    {
        var normalized = tag switch
        {
            "screen" or "iscreen" or "transfers" or "itransfers" => "ihome",
            "connect" or "iconnect" or "keyboard" or "clipboard" or "ikeyboard" => "settings",
            "idevices" => "ihome",
            _ => tag,
        };

        if (normalized == "scenes" && !App.Current.Settings.ShowScenesEntry)
        {
            normalized = "devices";
        }

        if (ContentHost.Content is IRefreshablePage previous && previous.PageTag == normalized)
        {
            previous.Refresh();
            return;
        }

        if (_navItems.TryGetValue(normalized, out var item) && item.IsChecked != true)
        {
            item.IsChecked = true;
        }

        _currentTag = normalized;
        ContentHost.Content = Router.Create(normalized);
    }

    private void OnNotificationsChanged()
    {
        var unread = App.Current.NotificationCenter.UnreadCount;
        Dispatcher.BeginInvoke(() =>
        {
            if (_navItems.TryGetValue("notifications", out var item)
                && item.Content is StackPanel panel
                && panel.Children.OfType<TextBlock>().LastOrDefault(block => (string?)block.Tag == "badge") is { } badge)
            {
                badge.Text = unread > 99 ? "99+" : unread.ToString();
                badge.Visibility = unread > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }, DispatcherPriority.Background);
    }

    private void OnSettingsApplied(object? sender, EventArgs e)
    {
        if (!App.Current.Settings.ShowScenesEntry && _currentTag == "scenes")
        {
            Navigate("devices");
        }
    }

    // ---------------------------------------------------------------- 登录状态

    private void OnAuthChanged(object? sender, EventArgs e) => SyncLoginStatus();

    private void OnProfileChanged(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(SyncLoginStatus, DispatcherPriority.Background);

    private void SyncLoginStatus()
    {
        var hub = App.Current.Hub;
        if (hub.HasCredentials)
        {
            LoginText.Text = string.IsNullOrWhiteSpace(hub.NickName) ? "已登录" : hub.NickName;
            AvatarInitial.Text = string.IsNullOrWhiteSpace(hub.NickName)
                ? "米"
                : hub.NickName[..1];
            AvatarInitial.Visibility = Visibility.Visible;

            if (!string.IsNullOrWhiteSpace(hub.AvatarPath) && File.Exists(hub.AvatarPath))
            {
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
                    AppLog.Warn($"头像加载失败：{ex.Message}");
                    AvatarBrush.ImageSource = null;
                }
            }
            else
            {
                AvatarBrush.ImageSource = null;
            }

            LoginChip.ToolTip = "米家账号已登录，点击打开设置里的账号分区";
            return;
        }

        LoginText.Text = "未登录";
        AvatarInitial.Text = "米";
        AvatarInitial.Visibility = Visibility.Visible;
        AvatarBrush.ImageSource = null;
        LoginChip.ToolTip = "点击扫码登录米家账号（设备互联不需要登录）";
    }

    private void OnLoginChipClick(object sender, MouseButtonEventArgs e)
    {
        if (App.Current.Hub.HasCredentials)
        {
            App.Current.OpenSettings();
            return;
        }

        App.Current.ShowLogin();
    }

    // ---------------------------------------------------------------- 窗口动作

    private void OnTitleBarMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        if (e.ButtonState != MouseButtonState.Pressed || _maximized)
        {
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // 拖动过程中松开了鼠标：忽略
        }
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        var settings = App.Current.Settings;
        if (settings.MinimizeToTrayOnMinimize && App.Current.Tray?.IsAvailable == true)
        {
            _hidingToTray = true;
            try
            {
                Hide();
                App.Current.ShowTrayHintOnce();
            }
            finally
            {
                _hidingToTray = false;
            }

            return;
        }

        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeClick(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        if (!_allowClose && TryHideToTray())
        {
            return;
        }

        App.Current.ExitApplication();
    }

    private void OnOpenControlCenterClick(object sender, RoutedEventArgs e)
        => App.Current.ShowControlCenter();

    private void ToggleMaximize()
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnStateChanged(object? sender, EventArgs e)
    {
        _maximized = WindowState == WindowState.Maximized;
        WindowFrame.CornerRadius = new CornerRadius(_maximized ? 0 : 8);
        WindowFrame.BorderThickness = new Thickness(_maximized ? 0 : 1);

        // 最大化时右下角是「还原」：两枚错位的小方块
        MaximizeGlyph.Data = Geometry.Parse(
            _maximized
                ? "M0,3 L7,3 L7,10 M3,0 L10,0 L10,7 L3,7"
                : "M0.5,0.5 L9.5,0.5 L9.5,9.5 L0.5,9.5 Z");
        MaximizeGlyph.StrokeThickness = 1;
        MaximizeButton.ToolTip = _maximized ? "还原" : "最大化";
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_maximized || WindowState != WindowState.Normal)
        {
            return;
        }

        var settings = App.Current.Settings;
        settings.WindowWidth = (int)Math.Round(ActualWidth);
        settings.WindowHeight = (int)Math.Round(ActualHeight);
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose)
        {
            Detach();
            return;
        }

        if (_hidingToTray)
        {
            return;
        }

        // 关窗即收进托盘：托盘不可用时不能拦，否则用户没有入口把窗口叫回来
        if (TryHideToTray())
        {
            e.Cancel = true;
            return;
        }

        e.Cancel = true;
        App.Current.ExitApplication();
    }

    private bool TryHideToTray()
    {
        var settings = App.Current.Settings;
        if (!settings.MinimizeToTray || App.Current.Tray?.IsAvailable != true)
        {
            return false;
        }

        SettingsStore.Save(settings);
        Hide();
        App.Current.ShowTrayHintOnce();
        return true;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Ctrl+Shift+C 之外不再占用快捷键；这里只处理 Esc 关闭提示条
        if (e.Key == Key.Escape && ToastBar.Visibility == Visibility.Visible)
        {
            ToastBar.Visibility = Visibility.Collapsed;
            _toastTimer.Stop();
        }
    }

    private void Detach()
    {
        App.Current.AuthChanged -= OnAuthChanged;
        App.Current.Hub.ProfileChanged -= OnProfileChanged;
        App.Current.SettingsApplied -= OnSettingsApplied;
        App.Current.NotificationCenter.Changed -= OnNotificationsChanged;
        (ContentHost.Content as IRefreshablePage)?.Detach();
        ContentHost.Content = null;
    }

    private object FindResource(string key) => (object)Resources[key] ?? Application.Current.FindResource(key);
}

/// <summary>可刷新的导航页：同一 Tag 再次进入时不再重建页面，只刷新数据。</summary>
public interface IRefreshablePage
{
    /// <summary>该页对应的导航 Tag（不叫 Tag，避免与 <see cref="System.Windows.FrameworkElement.Tag"/> 冲突）。</summary>
    string PageTag { get; }

    /// <summary>重新读一次数据。</summary>
    void Refresh();

    /// <summary>页面离开时摘掉事件订阅。</summary>
    void Detach();
}
