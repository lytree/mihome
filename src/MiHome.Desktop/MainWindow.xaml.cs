using MiHome.Desktop.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop;

/// <summary>主窗口：只负责承载根 Frame 与全局提示条。</summary>
public sealed partial class MainWindow : Window
{
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private Services.WindowChrome? _chrome;
    private bool _allowClose;
    private bool _hidingToTray;
    private bool _closed;

    /// <summary>创建窗口。</summary>
    public MainWindow()
    {
        InitializeComponent();

        Title = "米家桌面控制台";
        CaptionBar.Title = Title;

        // 自绘标题栏的三枚按钮 → 窗口动作（关闭走 RequestClose，与系统关闭共用收托盘逻辑）
        CaptionBar.MinimizeRequested += (_, _) => MinimizeWindow();
        CaptionBar.MaximizeRestoreRequested += (_, _) => ToggleMaximize();
        CaptionBar.CloseRequested += (_, _) => RequestClose();

        // 标题栏上的登录状态：显示归 CaptionBar，点进去做什么由窗口决定
        CaptionBar.LoginStatusRequested += (_, _) => OpenLoginOrAccount();
        CaptionBar.AccountSettingsRequested += (_, _) => App.Current.OpenSettings();
        CaptionBar.SignOutRequested += (_, _) => App.Current.SignOut();
        SyncLoginStatus();
        App.Current.AuthChanged += OnAuthChanged;
        App.Current.Hub.ProfileChanged += OnProfileChanged;

        // 自绘外框：吃掉系统标题栏与边框，非客户区声明给系统做拖动 / 吸附 / 改大小
        _chrome = Services.WindowChrome.Attach(this, CaptionBar, CaptionBar.ButtonZone);
        CaptionBar.Loaded += (_, _) => _chrome?.UpdateRegions();
        AppWindow.Changed += (_, _) =>
        {
            SyncWindowState();
            _chrome?.UpdateRegions();
            HideToTrayIfMinimized();
        };
        Closed += (_, _) =>
        {
            // 置位后再动事件与 XAML：关闭之后到达的提示条请求必须被直接丢弃
            _closed = true;
            App.Current.AuthChanged -= OnAuthChanged;
            App.Current.Hub.ProfileChanged -= OnProfileChanged;
            _chrome?.Detach();
            _chrome = null;
        };

        var settings = App.Current.Settings;

        // 默认居中打开：按保存的尺寸摆到显示器工作区正中间，而不是交给系统随手丢一个位置
        Services.WindowPlacement.Center(
            AppWindow,
            (int)Math.Clamp(settings.WindowWidth, 900, 3840),
            (int)Math.Clamp(settings.WindowHeight, 620, 2160));

        RootScale.ScaleFactor = Math.Clamp(settings.UiScale, 50, 200) / 100.0;

        AppWindow.Closing += (_, args) =>
        {
            // 最大化时记的是整块屏幕尺寸，下次居中打开会顶满工作区，所以只在普通状态下记
            if (Presenter?.State != OverlappedPresenterState.Maximized)
            {
                settings.WindowWidth = AppWindow.Size.Width;
                settings.WindowHeight = AppWindow.Size.Height;
            }

            Services.SettingsStore.Save(settings);

            // 关窗即收进托盘：托盘不可用时不能拦，否则用户没有入口把窗口叫回来
            if (_allowClose)
            {
                return;
            }

            args.Cancel = true;
            if (TryHideToTray())
            {
                return;
            }

            // 不能在 Closing 处理器里直接关窗：重入 Close() 会让系统把 Closing 再派发一遍，
            // 抛出的异常还会进到未处理通道里。排到下一轮消息循环再走统一退出流程。
            if (!DispatcherQueue.TryEnqueue(App.Current.ExitApplication))
            {
                // 队列已经不收活了（极少见）：退回直接执行，否则窗口关不掉
                App.Current.ExitApplication();
            }
        };

        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBar.IsOpen = false;
        };
    }

    private OverlappedPresenter? Presenter => AppWindow.Presenter as OverlappedPresenter;

    private void OnAuthChanged(object? sender, EventArgs e) => SyncLoginStatus();

    /// <summary>头像下载完成后刷新标题栏（可能来自后台线程，切回 UI）。</summary>
    private void OnProfileChanged(object? sender, EventArgs e) => AppServices.Post(SyncLoginStatus);

    /// <summary>按当前凭据刷新标题栏的登录状态（头像 / 昵称 / 提示）。</summary>
    private void SyncLoginStatus()
    {
        var hub = App.Current.Hub;
        var signedIn = hub.HasCredentials;

        string? hint = null;
        string? detail = null;
        if (signedIn)
        {
            // 用户信息面板里显示完整数字 userId，提示气泡里也只写这一份
            var userId = hub.Api.AuthData.UserId;
            hint = userId is { Length: > 0 }
                ? $"米家账号已登录（ID {userId}），点击打开账号面板"
                : "米家账号已登录，点击打开账号面板";
            detail = userId is { Length: > 0 } ? $"ID {userId}" : "小米账号";
        }

        CaptionBar.SetLoginStatus(signedIn, hint, hub.NickName, hub.AvatarPath);
        CaptionBar.SetAccountDetail(detail);
    }

    /// <summary>点标题栏登录状态：未登录去扫码，已登录跳到设置里的账号分区。</summary>
    private void OpenLoginOrAccount()
    {
        if (App.Current.Hub.HasCredentials)
        {
            App.Current.OpenSettings();
            return;
        }

        App.Current.ShowLogin();
    }

    private void MinimizeWindow() => Presenter?.Minimize();

    /// <summary>
    /// 标题栏关闭按钮：与系统关闭（Alt+F4 / 窗口菜单）走同一条逻辑。
    /// <para>
    /// 不直接调用 <see cref="Window.Close"/>：程序内关闭不保证经过 <c>AppWindow.Closing</c>，
    /// 绕过它就不会收进托盘，而是直接把窗口关掉。
    /// </para>
    /// </summary>
    private void RequestClose()
    {
        if (!_allowClose && TryHideToTray())
        {
            return;
        }

        App.Current.ExitApplication();
    }

    /// <summary>按设置收进托盘；托盘不可用或用户关掉了「关窗收托盘」时返回 <c>false</c>。</summary>
    private bool TryHideToTray()
    {
        var settings = App.Current.Settings;
        if (!settings.MinimizeToTray || App.Current.Tray?.IsAvailable != true)
        {
            return false;
        }

        HideToTray();
        App.Current.ShowTrayHintOnce();
        return true;
    }

    private void ToggleMaximize()
    {
        if (Presenter is not { } presenter)
        {
            return;
        }

        if (presenter.State == OverlappedPresenterState.Maximized)
        {
            presenter.Restore();
        }
        else
        {
            presenter.Maximize();
        }
    }

    /// <summary>最大化时外框贴合屏幕：去掉 1px 描边与圆角，按钮换成「还原」图标。</summary>
    private void SyncWindowState()
    {
        var maximized = Presenter?.State == OverlappedPresenterState.Maximized;
        CaptionBar.IsMaximized = maximized;
        WindowFrame.BorderThickness = new Thickness(maximized ? 0 : 1);
        WindowFrame.CornerRadius = new CornerRadius(maximized ? 0 : 8);
    }

    /// <summary>根导航 Frame（App 启动时用它决定先进登录页还是主界面）。</summary>
    public Frame RootFrameHost => RootFrame;

    /// <summary>按百分比设置界面缩放。</summary>
    public void SetUiScale(int percent)
    {
        RootScale.ScaleFactor = Math.Clamp(percent, 50, 200) / 100.0;
    }

    /// <summary>收进托盘（不退出进程）。</summary>
    public void HideToTray() => AppWindow.Hide();

    /// <summary>从托盘恢复主窗口。</summary>
    public void RestoreFromTray()
    {
        // 最小化后再收进托盘时窗口仍是 Minimized 状态，直接 Show 不会还原，先把状态收回来
        if (Presenter is { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        AppWindow.Show();
        Activate();
    }

    /// <summary>
    /// 最小化也收进托盘：设置开着且托盘可用时，点最小化按钮直接把窗口藏到托盘，
    /// 任务栏上不留一个"点开又消失"的窗口。
    /// </summary>
    private void HideToTrayIfMinimized()
    {
        if (_hidingToTray || Presenter?.State != OverlappedPresenterState.Minimized)
        {
            return;
        }

        var settings = App.Current.Settings;
        if (!settings.MinimizeToTrayOnMinimize || App.Current.Tray?.IsAvailable != true)
        {
            return;
        }

        _hidingToTray = true;
        try
        {
            AppWindow.Hide();
            App.Current.ShowTrayHintOnce();
        }
        finally
        {
            _hidingToTray = false;
        }
    }

    /// <summary>允许真正关闭窗口（托盘菜单的退出走这里）。</summary>
    public void AllowClose() => _allowClose = true;

    /// <summary>弹一条提示。</summary>
    public void ShowNotification(string message, bool error)
    {
        // 窗口关闭后 AppWindow 会变成 null。退出过程中最后一条提示仍可能走到这里，
        // 上一版直接取 AppWindow.IsVisible 会抛 NRE，并被未处理异常处理器接住，
        // 再弹一次、再抛一次……一直递归到栈溢出。这里必须容错。
        if (_closed || AppWindow is not { IsVisible: true })
        {
            // 窗口已经关掉或收进托盘：都不弹提示条，避免用户完全看不到
            return;
        }

        ToastBar.Title = error ? "出错了" : "提示";
        ToastBar.Message = message;
        ToastBar.Severity = error ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
        ToastBar.IsOpen = true;

        _toastTimer.Stop();
        _toastTimer.Start();
    }
}
