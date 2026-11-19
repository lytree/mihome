using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using MiHome.Desktop.Services;
using MiHome.Desktop.Views;
using MiHome.Interconnect.PcBusiness;

namespace MiHome.Desktop;

/// <summary>
/// 主窗口：48 高顶栏 + 96 宽图标导航栏 + 内容区 + 底部提示条。
/// </summary>
/// <remarks>
/// 骨架照小米电脑管家的浏览器壳（6.0.0.39 的 dist 资源）做，但只做结构适配、不做逐像素复刻：
/// 1160×756、顶栏 48（品牌 + 账号 + 最小化 / 关闭）、图标栏 96（每格 64×60，图标 28 在上、标签在下）、
/// 内容区右侧与底部各留 32；外壳仍是 WPF 原生控件，不引 WebView。
/// 导航为设备互联组（概览 / 小米互传 / 妙享桌面 / 剪贴板 / 运行环境）
/// 与底部固定的通知 / 日志 / 设置；设备列表页不进导航，从概览的设备卡进入。
/// 米家设备控制已移出桌面端。
/// </remarks>
public sealed partial class MainWindow : Window
{
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly Dictionary<string, RadioButton> _navItems = [];
    private bool _allowClose;
    private bool _hidingToTray;
    private bool _maximized;
    private bool _refreshingAccount;
    private string? _lastAccountSummary;
    private string? _avatarUrl;
    private PcAccountInfo? _cachedAccount;
    private DispatcherTimer? _accountRetryTimer;
    private int _accountRetries;
    private bool _accountServiceAvailable;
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

        // Popup 不在可视树里，XAML 的 ElementName 绑定拿不到按钮，只能在这里直接指定位目标
        AccountPopup.PlacementTarget = AccountButton;

        App.Current.NotificationCenter.Changed += OnNotificationsChanged;

        // 账号信息：启动拉一次，之后随连接状态变化 / 窗口重新激活（从官方登录窗回来）再拉。
        // 注意不能在构造里碰 AppServices —— 主窗口是先于 OnStartup 里的 Initialize 建出来的。
        Loaded += OnLoadedRefreshAccount;
        Activated += (_, _) =>
        {
            // 从官方登录窗 / 别的页面切回来时重新给满重试次数
            _accountRetries = 0;
            _ = RefreshAccountAsync();
        };

        // 本窗口是互联子页的常驻宿主：控制中心浮层 / 设备详情页的 Open 转发到这里时
        // 就是切左侧导航；窗口收进托盘时先恢复再切，避免子页开进看不见的窗口。
        InterconnectHost.Attach(
            tag =>
            {
                if (!IsVisibleToUser)
                {
                    RestoreFromTray();
                }

                Navigate(tag);
            },
            () => Navigate("ihome"));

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

