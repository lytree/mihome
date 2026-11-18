using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MiHome.Desktop.Services;
using MiHome.Desktop.Views;

namespace MiHome.Desktop;

/// <summary>应用入口：持有全局设置、设备中枢、定时服务与互联组合根。</summary>
/// <remarks>
/// 界面栈是 WPF（2026-11-18 由 WinUI 3 整体替换），启动顺序与原来一致：
/// 提权子命令 → 提权重启 → 单实例 → 设置 / 设备中枢 → 主窗口 → 托盘 / 热键 → 导航。
/// 窗口收进托盘时进程继续跑，所以 <see cref="Application.ShutdownMode"/> 是 OnExplicitShutdown。
/// </remarks>
public partial class App : Application
{
    private MainWindow? _window;
    private ControlCenterWindow? _controlCenter;
    private TrayIconService? _tray;
    private bool _transferDialogOpen;
    private bool _exiting;
    private int _handlingUnhandled;

    /// <summary>退出时等待互联服务回收的上限。</summary>
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(2);

    /// <summary>创建应用。</summary>
    public App()
    {
        AppLog.Write("App 构造开始");

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            AppLog.Error("域级未处理异常", e.ExceptionObject as Exception ?? new Exception("未知异常"));
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Warn($"未观察的任务异常：{e.Exception.GetBaseException().Message}");
            e.SetObserved();
        };

