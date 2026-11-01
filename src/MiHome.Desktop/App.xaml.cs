using MiHome.Desktop.Services;
using MiHome.Desktop.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop;

/// <summary>应用入口：持有全局设置、设备中枢与定时服务。</summary>
public partial class App : Application
{
    private MainWindow? _window;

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

    /// <summary>主壳里的导航 Frame（设备详情页跳转用）。</summary>
    public Frame? ShellFrame { get; set; }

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

        ApplyTheme(Settings.Theme);
        _window.Activate();
        AppLog.Write("主窗口已激活");

        // 有凭据就直接进主界面，让设备页自己去校验 token；没有就走扫码
        var startPage = Hub.HasCredentials ? typeof(ShellPage) : typeof(LoginPage);
        _window.RootFrameHost.Navigate(startPage);
        AppLog.Write($"已导航到 {startPage.Name}");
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
