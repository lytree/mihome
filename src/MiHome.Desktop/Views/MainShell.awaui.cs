using System.IO;
using AwAUI;
using AwAUI.Platform;
using AwAUI.Svg;
using AwAUI.UI;
using MiHome.Desktop.Services;
using MiHome.Interconnect.PcBusiness;

namespace MiHome.Desktop.Views;

/// <summary>
/// 主窗口内容：48 高顶栏 + 96 宽图标导航栏 + 内容区 + 底部提示条 + 账号浮层。
/// </summary>
/// <remarks>
/// 骨架照小米电脑管家壳做结构适配，但视觉、控件与事件全部由 AwAUI 自绘（2026-12-16 替换 WPF），
/// 不引 WebView、不做逐像素复刻。页面由 <see cref="Router"/> 创建，切换时旧页卸载、新页挂载。
/// </remarks>
public partial class MainShell : Component
{
    private readonly State<int> _rev = new(0);

    private Component? _currentPage;
    private int _pageSeq;

    // ---------------------------------------------------------------- 提示条

    private string? _toastMessage;
    private bool _toastError;
    private UiTimer? _toastTimer;

    // ---------------------------------------------------------------- 账号

    private bool _accountOpen;
    private string _accountName = "未登录";
    private string _accountInitial = "米";
    private string _accountTooltip = "登录小米账号";
    private bool _accountLoggedIn;
    private string? _accountUid;
    private string? _accountNickName;
    private bool _accountHasNick;
    private bool _accountAvailable;
    private bool _accountBusy;
    private bool _logoutConfirmOpen;
    private string? _accountHint;
    private ImageSource? _avatarSource;
    private string? _avatarUrl;
    private PcAccountInfo? _cachedAccount;
    private bool _refreshingAccount;
    private int _accountRetries;
    private UiTimer? _accountRetryTimer;
    private string? _lastAccountSummary;

    /// <summary>创建主壳。</summary>
    public MainShell()
    {
        _currentPage = CreatePage("ihome");
    }

    private Window? _boundWindow;

    /// <summary>当前停在哪一页。</summary>
    public string CurrentTag { get; private set; } = "ihome";

    private bool IsMaximized => HostWindow?.WindowState == WindowState.Maximized;

    private int UnreadCount => App.Current.NotificationCenter.UnreadCount;

    private string UnreadText => UnreadCount > 99 ? "99+" : UnreadCount.ToString();

    private record NavItem(string Tag, string Label, SvgDocument Icon, bool ShowBadge = false);

    private static readonly NavItem[] TopNav =
    [
        new("ihome", "概览", LineIcons.Home),
        new("transfers", "小米互传", LineIcons.Transfer),
        new("screen", "妙享桌面", LineIcons.Screen),
        new("clipboard", "剪贴板", LineIcons.Clipboard),
        new("environment", "运行环境", LineIcons.Environment),
    ];

    private static readonly NavItem[] BottomNav =
    [
        new("notifications", "通知", LineIcons.Bell, ShowBadge: true),
        new("logs", "日志", LineIcons.Log),
        new("settings", "设置", LineIcons.Settings),
    ];

    private string AccountName => _accountName;

    private string AccountInitial => _accountInitial;

    private string AccountTooltip => _accountTooltip;

    private bool AccountOpen => _accountOpen;

    private bool AccountLoggedIn => _accountLoggedIn;

    private string? AccountUid => _accountUid;

    private string AccountNickName => _accountNickName ?? string.Empty;

    private bool AccountHasNick => _accountHasNick;

    private bool AccountAvailable => _accountAvailable;

    private bool AccountBusy => _accountBusy;

    private bool LogoutConfirmOpen => _logoutConfirmOpen;

    private string? AccountHint => _accountHint;

    private ImageSource? AvatarSource => _avatarSource;

    private string? ToastMessage => _toastMessage;

    private bool ToastError => _toastError;

    // ---------------------------------------------------------------- 生命周期

    protected override void OnMount()
    {
        var app = App.Current;
        app.NotificationCenter.Changed += OnNotificationsChanged;
        UiTheme.Changed += OnThemeChanged;

        AppServices.Interconnect.StateChanged -= OnInterconnectStateChanged;
        AppServices.Interconnect.StateChanged += OnInterconnectStateChanged;

        _boundWindow = HostWindow;
        if (_boundWindow is { } window)
        {
            window.StateChanged -= OnWindowStateChanged;
            window.StateChanged += OnWindowStateChanged;
        }

        // 菜单 / 托盘触发的导航与页内入口都经 InterconnectHost 回到主窗口
        var registration = InterconnectHost.Attach(
            tag =>
            {
                if (!App.Current.Window.IsVisibleToUser)
                {
                    App.Current.Window.RestoreFromTray();
                }

                Navigate(tag);
            },
            () => Navigate("ihome"));
        _hostRegistration = registration;

        _ = RefreshAccountAsync();
    }

    private IDisposable? _hostRegistration;

