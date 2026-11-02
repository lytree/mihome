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
    private BoardWindow? _widgetWindow;
    private BoardWindow? _quickWindow;
    private bool _boardEnabledApplied;

    /// <summary>创建应用。</summary>
    public App()
    {
        AppLog.Write("App 构造开始");
        InitializeComponent();
        AppLog.Write("App XAML 已加载");

        UnhandledException += (_, e) =>
        {
            // 后台通道异常不应该让整个窗口消失：记日志、弹提示，继续跑
            AppLog.Error("未处理异常", e.Exception);
            e.Handled = true;
            Notify($"后台任务出错：{e.Exception.Message}", error: true);
        };
    }

    /// <summary>当前应用实例。</summary>
    public static new App Current => (App)Application.Current;

    /// <summary>应用设置。</summary>
    public AppSettings Settings { get; private set; } = new();

    /// <summary>设备中枢。</summary>
    public DeviceHub Hub { get; private set; } = null!;

    /// <summary>定时开关服务。</summary>
    public ScheduleService Scheduler { get; private set; } = null!;

    /// <summary>主窗口。</summary>
    public MainWindow Window => _window ?? throw new InvalidOperationException("窗口尚未创建");

    /// <summary>系统托盘（初始化失败时为 <c>null</c>）。</summary>
    public TrayIconService? Tray => _tray;

    /// <summary>设置被修改并落盘后触发（导航入口、缩放、强调色等跟着刷新）。</summary>
    public event EventHandler? SettingsApplied;

    /// <summary>主壳里的导航 Frame（设备详情页跳转用）。</summary>
    public Frame? ShellFrame { get; set; }

    /// <summary>登录页「暂不登录」进入时，主壳直接停在设备互联概览。</summary>
    public bool StartOnInterconnect { get; set; }

    /// <summary>主窗口句柄（文件选择器、投屏窗口嵌入等 WinRT / Win32 交互用）。</summary>
    public nint WindowHandle
        => _window is null ? 0 : WinRT.Interop.WindowNative.GetWindowHandle(_window);

    /// <summary>按导航 Tag 切换页面（互联页内的快捷入口与托盘菜单共用）。</summary>
    public void SelectNav(string tag)
    {
        if (ShellFrame?.Content is ShellPage shell)
        {
            shell.SelectPage(tag);
        }
    }

    /// <inheritdoc />
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        AppLog.Write("OnLaunched 开始");

        Settings = SettingsStore.Load();
        Hub = new DeviceHub(Settings);
        AppLog.Write($"设置已加载：数据目录 {SettingsStore.DataDirectory}，已有凭据={Hub.HasCredentials}");

        _window = new MainWindow();
        Scheduler = new ScheduleService(Hub, _window.DispatcherQueue);
        Scheduler.Notified += message => _window.DispatcherQueue.TryEnqueue(() => Notify(message));
        Scheduler.Start();

        // 互联域的组合根：必须在任何互联页面创建之前初始化
        AppServices.Initialize(Settings, _window.DispatcherQueue);
        _ = StartInterconnectAsync();

        ApplyTheme(Settings.Theme);
        ApplyVisualSettings();
        _window.Activate();
        AppLog.Write("主窗口已激活");

        _tray = new TrayIconService(
            ShowMainWindow,
            ToggleQuickPanel,
            ToggleWidget,
            OpenSettings,
            () => Settings.BoardEnabled,
            ExitApplication);

        // 有凭据就直接进主界面，让设备页自己去校验 token；没有就走扫码
        var startPage = Hub.HasCredentials ? typeof(ShellPage) : typeof(LoginPage);
        _window.RootFrameHost.Navigate(startPage);
        AppLog.Write($"已导航到 {startPage.Name}");

        if (Settings.BoardEnabled)
        {
            ShowBoard(widget: true);
            _boardEnabledApplied = true;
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
        ApplyTheme(Settings.Theme);
        ApplyVisualSettings();
        ApplyBoardSettings();
        SettingsApplied?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>应用界面缩放与强调色。</summary>
    public void ApplyVisualSettings()
    {
        _window?.SetUiScale(Settings.UiScale);
        AccentColorService.Apply(Settings.AccentColor);
    }

    /// <summary>显示或收起桌面挂件，并同步透明度 / 置顶。</summary>
    public void ApplyBoardSettings()
    {
        if (!Settings.BoardEnabled)
        {
            _widgetWindow?.HideWindow();
            _boardEnabledApplied = false;
            return;
        }

        // 只在「刚开启」时重新显示，避免拖透明度滑块时反复抢焦点
        if (!_boardEnabledApplied || _widgetWindow is null)
        {
            ShowBoard(widget: true);
            _boardEnabledApplied = true;
            return;
        }

        _widgetWindow.ApplySettings(Settings);
    }

    /// <summary>从托盘 / 挂件回到主窗口。</summary>
    public void ShowMainWindow()
    {
        _window?.RestoreFromTray();
    }

    /// <summary>托盘菜单：显示 / 隐藏桌面挂件。</summary>
    public void ToggleWidget()
    {
        Settings.BoardEnabled = !Settings.BoardEnabled;
        ApplySettings();
    }

    /// <summary>托盘菜单：回到主窗口并打开设置页。</summary>
    public void OpenSettings()
    {
        ShowMainWindow();

        if (ShellFrame?.Content is ShellPage shell)
        {
            shell.SelectPage("settings");
        }
    }

    /// <summary>托盘左键：快捷面板已打开就收起，否则在鼠标位置弹出。</summary>
    public void ToggleQuickPanel()
    {
        if (_quickWindow?.IsVisible == true)
        {
            _quickWindow.HideWindow();
            return;
        }

        ShowBoard(widget: false);
    }

    /// <summary>打开快捷面板或桌面挂件。</summary>
    public void ShowBoard(bool widget)
    {
        if (_window is null)
        {
            return;
        }

        var target = widget ? _widgetWindow : _quickWindow;
        if (target is null)
        {
            target = new BoardWindow(Hub, Settings, _window.DispatcherQueue, widget);
            if (widget)
            {
                _widgetWindow = target;
            }
            else
            {
                _quickWindow = target;
            }
        }

        target.ApplySettings(Settings);
        target.ShowWindow(atCursor: !widget);
    }

    /// <summary>退出应用：先摘托盘、回收互联服务，再允许主窗口真正关闭。</summary>
    public void ExitApplication()
    {
        AppLog.Write("用户退出应用");
        _tray?.Dispose();
        _tray = null;

        try
        {
            // 会话释放内部已 ConfigureAwait(false)，放到线程池等一小会儿即可，避免阻塞 UI 线程
            Task.Run(AppServices.ShutdownAsync).Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            AppLog.Error("回收互联服务失败", ex);
        }

        _widgetWindow?.Close();
        _quickWindow?.Close();
        _window?.AllowClose();
        _window?.Close();
        Exit();
    }

    /// <summary>连接互联会话；原生宿主不可用时按设置回退 Mock，失败只记日志不阻断界面。</summary>
    private static async Task StartInterconnectAsync()
    {
        try
        {
            await AppServices.StartAsync();
            AppLog.Write($"互联服务已启动：{AppServices.Session.StatusText}");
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

    /// <summary>在窗口底部弹一条提示。</summary>
    public void Notify(string message, bool error = false) => _window?.ShowNotification(message, error);

    /// <summary>退出登录并回到扫码页。</summary>
    public void SignOut()
    {
        Hub.Logout();
        ShellFrame = null;
        _window?.RootFrameHost.Navigate(typeof(LoginPage));
    }
}
