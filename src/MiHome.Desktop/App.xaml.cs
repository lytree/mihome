using MiHome.Desktop.Services;
using MiHome.Desktop.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop;

/// <summary>应用入口：持有全局设置、设备中枢与定时服务。</summary>
public partial class App : Application
{
    private MainWindow? _window;
    private TrayIconService? _tray;
    private LoginDialog? _loginDialog;
    private bool _transferDialogOpen;
    private bool _exiting;
    private int _handlingUnhandled;

    /// <summary>退出时等待互联服务回收的上限。</summary>
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(2);

    /// <summary>创建应用。</summary>
    public App()
    {
        AppLog.Write("App 构造开始");
        InitializeComponent();
        AppLog.Write("App XAML 已加载");

        UnhandledException += (_, e) =>
        {
            // 后台通道异常不应该让整个窗口消失：记日志、弹提示，继续跑
            e.Handled = true;

            // 处理器自己抛出的异常会被 XAML 重新派发回这个事件。上一版在退出时就是
            // 「弹提示 → 窗口已关闭、取 AppWindow 抛 NRE → 又回到这里」这样无限递归，
            // 最后连栈都打爆（0xC00000FD / combase.dll）。整段包在 try 里，
            // 再加上重入计数，任何一层失手都不会再滚成栈溢出。
            if (Interlocked.Exchange(ref _handlingUnhandled, 1) == 1)
            {
                return;
            }

            try
            {
                AppLog.Error("未处理异常", e.Exception);

                // 退出过程中窗口已经销毁，没有地方显示提示条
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
        };

        // 日志活到进程真正结束：Exit() 销毁 XAML 时的异常也要能落盘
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

    /// <summary>系统托盘（初始化失败时为 <c>null</c>）。</summary>
    public TrayIconService? Tray => _tray;

    /// <summary>设置被修改并落盘后触发（导航入口、强调色等跟着刷新）。</summary>
    public event EventHandler? SettingsApplied;

    /// <summary>米家登录态变化（扫码登录成功 / 退出登录）后触发，标题栏的登录指示跟着变。</summary>
    public event EventHandler? AuthChanged;

    /// <summary>主壳里的导航 Frame（设备详情页跳转用）。</summary>
    public Frame? ShellFrame { get; set; }

    /// <summary>
    /// 主窗口根 Frame 里承载的 <see cref="ShellPage"/>（导航切换 / 登录后刷新都用它）。
    /// <para>
    /// 注意：<see cref="ShellFrame"/> 是 ShellPage **内部**的导航 Frame，它的 <c>Content</c> 是当前页
    /// （DevicesPage 等）而不是 ShellPage——拿 ShellPage 必须走根 Frame，否则判断恒为 false。
    /// </para>
    /// </summary>
    private ShellPage? Shell => _window?.RootFrameHost?.Content as ShellPage;

    /// <summary>主窗口句柄（文件选择器等 WinRT / Win32 交互用）。</summary>
    public nint WindowHandle
        => _window is null ? 0 : WinRT.Interop.WindowNative.GetWindowHandle(_window);

    /// <summary>按导航 Tag 切换页面（互联页内的快捷入口与托盘菜单共用）。</summary>
    public void SelectNav(string tag)
    {
        if (Shell is { } shell)
        {
            shell.SelectPage(tag);
        }
    }

    /// <inheritdoc />
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        AppLog.Write("OnLaunched 开始");
        AppLog.Write($"运行日志目录：{AppLog.LogDirectory}");

        // 提权进程：由「运行环境」页通过 runas 拉起的第二份 MiHome，只做一件事就退出。
        // 必须放在单实例检查之前：它本来就该和主实例并存，
        // 走 SingleInstanceGuard 会被当成「已有实例」直接让路，前台拿不到任何结果。
        // ① 防火墙放行 / 清拦截 / 撤销放行（见 InterconnectFirewall）
        if (InterconnectFirewall.TryRunFromCommandLine(Environment.GetCommandLineArgs()) is { } firewallExitCode)
        {
            AppLog.Write($"提权防火墙操作结束（退出码 {firewallExitCode}）");
            Environment.Exit(firewallExitCode);
            return;
        }

        // ② 互联核心服务的启动 / 停止（见 ElevatedServiceRunner）
        if (ElevatedServiceRunner.TryRunFromCommandLine(Environment.GetCommandLineArgs()) is { } elevatedExitCode)
        {
            AppLog.Write($"提权服务操作结束（退出码 {elevatedExitCode}）");
            Environment.Exit(elevatedExitCode);
            return;
        }

        // 提权重启实例：上一份进程还握着单实例锁、剪贴板热键与宿主管道，等它让出来再继续。
        ElevatedRelaunch.WaitForPredecessor(Environment.GetCommandLineArgs());

        // 设置要在单实例检查之前读：默认提权开关决定这次启动是不是要换成管理员实例。
        Settings = SettingsStore.Load();

        // 默认以管理员权限运行：设置里开了、且当前不是管理员，就拉一份提权实例后退出自己
        // （见 ElevatedRelaunch：不用 manifest 的 requireAdministrator，避免拖拽被 UIPI 拦掉）。
        if (Settings.RunElevated && !ElevatedServiceRunner.IsElevated())
        {
            if (ElevatedRelaunch.TryStart(out _))
            {
                AppLog.Write("默认以管理员权限运行：已拉起管理员实例，本进程退出");
                Exit();
                return;
            }

            AppLog.Warn("默认提权没有生效（已取消 UAC 或拉起失败），本次按普通权限启动");
        }

        // 单实例：第二个实例抢不到剪贴板热键（1409），还会撞上原生宿主单实例，
        // 并让命名管道被前一个实例占着——之后它拉起的宿主永远握手不回来。直接让路。
        if (!SingleInstanceGuard.TryAcquire())
        {
            AppLog.Write("已有米家桌面端在运行：本次启动退出，并把已有窗口叫到前台");
            Exit();
            return;
        }

        Hub = new DeviceHub(Settings);
        AppLog.Write($"设置已加载：数据目录 {SettingsStore.DataDirectory}，已有凭据={Hub.HasCredentials}");

        _window = new MainWindow();
        NotificationCenter = new NotificationCenter(_window.DispatcherQueue);

        Scheduler = new ScheduleService(Hub, _window.DispatcherQueue);
        Scheduler.Notified += notice => _window.DispatcherQueue.TryEnqueue(() =>
        {
            Notify(notice.Body, notice.IsError);
            AppServices.Notifications.ShowSchedule(notice.Title, notice.Body);
        });
        Scheduler.Start();

        History = new HistorySampler(Hub, _window.DispatcherQueue);
        History.Start();

        Automation = new AutomationService(Hub, _window.DispatcherQueue);
        Automation.Notified += notice => _window.DispatcherQueue.TryEnqueue(() =>
        {
            Notify(notice.Body, notice.IsError);
            AppServices.Notifications.ShowAutomation(notice.Title, notice.Body);
        });
        Automation.Start();

        // 互联域的组合根：必须在任何互联页面创建之前初始化
        AppServices.Initialize(Settings, _window.DispatcherQueue, NotificationCenter);
        // 云 MQTT 的设备事件 / 故障告警：统一转成系统通知
        Hub.DeviceEventRaised += OnDeviceEventRaised;
        // 手机 / 平板发来的接收请求不依赖当前停在哪个页面：这里统一弹确认对话框
        AppServices.TransferInbox.ArrivalPending += OnTransferArrivalPending;
        _ = StartInterconnectAsync();

        // 已登录的话头像走本地缓存，命中就不发网络请求
        if (Hub.HasCredentials)
        {
            _ = RefreshProfileAsync();
        }

        ApplyTheme(Settings.Theme);
        ApplyVisualSettings();
        _window.Activate();
        AppLog.Write("主窗口已激活");

        // 托盘跑在自己的 STA 线程上；菜单项与动作都回投到窗口的 DispatcherQueue
        _tray = new TrayIconService(BuildTrayMenu, ShowMainWindow, _window.DispatcherQueue);
        AppLog.Write($"托盘可用={_tray.IsAvailable}");

        // 系统通知被管理员权限 / 通知设置拦住时，改用托盘气泡提示，提醒仍然落到桌面
        AppServices.Notifications.Fallback = (title, body, isError) => _tray?.ShowBalloon(title, body, isError);

        // 剪贴板同步开关的全局热键：启动时按设置注册；改快捷键时由设置页再调一次
        ApplyClipboardHotkey();

        // 先起主壳，再按需盖一层扫码对话框：米家账号是可选门，不登录也能用设备互联
        _window.RootFrameHost.Navigate(typeof(ShellPage));
        AppLog.Write("已导航到主壳");

        if (!Hub.HasCredentials)
        {
            ShowLoginWhenLoaded();
        }

        // 「启动时最小化到托盘」：界面已建好再藏起来；未登录时不生效，否则登录框会藏在托盘后面
        if (Settings.StartMinimizedToTray && _tray?.IsAvailable == true && Hub.HasCredentials)
        {
            _window.AppWindow.Hide();
            ShowTrayHintOnce();
            AppLog.Write("已按设置以托盘后台方式启动");
        }

        if (Settings.CheckUpdatesOnStartup)
        {
            _ = CheckForUpdatesAsync(interactive: false);
        }
    }

    /// <summary>切换主题（<c>system</c> / <c>light</c> / <c>dark</c>）。</summary>
    public void ApplyTheme(string theme)
    {
        if (_window?.Content is not FrameworkElement root)
        {
            return;
        }

        root.RequestedTheme = theme switch
        {
            "light" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
    }

    /// <summary>把设置里的名字与通道开关同步给设备中枢。</summary>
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
    public void ApplyVisualSettings()
    {
        AccentColorService.Apply(Settings.AccentColor);
    }

    /// <summary>从托盘 / 挂件回到主窗口。</summary>
    public void ShowMainWindow()
    {
        _window?.RestoreFromTray();
    }

    /// <summary>
    /// 第一次收进托盘时说明一次：否则用户会以为程序已经退出了。
    /// 关窗、最小化、启动即后台三处共用，只提示一次（记录在 <see cref="AppSettings.TrayHintShown"/>）。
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

    /// <summary>托盘菜单：显示 / 隐藏主界面（按当前可见性决定）。</summary>
    private void ToggleMainWindow()
    {
        if (_window is null)
        {
            return;
        }

        if (_window.AppWindow.IsVisible)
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
        var entries = new List<TrayMenuEntry>
        {
            TrayMenuEntry.Action(
                _window?.AppWindow.IsVisible == true ? "隐藏主界面" : "打开主界面",
                ToggleMainWindow),
            TrayMenuEntry.Action("设备", () => ShowPage("devices")),
        };

        if (Settings.ShowScenesEntry)
        {
            entries.Add(TrayMenuEntry.Action("场景", () => ShowPage("scenes")));
        }

        entries.Add(TrayMenuEntry.Action("设置", OpenSettings));
        entries.Add(TrayMenuEntry.Separator);

        // 跨设备剪贴板：勾选代表当前确实生效（未生效时不打勾，也不会写成已开启）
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

        // 后台运行：状态行 + 四个开关都在托盘里直接改，改完立即生效并落盘
        entries.Add(TrayMenuEntry.Separator);
        entries.Add(TrayMenuEntry.Status(_window?.AppWindow.IsVisible == true
            ? "后台运行：主界面已打开"
            : "后台运行：托盘常驻中"));
        entries.Add(TrayMenuEntry.Toggle(
            "开机自启动",
            StartupRegistrar.IsEnabled(),
            ToggleAutoStartFromTray));
        entries.Add(TrayMenuEntry.Toggle(
            "启动时最小化到托盘",
            Settings.StartMinimizedToTray,
            ToggleStartMinimizedFromTray));
        entries.Add(TrayMenuEntry.Toggle(
            "关闭窗口时收进托盘",
            Settings.MinimizeToTray,
            ToggleCloseToTray));
        entries.Add(TrayMenuEntry.Toggle(
            "最小化时收进托盘",
            Settings.MinimizeToTrayOnMinimize,
            ToggleMinimizeToTray));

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

    /// <summary>托盘里切「启动时最小化到托盘」。</summary>
    private void ToggleStartMinimizedFromTray()
    {
        Settings.StartMinimizedToTray = !Settings.StartMinimizedToTray;
        ApplySettings();
        _tray?.ShowBalloon(
            "启动时最小化到托盘",
            Settings.StartMinimizedToTray ? "已开启：下次启动直接后台运行" : "已关闭：下次启动显示主窗口");
    }

    /// <summary>托盘里切「关闭窗口时收进托盘」。</summary>
    private void ToggleCloseToTray()
    {
        Settings.MinimizeToTray = !Settings.MinimizeToTray;
        ApplySettings();
        _tray?.ShowBalloon(
            "关闭窗口",
            Settings.MinimizeToTray ? "关闭窗口后将收进托盘继续运行" : "关闭窗口将直接退出程序");
    }

    /// <summary>托盘里切「最小化时收进托盘」。</summary>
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

    /// <summary>托盘菜单：回到主窗口并打开设置页。</summary>
    public void OpenSettings()
    {
        ShowMainWindow();

        if (Shell is { } shell)
        {
            shell.SelectPage("settings");
        }
    }

    /// <summary>
    /// 退出应用（托盘菜单、关窗直退、单实例让路都走这里）。
    /// </summary>
    /// <remarks>
    /// 顺序有意为之：**先关窗口**（用户点完退出要立刻有反应）→ 摘托盘图标 → 停本机定时器 →
    /// 再等互联收尾。上一版把「摘图标」放在最前面，托盘线程若正卡在菜单上会把 UI 线程拖住 2 秒，
    /// 窗口在这 2 秒里既不动也不消失，用户会以为没点上、再点一次退出。
    /// 互联收尾最多等两秒，此时窗口已经关掉，对用户不可见。
    /// </remarks>
    public void ExitApplication()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        AppLog.Write("用户退出应用");

        // 先把窗口关掉：后面的收尾对用户不可见，不能让窗口挂在那里等
        _window?.AllowClose();
        _window?.Close();

        // 再摘图标：托盘线程有很短的收尾窗口，绝不阻塞退出（见 TrayIconService.Dispose）
        _tray?.Dispose();
        _tray = null;

        // 停掉本机定时器，避免退出过程中还在往云端写属性
        Scheduler?.Stop();
        History?.Dispose();
        Automation?.Dispose();
        AppServices.TransferInbox.ArrivalPending -= OnTransferArrivalPending;

        try
        {
            // 会话释放内部已 ConfigureAwait(false)，放到线程池等一小会儿即可，避免阻塞 UI 线程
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

        // 日志在 ProcessExit 里才关闭（见构造函数）：Exit() 期间出的异常也要能落盘
        AppLog.Write("互联服务与设备中枢已回收，退出中");
        Exit();
    }

    /// <summary>连接互联会话；原生宿主不可用时保持未连接，失败只记日志不阻断界面。</summary>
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

        if (_window?.Content?.XamlRoot is not { } xamlRoot)
        {
            return;
        }

        var notes = result.Notes is { Length: > 0 } ? $"\n\n{result.Notes}" : string.Empty;
        var dialog = new ContentDialog
        {
            Title = $"发现新版本 {result.LatestVersion}",
            Content = $"当前版本 {result.CurrentVersion}，可以下载新版本。{notes}",
            PrimaryButtonText = "打开下载页",
            CloseButtonText = "稍后",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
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

        _window?.ShowNotification(message, error);
    }

    /// <summary>收到设备主动上报的事件 / 故障：写日志并推送一条系统通知。</summary>
    private void OnDeviceEventRaised(object? sender, DeviceEventNotice notice)
    {
        AppLog.Write($"设备事件：{notice.DeviceName} — {notice.Title}：{notice.Body}");
        _window?.DispatcherQueue.TryEnqueue(
            () => AppServices.Notifications.ShowDeviceEvent(notice.Title, notice.Body));
    }

    /// <summary>收到手机 / 平板发来的接收请求：不管当前停在哪个页面，都弹一次接受 / 拒绝对话框。</summary>
    private void OnTransferArrivalPending(PendingTransfer pending) => _ = ShowTransferDialogAsync();

    private async Task ShowTransferDialogAsync()
    {
        if (_transferDialogOpen || _window?.Content?.XamlRoot is not { } xamlRoot)
        {
            return;
        }

        // 托盘常驻时窗口是隐藏的，隐藏窗口里的对话框用户看不到，手机 / 平板会一直等到超时。
        // 收到接收请求先把主窗口恢复到前台，再弹确认框。
        if (_window is { } window && !window.AppWindow.IsVisible)
        {
            window.RestoreFromTray();
        }

        _transferDialogOpen = true;
        try
        {
            var inbox = AppServices.TransferInbox;
            var dialog = new ContentDialog
            {
                Title = "收到文件传输请求",
                Content = inbox.IncomingText,
                PrimaryButtonText = "接受",
                SecondaryButtonText = "拒绝",
                CloseButtonText = "稍后",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = xamlRoot,
            };

            switch (await dialog.ShowAsync())
            {
                case ContentDialogResult.Primary:
                    if (!await inbox.RespondAsync(accept: true))
                    {
                        Notify($"接受传输失败：{inbox.StatusMessage}", error: true);
                    }

                    break;

                case ContentDialogResult.Secondary:
                    await inbox.RespondAsync(accept: false);
                    break;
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

    /// <summary>热键动作：走与界面开关同一条服务链路，结果用系统通知回显。</summary>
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

        if (Shell is { } shell)
        {
            shell.RefreshAfterAuthChanged();
        }

        ShowLogin();
    }

    /// <summary>弹出扫码登录对话框；已经有一个在显示时不再叠第二层。</summary>
    /// <param name="skipToInterconnect">关掉对话框（暂不登录）后是否落到设备互联概览，只有启动时的门控这么做。</param>
    public void ShowLogin(bool skipToInterconnect = false)
    {
        if (_loginDialog is not null || _window?.Content?.XamlRoot is not { } xamlRoot)
        {
            return;
        }

        var dialog = new LoginDialog { XamlRoot = xamlRoot };
        _loginDialog = dialog;

        dialog.Closed += (_, _) =>
        {
            _loginDialog = null;

            // 「暂不登录」：启动时直接停在设备互联概览；从设置 / 设备页主动打开的就不动当前页面
            if (!dialog.LoggedIn && skipToInterconnect)
            {
                SelectNav("ihome");
            }
        };

        _ = ShowLoginDialogAsync(dialog);
    }

    /// <summary>ShowAsync 失败时别把异常丢到未处理通道上。</summary>
    private async Task ShowLoginDialogAsync(LoginDialog dialog)
    {
        try
        {
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            _loginDialog = null;
            AppLog.Error("打开登录对话框失败", ex);
            Notify($"打开登录对话框失败：{ex.Message}", error: true);
        }
    }

    /// <summary>扫码登录成功后按新凭据重读设备目录。</summary>
    public void OnLoggedIn()
    {
        AppLog.Write("米家账号登录成功");
        _ = RefreshProfileAsync();
        AuthChanged?.Invoke(this, EventArgs.Empty);

        if (Shell is { } shell)
        {
            shell.RefreshAfterAuthChanged();
        }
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
            // 头像只是锦上添花，失败回退昵称首字
            AppLog.Error("加载账号头像失败", ex);
        }
    }

    /// <summary>等根 Frame 进到可视树（ContentDialog 需要 XamlRoot）再弹登录对话框。</summary>
    private void ShowLoginWhenLoaded()
    {
        var frame = _window!.RootFrameHost;
        if (frame.XamlRoot is not null)
        {
            ShowLogin(skipToInterconnect: true);
            return;
        }

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            frame.Loaded -= OnLoaded;
            ShowLogin(skipToInterconnect: true);
        }

        frame.Loaded += OnLoaded;
    }
}
