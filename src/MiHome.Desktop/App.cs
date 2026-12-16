using AwAUI.Platform;
using AwAUI.UI;
using MiHome.Desktop.Services;
using MiHome.Desktop.Views;

namespace MiHome.Desktop;

/// <summary>应用入口：持有全局设置、互联组合根与托盘。</summary>
/// <remarks>
/// 界面栈是 AwAUI（2026-12-16 由 WPF 整体替换），启动顺序：
/// 提权子命令 → 提权重启 → 单实例 → 设置 → 主窗口 → 托盘 / 热键 → 导航。
/// 桌面端只承载设备互联；米家设备控制已移出为可独立构建的 SDK（<c>MiHome.Core</c>），不参与启动。
/// 窗口收进托盘时进程继续跑，所以生命周期 ShutdownMode 是 OnExplicitShutdown。
/// </remarks>
public sealed class App : Application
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
    public App(PlatformBackend platform, AppSettings settings)
    {
        Platform = platform;
        Settings = settings;
        Ui = new UiDispatcher(platform.Dispatcher);

        AppLog.Write("App 构造开始");

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            AppLog.Error("域级未处理异常", e.ExceptionObject as Exception ?? new Exception("未知异常"));
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Warn($"未观察的任务异常：{e.Exception.GetBaseException().Message}");
            e.SetObserved();
        };

        // 日志活到进程真正结束：关闭窗口时的异常也要能落盘。
        // 同时兜底结束本进程拉起过的原生宿主（MiPcContinuity 是全局单实例，
        // 异常退出没走到 DisposeAsync 时会占住槽位，让下一次连接报 NATIVE_HOST_BUSY）。
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            KillOwnedNativeHosts();
            AppLog.Flush();
        };
    }

    /// <summary>当前应用实例。</summary>
    public static new App Current => (App)Application.Current;

    /// <summary>平台后端（剪贴板、显示器、文件选择器等系统服务）。</summary>
    public PlatformBackend Platform { get; }

    /// <summary>应用设置。</summary>
    public AppSettings Settings { get; }

    /// <summary>应用内通知中心（互传 / 设备上下线的推送记录）。</summary>
    public NotificationCenter NotificationCenter { get; private set; } = null!;

    /// <summary>主窗口。</summary>
    public MainWindow Window => _window ?? throw new InvalidOperationException("窗口尚未创建");

    /// <summary>主窗口（可能还没创建）。</summary>
    public MainWindow? WindowOrNull => _window;

    /// <summary>系统托盘（初始化失败时为 <c>null</c>）。</summary>
    public TrayIconService? Tray => _tray;

    /// <summary>UI 线程调度（服务层与 ViewModel 用）。</summary>
    public UiDispatcher Ui { get; }

    /// <summary>设置被修改并落盘后触发（导航入口、强调色等跟着刷新）。</summary>
    public event EventHandler? SettingsApplied;

    /// <summary>主窗口句柄（文件选择器 / WinRT 交互用）。</summary>
    public nint WindowHandle => _window?.Handle ?? 0;

    /// <summary>按导航 Tag 切换页面（互联页内的快捷入口与托盘菜单共用）。</summary>
    public void SelectNav(string tag) => _window?.Navigate(tag);

    /// <inheritdoc />
    public override void Initialize()
    {
        AppLog.Write("App.Initialize 开始");
        AppLog.Write($"运行日志目录：{AppLog.LogDirectory}");

        // 服务层与 ViewModel 依赖 await 续体回到 UI 线程
        SynchronizationContext.SetSynchronizationContext(new UiSynchronizationContext(Ui));

        // 通知中心必须先于主窗口创建：主窗口构造里就订阅了它的 Changed
        NotificationCenter = new NotificationCenter(Ui);

        // 互联域的组合根：必须在任何互联页面创建之前初始化
        AppServices.Initialize(Settings, Ui, NotificationCenter, Platform.Notifications);
        AppServices.TransferInbox.ArrivalPending += OnTransferArrivalPending;
        _ = StartInterconnectAsync();
    }

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (Lifetime is not DesktopApplicationLifetime desktop)
        {
            return;
        }

        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        _window = new MainWindow();
        _window.Opened += _ => OnMainWindowOpened();
        desktop.MainWindow = _window.InnerWindow;
    }

    /// <inheritdoc />
    public override void OnExit(int exitCode)
    {
        AppLog.Flush();
        base.OnExit(exitCode);
    }

    /// <summary>结束本进程拉起过的 HC 原生宿主；异常（未初始化 / 非 Windows）不影响退出。</summary>
    private static void KillOwnedNativeHosts()
    {
        try
        {
            MiHome.Interconnect.Hosting.NativeInterconnectHost.KillOwnedHosts();
        }
        catch
        {
            // 退出路径上任何异常都不上抛。
        }
    }

    private void OnMainWindowOpened()
    {
        if (_window is null)
        {
            return;
        }

        AppLog.Write("主窗口已激活");

        // 托盘跑在自己的 STA 线程上；菜单项与动作都回投到 UI 线程。
        // 左键单击弹 / 收控制中心浮层，双击打开主界面，右键仍是菜单
        _tray = new TrayIconService(
            menuBuilder: BuildTrayMenu,
            openControlCenter: ShowControlCenter,
            openMain: ShowMainWindow,
            showMenu: ShowTrayMenu,
            uiDispatcher: Ui);
        AppLog.Write($"托盘可用={_tray.IsAvailable}");
        AppServices.Notifications.Fallback = (title, body, isError) => _tray?.ShowBalloon(title, body, isError);

        ApplyClipboardHotkey();

        _window.Navigate("ihome");
        AppLog.Write("已导航到主壳");

        if (Settings.StartMinimizedToTray && _tray?.IsAvailable == true)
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

    /// <summary>切换主题（<c>system</c> / <c>light</c> / <c>dark</c>）。</summary>
    public void ApplyTheme(string theme) => ThemeService.Apply(theme);

    /// <summary>把设置落盘并刷新主题 / 强调色。</summary>
    public void ApplySettings()
    {
        SettingsStore.Save(Settings);
        ApplyTheme(Settings.Theme);
        ApplyVisualSettings();
        SettingsApplied?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>应用强调色。</summary>
    public void ApplyVisualSettings() => AccentColorService.Apply(Settings.AccentColor);

    /// <summary>
    /// 从托盘回到主窗口：双击托盘图标或菜单里的「打开主界面」。
    /// 控制中心浮层若还开着先收起——双击的第二次按下会因「点的是托盘」跳过失焦收起，
    /// 不主动收的话浮层会一直留在主界面上面。
    /// </summary>
    public void ShowMainWindow()
    {
        _controlCenter?.Hide();
        _window?.RestoreFromTray();
    }

    /// <summary>
    /// 主窗口页内导航（概览卡片、设备行等页内入口共用）：直接切主窗口左侧导航。
    /// </summary>
    public static void NavigateMain(string tag)
    {
        if (Current is not App app)
        {
            return;
        }

        app.Ui.TryEnqueue(() => app._window?.Navigate(tag));
    }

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
            "单击托盘图标打开控制中心，双击回到主界面，右键可以设置或退出。");
    }

    /// <summary>托盘单击 / 标题栏按钮：弹出或收起 328×568 的控制中心浮层（分屏贴托盘图标）。</summary>
    public void ShowControlCenter()
    {
        if (!Ui.HasThreadAccess)
        {
            Ui.TryEnqueue(ShowControlCenter);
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

    /// <summary>托盘右键菜单：自绘浮层（官方 TrayPopupWindow 形态），按屏幕光标坐标贴边弹出。</summary>
    private static void ShowTrayMenu(IReadOnlyList<TrayMenuEntry> entries, int x, int y)
        => TrayMenuWindow.ShowMenu(entries, x, y);

    /// <summary>托盘右键菜单：与官方 <c>TrayPopupWindow</c> 相同的三项（打开主界面 / 设置 / 退出）。</summary>
    private IReadOnlyList<TrayMenuEntry> BuildTrayMenu() => new[]
    {
        TrayMenuEntry.Action("打开主界面", ShowMainWindow),
        TrayMenuEntry.Action("设置", OpenSettings),
        TrayMenuEntry.Separator,
        TrayMenuEntry.Action("退出", ExitApplication),
    };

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

        AppLog.Write("互联服务已回收，退出中");
        Lifetime?.Shutdown();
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

        if (!Ui.HasThreadAccess)
        {
            Ui.TryEnqueue(() => Notify(message, error));
            return;
        }

        _window?.ShowNotification(message, error);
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
            var result = await DialogService.ShowAsync(
                "收到文件传输请求",
                inbox.IncomingText,
                "接受",
                "拒绝",
                "稍后");

            if (result != DialogOutcome.Primary && result != DialogOutcome.Secondary)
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
}