        // 日志活到进程真正结束：关闭窗口时的异常也要能落盘
        AppDomain.CurrentDomain.ProcessExit += (_, _) => AppLog.Flush();
    }

    /// <summary>当前应用实例。</summary>
    public static new App Current => (App)Application.Current;

    /// <summary>应用设置。</summary>
    public AppSettings Settings { get; private set; } = new();

    /// <summary>设备中枢。</summary>
    public DeviceHub Hub { get; private set; } = null!;

    /// <summary>定时开关服务。</summary>
    public ScheduleService Scheduler { get; private set; } = null!;

    /// <summary>历史采样（设备详情页的趋势曲线）。</summary>
    public HistorySampler? History { get; private set; }

    /// <summary>自动化规则引擎（属性 / 定时触发 + 动作链）。</summary>
    public AutomationService Automation { get; private set; } = null!;

    /// <summary>应用内通知中心（记录定时 / 自动化 / 设备 / 互传的推送）。</summary>
    public NotificationCenter NotificationCenter { get; private set; } = null!;

    /// <summary>主窗口。</summary>
    public MainWindow Window => _window ?? throw new InvalidOperationException("窗口尚未创建");

    /// <summary>主窗口（可能还没创建）。</summary>
    public MainWindow? WindowOrNull => _window;

    /// <summary>系统托盘（初始化失败时为 <c>null</c>）。</summary>
    public TrayIconService? Tray => _tray;

    /// <summary>UI 线程调度（服务层与 ViewModel 用）。</summary>
    public UiDispatcher Ui { get; } = new(System.Windows.Threading.Dispatcher.CurrentDispatcher);

    /// <summary>设置被修改并落盘后触发（导航入口、强调色等跟着刷新）。</summary>
    public event EventHandler? SettingsApplied;

    /// <summary>米家登录态变化（扫码登录成功 / 退出登录）后触发。</summary>
    public event EventHandler? AuthChanged;

    /// <summary>主窗口句柄（文件选择器 / WinRT 交互用）。</summary>
    public nint WindowHandle => _window?.Handle ?? 0;

    /// <summary>按导航 Tag 切换页面（互联页内的快捷入口与托盘菜单共用）。</summary>
    public void SelectNav(string tag) => _window?.Navigate(tag);

    /// <inheritdoc />
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppLog.Write("OnStartup 开始");
        AppLog.Write($"运行日志目录：{AppLog.LogDirectory}");

        var args = Environment.GetCommandLineArgs();

        // 提权进程：由「运行环境」页通过 runas 拉起的第二份 MiHome，只做一件事就退出。
        // 必须放在单实例检查之前：它本来就该和主实例并存。
        // ① 防火墙放行 / 清拦截 / 撤销放行（见 InterconnectFirewall）
        if (InterconnectFirewall.TryRunFromCommandLine(args) is { } firewallExitCode)
        {
            AppLog.Write($"提权防火墙操作结束（退出码 {firewallExitCode}）");
            Environment.Exit(firewallExitCode);
            return;
        }

        // ② 互联核心服务的启动 / 停止（见 ElevatedServiceRunner）
        if (ElevatedServiceRunner.TryRunFromCommandLine(args) is { } elevatedExitCode)
        {
            AppLog.Write($"提权服务操作结束（退出码 {elevatedExitCode}）");
            Environment.Exit(elevatedExitCode);
            return;
        }

        // 提权重启实例：上一份进程还握着单实例锁、剪贴板热键与宿主管道，等它让出来再继续。
        ElevatedRelaunch.WaitForPredecessor(args);

        // 设置要在单实例检查之前读：默认提权开关决定这次启动是不是要换成管理员实例。
        Settings = SettingsStore.Load();

        if (Settings.RunElevated && !ElevatedServiceRunner.IsElevated())
        {
            if (ElevatedRelaunch.TryStart(out _))
            {
                AppLog.Write("默认以管理员权限运行：已拉起管理员实例，本进程退出");
                Shutdown();
                return;
            }

            AppLog.Warn("默认提权没有生效（已取消 UAC 或拉起失败），本次按普通权限启动");
        }

        // 单实例：第二个实例抢不到剪贴板热键（1409），还会撞上宿主单实例。
        if (!SingleInstanceGuard.TryAcquire())
        {
            AppLog.Write("已有米家桌面端在运行：本次启动退出");
            Shutdown();
            return;
        }

        ThemeService.ApplyInitial(Settings.Theme);
        AccentColorService.Apply(Settings.AccentColor);

        Hub = new DeviceHub(Settings);
        AppLog.Write($"设置已加载：数据目录 {SettingsStore.DataDirectory}，已有凭据={Hub.HasCredentials}");

        // 通知中心必须先于主窗口创建：主窗口构造里就订阅了它的 Changed
        NotificationCenter = new NotificationCenter(Ui);
        _window = new MainWindow();

        Scheduler = new ScheduleService(Hub, Ui);
        Scheduler.Notified += notice =>
        {
            Notify(notice.Body, notice.IsError);
            AppServices.Notifications.ShowSchedule(notice.Title, notice.Body);
        };
        Scheduler.Start();

        History = new HistorySampler(Hub, Ui);
        History.Start();

        Automation = new AutomationService(Hub, Ui);
        Automation.Notified += notice =>
        {
            Notify(notice.Body, notice.IsError);
            AppServices.Notifications.ShowAutomation(notice.Title, notice.Body);
        };
        Automation.Start();

        // 互联域的组合根：必须在任何互联页面创建之前初始化
        AppServices.Initialize(Settings, Ui, NotificationCenter);
        Hub.DeviceEventRaised += OnDeviceEventRaised;
        AppServices.TransferInbox.ArrivalPending += OnTransferArrivalPending;
        _ = StartInterconnectAsync();

        if (Hub.HasCredentials)
        {
            _ = RefreshProfileAsync();
        }

        _window.Show();
        _window.Activate();
        AppLog.Write("主窗口已激活");

        // 托盘跑在自己的 STA 线程上；菜单项与动作都回投到 UI 线程
        _tray = new TrayIconService(BuildTrayMenu, ShowMainWindow, Ui);
        AppLog.Write($"托盘可用={_tray.IsAvailable}");
        AppServices.Notifications.Fallback = (title, body, isError) => _tray?.ShowBalloon(title, body, isError);

        ApplyClipboardHotkey();

        // 未登录时先停在概览：米家账号是可选门，不登录也能用设备互联
        _window.Navigate("ihome");
        AppLog.Write("已导航到主壳");

        if (!Hub.HasCredentials)
        {
            ShowLogin(skipToInterconnect: true);
        }

        if (Settings.StartMinimizedToTray && _tray?.IsAvailable == true && Hub.HasCredentials)
        {
            _window.HideToTray();
            ShowTrayHintOnce();
            AppLog.Write("已按设置以托盘后台方式启动");
        }

        if (Settings.CheckUpdatesOnStartup)
        {
            _ = CheckForUpdatesAsync(interactive: false);
        }
    }

    /// <inheritdoc />
    protected override void OnExit(ExitEventArgs e)
    {
        AppLog.Flush();
        base.OnExit(e);
    }

    /// <summary>切换主题（<c>system</c> / <c>light</c> / <c>dark</c>）。</summary>
    public void ApplyTheme(string theme) => ThemeService.Apply(theme);

    /// <summary>把设置里的名字与通道开关同步给设备中枢并落盘。</summary>
    public void ApplySettings()
    {
        Hub.UpdateSettings(Settings);
        SettingsStore.Save(Settings);
        History?.ApplySettings();
        ApplyTheme(Settings.Theme);
        ApplyVisualSettings();
        SettingsApplied?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>应用强调色。</summary>
    public void ApplyVisualSettings() => AccentColorService.Apply(Settings.AccentColor);

    /// <summary>从托盘回到主窗口。</summary>
    public void ShowMainWindow() => _window?.RestoreFromTray();

    /// <summary>
    /// 第一次收进托盘时说明一次：否则用户会以为程序已经退出了。
    /// </summary>
    public void ShowTrayHintOnce()
    {
        if (Settings.TrayHintShown)
        {
            return;
        }

        Settings.TrayHintShown = true;
        SettingsStore.Save(Settings);
        _tray?.ShowBalloon(
            "MiHome 仍在运行",
            "右键托盘图标可以打开主界面、切换跨设备剪贴板或退出。");
    }

    /// <summary>打开托盘控制中心（328×568 浮层，分屏贴托盘图标）。</summary>
    public void ShowControlCenter()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ShowControlCenter);
            return;
        }

        _controlCenter ??= new ControlCenterWindow();
        if (_controlCenter.IsVisible)
        {
            _controlCenter.Hide();
            return;
        }

        _controlCenter.ShowNearTray();
    }

    /// <summary>托盘菜单：显示 / 隐藏主界面（按当前可见性决定）。</summary>
    private void ToggleMainWindow()
    {
        if (_window is null)
        {
            return;
        }

        if (_window.IsVisibleToUser)
        {
            _window.HideToTray();
        }
        else
        {
            _window.RestoreFromTray();
        }
    }

    /// <summary>托盘菜单：先把窗口叫出来，再切到指定导航页。</summary>
    private void ShowPage(string tag)
    {
        ShowMainWindow();
        SelectNav(tag);
    }

    /// <summary>托盘右键菜单：按当前登录态、剪贴板开关、定时规则数现算。</summary>
    private IReadOnlyList<TrayMenuEntry> BuildTrayMenu()
    {
        var visible = _window?.IsVisibleToUser == true;
        var entries = new List<TrayMenuEntry>
        {
            TrayMenuEntry.Action(visible ? "隐藏主界面" : "打开主界面", ToggleMainWindow),
            TrayMenuEntry.Action("控制中心", ShowControlCenter),
            TrayMenuEntry.Action("设备", () => ShowPage("devices")),
        };

        if (Settings.ShowScenesEntry)
        {
            entries.Add(TrayMenuEntry.Action("场景", () => ShowPage("scenes")));
        }

        entries.Add(TrayMenuEntry.Action("设置", OpenSettings));
        entries.Add(TrayMenuEntry.Separator);

        var clipboard = AppServices.Clipboard;
        entries.Add(TrayMenuEntry.Toggle(
            "跨设备剪贴板",
            clipboard.Confirmed.Enabled,
            () => _ = ToggleClipboardFromTrayAsync()));

        var rules = Settings.Schedules.Count(rule => rule.Enabled);
        entries.Add(TrayMenuEntry.Status(rules == 0
            ? "定时开关：未配置"
            : $"定时开关：{rules} 条规则（应用运行时生效）"));

        if (!Hub.HasCredentials)
        {
            entries.Add(TrayMenuEntry.Status("米家账号：未登录"));
        }

        entries.Add(TrayMenuEntry.Separator);
        entries.Add(TrayMenuEntry.Status(visible ? "后台运行：主界面已打开" : "后台运行：托盘常驻中"));
        entries.Add(TrayMenuEntry.Toggle("开机自启动", StartupRegistrar.IsEnabled(), ToggleAutoStartFromTray));
        entries.Add(TrayMenuEntry.Toggle("启动时最小化到托盘", Settings.StartMinimizedToTray, ToggleStartMinimizedFromTray));
        entries.Add(TrayMenuEntry.Toggle("关闭窗口时收进托盘", Settings.MinimizeToTray, ToggleCloseToTray));
        entries.Add(TrayMenuEntry.Toggle("最小化时收进托盘", Settings.MinimizeToTrayOnMinimize, ToggleMinimizeToTray));

        entries.Add(TrayMenuEntry.Separator);
        entries.Add(TrayMenuEntry.Action("退出", ExitApplication));
        return entries;
    }

    /// <summary>托盘里切开机自启动：写 HKCU Run，失败用气泡说明原因。</summary>
    private void ToggleAutoStartFromTray()
    {
        var enabled = !StartupRegistrar.IsEnabled();
        var applied = StartupRegistrar.Apply(enabled);
        Settings.AutoStart = applied && enabled;
        ApplySettings();
        _tray?.ShowBalloon(
            "开机自启动",
            applied
                ? enabled ? "已开启：登录 Windows 后自动在托盘后台运行" : "已关闭开机自启动"
                : "设置失败：注册表写入被拒绝",
            isError: !applied);
    }

    private void ToggleStartMinimizedFromTray()
    {
        Settings.StartMinimizedToTray = !Settings.StartMinimizedToTray;
        ApplySettings();
        _tray?.ShowBalloon(
            "启动时最小化到托盘",
            Settings.StartMinimizedToTray ? "已开启：下次启动直接后台运行" : "已关闭：下次启动显示主窗口");
    }

    private void ToggleCloseToTray()
    {
        Settings.MinimizeToTray = !Settings.MinimizeToTray;
        ApplySettings();
        _tray?.ShowBalloon(
            "关闭窗口",
            Settings.MinimizeToTray ? "关闭窗口后将收进托盘继续运行" : "关闭窗口将直接退出程序");
    }

    private void ToggleMinimizeToTray()
    {
        Settings.MinimizeToTrayOnMinimize = !Settings.MinimizeToTrayOnMinimize;
        ApplySettings();
        _tray?.ShowBalloon(
            "最小化窗口",
            Settings.MinimizeToTrayOnMinimize ? "最小化时会收进托盘" : "最小化时留在任务栏");
    }

    /// <summary>托盘里直接切剪贴板同步；结果用气泡反馈，失败不静默。</summary>
    private async Task ToggleClipboardFromTrayAsync()
    {
        try
        {
            var enabled = await AppServices.Clipboard.ToggleAsync();
            _tray?.ShowBalloon(
                "跨设备剪贴板",
                enabled ? "已开启：内容会在常用设备之间同步" : "已关闭",
                isError: false);
        }
        catch (Exception ex) when (ex is MiHome.Interconnect.InterconnectException or IOException or TimeoutException)
        {
            AppLog.Warn($"托盘切换跨设备剪贴板失败：{ex.Message}");
            _tray?.ShowBalloon("跨设备剪贴板", $"切换失败：{ex.Message}", isError: true);
        }
    }

    /// <summary>回到主窗口并打开设置页。</summary>
    public void OpenSettings()
    {
        ShowMainWindow();
        SelectNav("settings");
    }

    /// <summary>退出应用（托盘菜单、关窗直退、单实例让路都走这里）。</summary>
    public void ExitApplication()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        AppLog.Write("用户退出应用");

        // 先把窗口关掉：后面的收尾对用户不可见，不能让窗口挂在那里等
        _controlCenter?.Close();
        _controlCenter = null;

        if (_window is not null)
        {
            _window.AllowClose();
            _window.Close();
        }

        // 再摘图标：托盘线程有很短的收尾窗口，绝不阻塞退出
        _tray?.Dispose();
        _tray = null;

        Scheduler?.Stop();
        History?.Dispose();
        Automation?.Dispose();
        AppServices.TransferInbox.ArrivalPending -= OnTransferArrivalPending;

        try
        {
            // 会话释放内部已 ConfigureAwait(false)，放到线程池等一小会儿即可
            if (!Task.Run(AppServices.ShutdownAsync).Wait(ShutdownTimeout))
            {
                AppLog.Warn($"互联会话回收超过 {ShutdownTimeout.TotalSeconds:0} 秒未完成，先退出");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("回收互联服务失败", ex);
        }

        try
        {
            Hub?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            AppLog.Warn($"释放设备中枢失败：{ex.Message}");
        }

        AppLog.Write("互联服务与设备中枢已回收，退出中");
        Shutdown();
    }

    /// <summary>连接互联会话；宿主不可用时保持未连接，失败只记日志不阻断界面。</summary>
    private static async Task StartInterconnectAsync()
    {
        try
        {
            await AppServices.StartAsync();
            AppLog.Write($"互联服务已启动（{AppServices.Interconnect.Backend}）：{AppServices.Interconnect.StatusText}");
        }
        catch (Exception ex)
        {
            AppLog.Error("互联服务启动失败", ex);
        }
    }

    /// <summary>检查 GitHub Releases；启动时静默，手动检查时把失败原因也弹出来。</summary>
    public async Task CheckForUpdatesAsync(bool interactive)
    {
        var result = await UpdateService.CheckAsync();

        if (result.Error is { Length: > 0 } error)
        {
            if (interactive)
            {
                Notify($"检查更新失败：{error}", error: true);
            }

            return;
        }

        if (!result.HasUpdate)
        {
            if (interactive)
            {
                Notify($"已是最新版本（{result.CurrentVersion}）");
            }

            return;
        }

        var notes = result.Notes is { Length: > 0 } ? $"\n\n{result.Notes}" : string.Empty;
        var open = await DialogService.ConfirmAsync(
            $"发现新版本 {result.LatestVersion}",
            $"当前版本 {result.CurrentVersion}，可以下载新版本。{notes}",
            "打开下载页",
            "稍后");

        if (open)
        {
            UpdateService.OpenReleasePage(result.ReleaseUrl);
        }
    }

    /// <summary>在窗口底部弹一条提示；退出过程中窗口已销毁，直接丢弃。</summary>
    public void Notify(string message, bool error = false)
    {
        if (_exiting)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => Notify(message, error));
            return;
        }

        _window?.ShowNotification(message, error);
    }

    /// <summary>收到设备主动上报的事件 / 故障：写日志并推送一条系统通知。</summary>
    private void OnDeviceEventRaised(object? sender, DeviceEventNotice notice)
    {
        AppLog.Write($"设备事件：{notice.DeviceName} — {notice.Title}：{notice.Body}");
        Ui.TryEnqueue(() => AppServices.Notifications.ShowDeviceEvent(notice.Title, notice.Body));
    }

    /// <summary>收到手机 / 平板发来的接收请求：不管当前停在哪个页面，都弹一次接受 / 拒绝对话框。</summary>
    private void OnTransferArrivalPending(PendingTransfer pending) => _ = ShowTransferDialogAsync();

    private async Task ShowTransferDialogAsync()
    {
        if (_transferDialogOpen)
        {
            return;
        }

        // 托盘常驻时窗口是隐藏的：先把主窗口恢复到前台，再弹确认框
        if (_window is { IsVisible: false })
        {
            _window.RestoreFromTray();
        }

        _transferDialogOpen = true;
        try
        {
            var inbox = AppServices.TransferInbox;
            var result = DialogService.Show(
                "收到文件传输请求",
                inbox.IncomingText,
                "接受",
                "拒绝",
                "稍后");

            if (result == DialogOutcome.None ||
                (result != DialogOutcome.Primary && result != DialogOutcome.Secondary))
            {
                return;
            }

            var accept = result == DialogOutcome.Primary;
            if (!accept)
            {
                await inbox.RespondAsync(accept: false);
                return;
            }

            if (!await inbox.RespondAsync(accept: true))
            {
                Notify($"接受传输失败：{inbox.StatusMessage}", error: true);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("弹出接收确认对话框失败", ex);
        }
        finally
        {
            _transferDialogOpen = false;
        }
    }

    /// <summary>重新注册剪贴板同步开关的全局热键（启动与设置变更时调用）。</summary>
    public void ApplyClipboardHotkey()
    {
        var ok = AppServices.ClipboardHotkeys.Apply(
            AppServices.Settings.ClipboardToggleShortcut,
            ToggleClipboardFromHotkey);
        if (ok)
        {
            AppLog.Write($"剪贴板热键：{AppServices.ClipboardHotkeys.StatusText}");
        }
        else
        {
            AppLog.Warn($"剪贴板热键未注册：{AppServices.ClipboardHotkeys.StatusText}");
        }
    }

    private void ToggleClipboardFromHotkey() => _ = ToggleClipboardAsync();

    /// <summary>热键动作：走与界面开关同一条服务链路，结果用底部提示回显。</summary>
    private async Task ToggleClipboardAsync()
    {
        var matched = await AppServices.Clipboard.ToggleAsync();
        Notify(AppServices.Clipboard.StatusText, error: !matched);
    }

    /// <summary>退出登录：清掉本机凭据、让设备页按空账号重读，再弹扫码对话框。</summary>
    public void SignOut()
    {
        Hub.Logout();
        AuthChanged?.Invoke(this, EventArgs.Empty);
        _window?.RefreshAfterAuthChanged();
        ShowLogin();
    }

    /// <summary>弹出扫码登录窗口；已经有一个在显示时不再叠第二层。</summary>
    /// <param name="skipToInterconnect">关掉窗口（暂不登录）后是否落到设备互联概览，只有启动时的门控这么做。</param>
    public void ShowLogin(bool skipToInterconnect = false)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => ShowLogin(skipToInterconnect));
            return;
        }

        if (_window is null)
        {
            return;
        }

        var dialog = new LoginWindow();
        if (_window.IsVisible)
        {
            dialog.Owner = _window;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        dialog.ShowDialog();

        if (!dialog.LoggedIn && skipToInterconnect)
        {
            SelectNav("ihome");
        }
    }

    /// <summary>扫码登录成功后按新凭据重读设备目录。</summary>
    public void OnLoggedIn()
    {
        AppLog.Write("米家账号登录成功");
        _ = RefreshProfileAsync();
        AuthChanged?.Invoke(this, EventArgs.Empty);
        _window?.RefreshAfterAuthChanged();
    }

    /// <summary>后台拉一次账号头像（命中本地缓存就不联网）。</summary>
    private async Task RefreshProfileAsync()
    {
        try
        {
            await Hub.RefreshProfileAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLog.Error("加载账号头像失败", ex);
        }
    }

    /// <summary>小爱语音：选音箱 + 指令 / 朗读，结果弹回底部提示。</summary>
    public void ShowVoiceDialog()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ShowVoiceDialog);
            return;
        }

        var hub = Hub;
        if (!hub.HasCredentials)
        {
            Notify("小爱语音需要先登录米家账号", error: true);
            return;
        }

        var speakers = hub.Speakers.Where(speaker => speaker.IsOnline != false).ToList();
        if (speakers.Count == 0)
        {
            Notify(hub.Speakers.Count == 0
                ? "没有找到小爱音箱：需要账号里有一台音箱设备"
                : "小爱音箱都不在线，请先通电并联网后再试", error: true);
            return;
        }

        var speakerBox = new ComboBox
        {
            ItemsSource = speakers,
            DisplayMemberPath = "Name",
            SelectedIndex = 0,
        };

        var input = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 76,
            VerticalContentAlignment = VerticalAlignment.Top,
        };

        var modeBox = new ComboBox { SelectedIndex = 0 };
        modeBox.Items.Add("执行指令");
        modeBox.Items.Add("朗读文本");

        var quiet = new CheckBox
        {
            Content = "静默执行（不语音播报）",
            IsChecked = true,
            Margin = new Thickness(0, 4, 0, 0),
        };
        quiet.SetResourceReference(FrameworkElement.StyleProperty, "SwitchStyle");

        modeBox.SelectionChanged += (_, _) =>
            quiet.Visibility = modeBox.SelectedIndex == 1 ? Visibility.Collapsed : Visibility.Visible;

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "小爱音箱", Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(speakerBox);
        panel.Children.Add(new TextBlock { Text = "内容", Margin = new Thickness(0, 12, 0, 6) });
        panel.Children.Add(input);
        panel.Children.Add(new TextBlock { Text = "方式", Margin = new Thickness(0, 12, 0, 6) });
        panel.Children.Add(modeBox);
        panel.Children.Add(quiet);

        if (DialogService.Show("小爱语音", null, "发送", null, "取消", panel, 460) != DialogOutcome.Primary)
        {
            return;
        }

        var prompt = input.Text.Trim();
        if (prompt.Length == 0)
        {
            Notify("内容不能为空", error: true);
            return;
        }

        if (speakerBox.SelectedItem is not MiHome.Cloud.Models.DeviceInfo speaker || speaker.Did is null)
        {
            Notify("请选择一台小爱音箱", error: true);
            return;
        }

        _ = ExecuteVoiceAsync(speaker, prompt, modeBox.SelectedIndex == 1, quiet.IsChecked == true);
    }

    private async Task ExecuteVoiceAsync(MiHome.Cloud.Models.DeviceInfo speaker, string prompt, bool read, bool quiet)
    {
        try
        {
            if (read)
            {
                await Hub.SpeakerPlayAsync(speaker.Did!, prompt);
                Notify($"已让「{speaker.Name}」朗读：{prompt}");
            }
            else
            {
                await Hub.RunSpeakerCommandAsync(speaker.Did!, prompt, quiet);
                Notify($"已发送给「{speaker.Name}」：{prompt}");
            }
        }
        catch (Exception ex)
        {
            Notify($"小爱音箱执行失败：{ex.Message}", error: true);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // 后台通道异常不应该让整个窗口消失：记日志、弹提示，继续跑
        e.Handled = true;

        if (Interlocked.Exchange(ref _handlingUnhandled, 1) == 1)
        {
            return;
        }

        try
        {
            AppLog.Error("未处理异常", e.Exception);
            if (!_exiting)
            {
                Notify($"后台任务出错：{e.Exception.Message}", error: true);
            }
        }
        catch (Exception handlerFailure)
        {
            AppLog.Error("未处理异常处理器自身失败", handlerFailure);
        }
        finally
        {
            Volatile.Write(ref _handlingUnhandled, 0);
        }
    }
}