    /// <summary>当前停在哪一页。</summary>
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
        }

        ShowPage(tag);
    }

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
        AddItem("ihome", "概览", "IconDashboard");
        AddItem("transfers", "小米互传", "IconTransfer");
        AddItem("screen", "妙享桌面", "IconDesktop");
        AddItem("clipboard", "剪贴板", "IconClipboard", toolTip: "跨设备剪贴板");
        AddItem("environment", "运行环境", "IconEnvironment");

        // 通知 / 日志 / 设置钉在导航栏底部（官方 side-bar 的 bottom group）
        AddItem("notifications", "通知", "IconBell", badge: true, bottom: true);
        AddItem("logs", "日志", "IconLog", bottom: true);
        AddItem("settings", "设置", "IconSettings", bottom: true);
    }

    /// <summary>
    /// 官方 side-bar 的 nav-btn：64×60 一格里图标 28 在上、11 号标签在下，整格可点。
    /// 图标走 <c>Themes/Icons.xaml</c> 的线性图形，描边取当前项的 Foreground（选中即强调色）。
    /// </summary>
    private void AddItem(string tag, string label, string iconKey, bool badge = false, bool bottom = false, string? toolTip = null)
    {
        var stack = new StackPanel
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        stack.Children.Add(CreateLineIcon(iconKey, "RadioButton"));
        stack.Children.Add(new TextBlock
        {
            Text = label,
            Margin = new Thickness(0, 6, 0, 0),
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        });

        var content = new Grid();
        content.Children.Add(stack);

        if (badge)
        {
            var badgeBorder = new Border
            {
                MinWidth = 16,
                Height = 16,
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(0, 4, 4, 0),
                CornerRadius = new CornerRadius(8),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed,
            };
            badgeBorder.SetResourceReference(Border.BackgroundProperty, "ErrorBrush");
            var badgeText = new TextBlock
            {
                Text = "0",
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            badgeText.SetResourceReference(TextBlock.ForegroundProperty, "WhiteBrush");
            badgeBorder.Child = badgeText;
            badgeBorder.Tag = "badge";
            content.Children.Add(badgeBorder);
        }

        var item = new RadioButton
        {
            Content = content,
            GroupName = "MainNav",
            Style = (Style)FindResource("NavRailItemStyle"),
            Tag = tag,
            ToolTip = toolTip ?? label,
        };

        // 用 Click 而不是 Checked：设备页这类不在导航里的页面停留时，导航项仍是选中态，
        // 再点一次同一个项不会触发 Checked，必须靠 Click 才能回到概览。
        item.Click += (_, _) => ShowPage(tag);

        // 内容是自己拼的图标 + 文字，UIA 拿不到名字，这里补上（读屏与自动化都要靠它）
        System.Windows.Automation.AutomationProperties.SetName(item, toolTip ?? label);

        _navItems[tag] = item;
        (bottom ? NavBottomStack : NavStack).Children.Add(item);
    }

    /// <summary>
    /// 取 <c>Themes/Icons.xaml</c> 里的线性图形并套统一描边（1.5、圆头、圆角），
    /// 颜色绑到祖先控件的 Foreground，这样导航项选中 / 悬停时图标跟着变强调色。
    /// </summary>
    private FrameworkElement CreateLineIcon(string key, string ancestorType, double size = 24)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = (Geometry)FindResource(key),
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            IsHitTestVisible = false,
        };

        var type = ancestorType == "RadioButton" ? typeof(RadioButton) : typeof(Button);
        path.SetBinding(
            System.Windows.Shapes.Shape.StrokeProperty,
            new Binding(nameof(Control.Foreground))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, type, 1),
            });

        return path;
    }

    /// <summary>切到某个页面（导航项与托盘入口最终都落到这里）。</summary>
    private void ShowPage(string tag)
    {
        // 旧深链别名归一到现在的导航 Tag（互传 / 妙享桌面 / 设备互联 / 剪贴板都已是独立导航项）
        var normalized = tag switch
        {
            "iscreen" => "screen",
            "itransfers" => "transfers",
            "idevices" or "connect" or "iconnect" => "devices",
            "keyboard" or "ikeyboard" => "clipboard",
            _ => tag,
        };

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
                && item.Content is Grid content
                && content.Children.OfType<Border>().FirstOrDefault(border => (string?)border.Tag == "badge") is { } badge)
            {
                if (badge.Child is TextBlock text)
                {
                    text.Text = unread > 99 ? "99+" : unread.ToString();
                }

                badge.Visibility = unread > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }, DispatcherPriority.Background);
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

    /// <summary>
    /// 点账号：展开 / 收起账号详情浮层（内容与顶栏同一次读取，不另外请求）。
    /// </summary>
    /// <remarks>
    /// 直接在这里置 <c>IsOpen</c> 会被同一次点击的 MouseUp 顶掉（<c>StaysOpen=False</c> 把
    /// 按钮也算作外部点击），所以推迟到 Input 优先级再开。
    /// </remarks>
    private void OnAccountClick(object sender, RoutedEventArgs e)
    {
        if (AccountPopup.IsOpen)
        {
            AccountPopup.IsOpen = false;
            return;
        }

        AppLog.Info("account", "展开账号详情浮层");
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => AccountPopup.IsOpen = true));
    }

    private void OnAccountPopupOpened(object? sender, EventArgs e)
    {
        // 浮层宽 344（卡片 320 + 左右各 12 的投影留白）。按窗口右边缘对齐而不是按按钮宽度猜：
        // 账号按钮右边还有三枚窗口按钮，卡片贴右边缘看起来才整齐
        var buttonLeft = AccountButton.TransformToAncestor(this).Transform(new Point(0, 0)).X;
        AccountPopup.HorizontalOffset = ActualWidth - 12 - 332 - buttonLeft;

        _ = RefreshAccountAsync();
    }

    private void OnAccountFlyoutCloseRequested(object? sender, EventArgs e) => AccountPopup.IsOpen = false;

    /// <summary>登录 / 退出成功：清掉缓存与头像，重读账号，并让当前页跟着刷新。</summary>
    private void OnAccountFlyoutAccountChanged(object? sender, EventArgs e)
    {
        _cachedAccount = null;
        _avatarUrl = null;
        _accountRetries = 0;
        AccountFlyout.ResetAvatar();
        _ = RefreshAccountAsync();
        (ContentHost.Content as IRefreshablePage)?.Refresh();
    }

    private void OnInterconnectStateChanged()
        => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => _ = RefreshAccountAsync()));

    /// <summary>未登录时补几次重试（业务管道 / 互联宿主刚起来时第一次调用常常拿不到）。</summary>
    private void ScheduleAccountRetry()
    {
        if (_accountRetries >= 3)
        {
            return;
        }

        _accountRetries++;
        if (_accountRetryTimer is null)
        {
            _accountRetryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            _accountRetryTimer.Tick += (_, _) =>
            {
                _accountRetryTimer!.Stop();
                _ = RefreshAccountAsync();
            };
        }

        _accountRetryTimer.Stop();
        _accountRetryTimer.Start();
    }

    /// <summary>窗口加载后再挂会话事件（构造期 <see cref="AppServices"/> 还没注入）。</summary>
    private void OnLoadedRefreshAccount(object? sender, RoutedEventArgs e)
    {
        AppServices.Interconnect.StateChanged -= OnInterconnectStateChanged;
        AppServices.Interconnect.StateChanged += OnInterconnectStateChanged;
        _accountRetries = 0;
        _ = RefreshAccountAsync();
    }

    /// <summary>
    /// 顶栏账号：昵称 / 头像 / uid 三件套，来源与电脑管家 WPF 外壳一致
    /// （<c>mi_pc_business_thrift</c> 的 <c>get_login_info</c>）。宿主没跑或未登录时显示「未登录」。
    /// </summary>
    private async Task RefreshAccountAsync()
    {
        // Activated 会连着触发好几次，重入时直接跳过，避免重复打管道
        if (_refreshingAccount || !IsLoaded)
        {
            return;
        }

        _refreshingAccount = true;
        try
        {
            PcAccountInfo? account = null;
            try
            {
                account = await AppServices.Interconnect.GetPcAccountAsync();
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException)
            {
                AppLog.Warn($"读取账号信息失败：{ex.Message}");
            }

            var loggedIn = account?.IsLoggedIn == true;
            var uid = account?.UserId;

            // get_login_info 走 XiaomiHost 的业务管道，宿主没起来时拿不到昵称 / 头像；
            // 这时退回互联宿主的 interconnect.getAccountStatus（只有登录态与 uid）
            if (!loggedIn && AppServices.Interconnect.IsConnected)
            {
                try
                {
                    if (await AppServices.Interconnect.GetAccountStatusAsync() is { LoggedIn: true } status)
                    {
                        loggedIn = true;
                        uid ??= status.UserId;
                    }
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException)
                {
                    AppLog.Warn($"读取互联账号态失败：{ex.Message}");
                }
            }

            // 业务管道偶发回空（同一次启动里第一次成功、第二次失败）：留着上一次读到的昵称 / 头像，
            // 只有明确登出才清缓存，避免头像和昵称在界面上闪回「未登录」
            if (loggedIn)
            {
                if (account is { IsLoggedIn: true })
                {
                    _cachedAccount = account;
                }
            }
            else
            {
                _cachedAccount = null;
            }

            var known = _cachedAccount;
            var nickName = known?.NickName;
            var hasNick = !string.IsNullOrWhiteSpace(nickName);

            AccountName.Text = !loggedIn ? "未登录" : hasNick ? nickName! : "已登录";
            AccountInitial.Text = loggedIn && hasNick ? nickName![..1] : "米";
            AccountButton.ToolTip = !loggedIn
                ? "登录小米账号"
                : string.IsNullOrWhiteSpace(uid) ? "小米账号已登录" : $"小米账号：{uid}";

            // 业务管道回过一次就认为账号服务可用：未登录时 get_login_info 也会给正常回包
            // （IsLoggedIn=false），只有连不上才拿到 null，用它区分「没登录」和「服务不可用」
            if (account is not null)
            {
                _accountServiceAvailable = true;
            }

            AccountFlyout.Apply(_cachedAccount, loggedIn, uid, _accountServiceAvailable);

            var summary = !loggedIn ? "未登录" : hasNick ? $"{nickName}（{uid}）" : $"已登录（{uid}）";
            if (summary != _lastAccountSummary)
            {
                _lastAccountSummary = summary;
                AppLog.Info("account", "账号信息：{Summary}", summary);
            }

            // 业务管道偶发回空（实测同一天里几次成功、一次失败）：拿不到昵称时按 2.5 秒间隔重试几次，
            // 连上或登录窗回来后（Activated 会把次数清零）都能自己恢复
            if (loggedIn && hasNick)
            {
                _accountRetries = 0;
            }
            else
            {
                ScheduleAccountRetry();
            }

            var avatarUrl = loggedIn ? known?.AvatarUrl : null;
            if (string.IsNullOrWhiteSpace(avatarUrl))
            {
                // 未登录 / 没有头像地址：回到首字底板
                if (_avatarUrl is not null)
                {
                    _avatarUrl = null;
                    AccountAvatarBrush.ImageSource = null;
                    AccountInitial.Visibility = Visibility.Visible;
                    AccountAvatarHost.Visibility = Visibility.Collapsed;
                }

                return;
            }

            if (avatarUrl == _avatarUrl)
            {
                return;
            }

            try
            {
                // 头像是远端地址：交给 WPF 异步解码，失败就保留首字
                var image = new BitmapImage();
                image.BeginInit();
                image.DecodePixelWidth = 48;
                image.UriSource = new Uri(avatarUrl!, UriKind.Absolute);
                image.EndInit();

                AccountAvatarBrush.ImageSource = image;
                AccountInitial.Visibility = Visibility.Collapsed;
                AccountAvatarHost.Visibility = Visibility.Visible;
                _avatarUrl = avatarUrl;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException)
            {
                AppLog.Warn($"顶栏头像加载失败：{ex.Message}");
            }
        }
        finally
        {
            _refreshingAccount = false;
        }
    }

    private void ToggleMaximize()
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnStateChanged(object? sender, EventArgs e)
    {
        _maximized = WindowState == WindowState.Maximized;

        // 官方壳是 SingleBorderWindow + CanMinimize，窗口靠系统边框贴边；
        // 我们自绘外框，最大化时同样去掉圆角与描边
        WindowFrame.CornerRadius = new CornerRadius(_maximized ? 0 : 8);
        WindowFrame.BorderThickness = new Thickness(_maximized ? 0 : 0.8);

        // 还原态画两个错开的小方块（前一个闭合、后一个只留右上两条边），最大化态画一个方块
        MaximizeGlyph.Data = Geometry.Parse(
            _maximized
                ? "M2.5,0.5 L9.5,0.5 L9.5,7.5 M0.5,2.5 L7.5,2.5 L7.5,9.5 L0.5,9.5 Z"
                : "M0.5,0.5 L9.5,0.5 L9.5,9.5 L0.5,9.5 Z");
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
        App.Current.NotificationCenter.Changed -= OnNotificationsChanged;
        AppServices.Interconnect.StateChanged -= OnInterconnectStateChanged;
        _accountRetryTimer?.Stop();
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