    protected override void OnUnmount()
    {
        var app = App.Current;
        app.NotificationCenter.Changed -= OnNotificationsChanged;
        UiTheme.Changed -= OnThemeChanged;
        AppServices.Interconnect.StateChanged -= OnInterconnectStateChanged;

        if (_boundWindow is { } window)
        {
            window.StateChanged -= OnWindowStateChanged;
            _boundWindow = null;
        }

        _hostRegistration?.Dispose();
        _hostRegistration = null;

        _toastTimer?.Stop();
        _accountRetryTimer?.Stop();
    }

    /// <summary>窗口重新激活：账号重试计数清零并刷新一次。</summary>
    public void OnWindowActivated()
    {
        _accountRetries = 0;
        _ = RefreshAccountAsync();
    }

    private void OnNotificationsChanged() => Refresh();
    private void OnInterconnectStateChanged() => App.Current.Ui.Post(() => _ = RefreshAccountAsync());

    private void OnWindowStateChanged(Window window) => Refresh();

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        IconLoader.ClearCache();
        Refresh();
    }

    private void Refresh() => _rev.Value++;

    // ---------------------------------------------------------------- 导航

    /// <summary>按导航 Tag 切页；同 Tag 再次进入只刷新数据。</summary>
    public void Navigate(string tag)
    {
        var normalized = tag switch
        {
            "iscreen" => "screen",
            "itransfers" => "transfers",
            "idevices" or "connect" or "iconnect" => "devices",
            "keyboard" or "ikeyboard" => "clipboard",
            _ => tag,
        };

        if (CurrentTag == normalized && _currentPage is IRefreshablePage previous)
        {
            previous.Refresh();
            return;
        }

        _accountOpen = false;
        CurrentTag = normalized;
        _currentPage = CreatePage(normalized);
        Refresh();
    }

    private Component CreatePage(string tag)
    {
        var page = Router.Create(tag);
        page.Key = $"page-{tag}-{++_pageSeq}";
        return page;
    }

    /// <summary>当前页刷新（账号登录 / 退出、设置保存后调用）。</summary>
    public void RefreshCurrentPage() => (_currentPage as IRefreshablePage)?.Refresh();

    /// <summary>退出前让当前页摘掉订阅与定时器。</summary>
    public void DetachCurrentPage()
    {
        (_currentPage as IRefreshablePage)?.Detach();
    }

    // ---------------------------------------------------------------- 提示条

    /// <summary>弹一条底部提示（窗口收进托盘由 MainWindow 先拦掉）。</summary>
    public void ShowToast(string message, bool error)
    {
        _toastMessage = message;
        _toastError = error;

        _toastTimer ??= CreateToastTimer();
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(6);
        _toastTimer.Start();
        Refresh();
    }

    private UiTimer CreateToastTimer()
    {
        var timer = new UiTimer(App.Current.Ui) { IsRepeating = false };
        timer.Tick += (_, _) =>
        {
            _toastMessage = null;
            Refresh();
        };
        return timer;
    }

    // ---------------------------------------------------------------- 窗口按钮

    private void OnTitleBarPointerDown(PointerEvent e)
    {
        if (e.Button != PointerButtons.Left || HostWindow is not { } window)
        {
            return;
        }

        // 双击标题栏切换最大化：AwAUI 的指针事件不带 ClickCount，这里按时间 + 位置自行判断
        var now = Environment.TickCount64;
        var isDoubleClick = now - _lastTitlePointerDown < 400;
        _lastTitlePointerDown = now;
        if (isDoubleClick)
        {
            window.ToggleMaximize();
            return;
        }

        if (!window.IsMaximized)
        {
            window.BeginDragMove();
        }
    }

    private long _lastTitlePointerDown = -1000;

    private void OnMinimizeClick() => App.Current.Window.MinimizeFromTitleBar();

    private void OnMaximizeClick() => App.Current.Window.ToggleMaximize();

    private void OnCloseClick() => App.Current.Window.CloseFromTitleBar();

    // ---------------------------------------------------------------- 账号浮层

    private void OnAccountClick()
    {
        _accountOpen = !_accountOpen;
        Refresh();
        if (_accountOpen)
        {
            AppLog.Info("account", "展开账号详情浮层");
            _ = RefreshAccountAsync();
        }
    }

    private void CloseAccount()
    {
        _accountOpen = false;
        Refresh();
    }

    private void OnCopyUidClick() => _ = CopyUidAsync();

    private async Task CopyUidAsync()
    {
        if (string.IsNullOrWhiteSpace(_accountUid))
        {
            return;
        }

        try
        {
            await App.Current.Platform.Clipboard.SetTextAsync(_accountUid).ConfigureAwait(true);
            ShowAccountHint("小米ID 已复制");
        }
        catch (Exception ex)
        {
            ShowAccountHint("复制失败，剪贴板正被其他程序占用");
            AppLog.Warn($"复制小米ID失败：{ex.Message}");
        }
    }

    private void OnManageAccountClick()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://account.xiaomi.com/")
            {
                UseShellExecute = true,
            });
            CloseAccount();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowAccountHint("打开浏览器失败");
            AppLog.Warn($"打开小米账号页失败：{ex.Message}");
        }
    }

    private void ToggleLogoutConfirm()
    {
        _logoutConfirmOpen = !_logoutConfirmOpen;
        Refresh();
    }

    private void CancelLogout()
    {
        _logoutConfirmOpen = false;
        Refresh();
    }

    private async Task ConfirmLogoutAsync()
    {
        if (_accountBusy)
        {
            return;
        }

        _accountBusy = true;
        Refresh();
        ShowAccountHint("正在退出登录…");

        try
        {
            var ok = await AppServices.Interconnect.RequestPcLogoutAsync().ConfigureAwait(true);
            if (ok)
            {
                _logoutConfirmOpen = false;
                ShowAccountHint("已退出登录");
                ResetAndReloadAccount();
            }
            else
            {
                ShowAccountHint("退出失败：小米电脑管家可能未运行，或账号仍处于登录态");
            }
        }
        finally
        {
            _accountBusy = false;
            Refresh();
        }
    }

    private async Task LoginAsync()
    {
        if (_accountBusy || !_accountAvailable)
        {
            return;
        }

        _accountBusy = true;
        Refresh();
        ShowAccountHint("正在打开小米账号登录窗口，完成登录后会自动刷新…");

        try
        {
            // 官方登录窗（MiUserLogon.exe）关掉或超时才回包，这里最长等 3.5 分钟
            var result = await AppServices.Interconnect.RequestPcLoginAsync().ConfigureAwait(true);
            if (result?.IsLoggedIn == true)
            {
                ShowAccountHint("登录成功");
                ResetAndReloadAccount();
            }
            else
            {
                ShowAccountHint(result is null ? "登录窗口已关闭，未完成登录" : "账号仍未登录");
            }
        }
        finally
        {
            _accountBusy = false;
            Refresh();
        }
    }

    private void ShowAccountHint(string hint)
    {
        _accountHint = hint;
        Refresh();
    }

    private void ResetAndReloadAccount()
    {
        _cachedAccount = null;
        _avatarUrl = null;
        _avatarSource = null;
        _accountRetries = 0;
        _ = RefreshAccountAsync();
        RefreshCurrentPage();
    }

    private void ScheduleAccountRetry()
    {
        if (_accountRetries >= 3)
        {
            return;
        }

        _accountRetries++;
        if (_accountRetryTimer is null)
        {
            _accountRetryTimer = new UiTimer(App.Current.Ui) { IsRepeating = false };
            _accountRetryTimer.Tick += (_, _) =>
            {
                _accountRetryTimer!.Stop();
                _ = RefreshAccountAsync();
            };
        }

        _accountRetryTimer.Stop();
        _accountRetryTimer.Interval = TimeSpan.FromSeconds(2.5);
        _accountRetryTimer.Start();
    }

    /// <summary>顶栏账号：昵称 / 头像 / uid，来源为电脑管家 <c>get_login_info</c>。</summary>
    private async Task RefreshAccountAsync()
    {
        if (_refreshingAccount)
        {
            return;
        }

        _refreshingAccount = true;
        try
        {
            PcAccountInfo? account = null;
            try
            {
                account = (await AppServices.Interconnect.ReadAccountAsync().ConfigureAwait(true)).Account;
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
                    if (await AppServices.Interconnect.GetAccountStatusAsync().ConfigureAwait(true) is { LoggedIn: true } status)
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

            _accountLoggedIn = loggedIn;
            _accountUid = uid;
            _accountNickName = nickName;
            _accountHasNick = hasNick;
            _accountAvailable = account is not null || _accountAvailable;
            _accountName = !loggedIn ? "未登录" : hasNick ? nickName! : "已登录";
            _accountInitial = loggedIn && hasNick ? nickName![..1] : "米";
            _accountTooltip = !loggedIn
                ? "登录小米账号"
                : string.IsNullOrWhiteSpace(uid) ? "小米账号已登录" : $"小米账号：{uid}";

            var avatarUrl = loggedIn ? known?.AvatarUrl : null;
            if (string.IsNullOrWhiteSpace(avatarUrl))
            {
                _avatarUrl = null;
                _avatarSource = null;
            }
            else if (avatarUrl != _avatarUrl)
            {
                try
                {
                    _avatarSource = ImageSource.FromUri(avatarUrl!);
                    _avatarUrl = avatarUrl;
                }
                catch (Exception ex) when (ex is NotSupportedException or UriFormatException)
                {
                    AppLog.Warn($"顶栏头像加载失败：{ex.Message}");
                    _avatarUrl = null;
                    _avatarSource = null;
                }
            }

            var summary = !loggedIn ? "未登录" : hasNick ? $"{nickName}（{uid}）" : $"已登录（{uid}）";
            if (summary != _lastAccountSummary)
            {
                _lastAccountSummary = summary;
                AppLog.Info("account", "账号信息：{Summary}", summary);
            }

            if (loggedIn && hasNick)
            {
                _accountRetries = 0;
            }
            else
            {
                ScheduleAccountRetry();
            }

            Refresh();
        }
        finally
        {
            _refreshingAccount = false;
        }
    }
}
