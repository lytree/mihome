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

    /// <summary>创建窗口。</summary>
    public MainWindow()
    {
        InitializeComponent();

        Title = "米家桌面控制台";
        CaptionBar.Title = Title;

        // 自绘标题栏的三枚按钮 → 窗口动作（关闭仍走 AppWindow.Closing 的收托盘逻辑）
        CaptionBar.MinimizeRequested += (_, _) => MinimizeWindow();
        CaptionBar.MaximizeRestoreRequested += (_, _) => ToggleMaximize();
        CaptionBar.CloseRequested += (_, _) => Close();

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
        };
        Closed += (_, _) =>
        {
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

            if (settings.MinimizeToTray && App.Current.Tray?.IsAvailable == true)
            {
                args.Cancel = true;
                AppWindow.Hide();

                // 第一次收进托盘时说明一次：否则用户以为程序已经退出了
                if (!settings.TrayHintShown)
                {
                    settings.TrayHintShown = true;
                    Services.SettingsStore.Save(settings);
                    App.Current.Tray?.ShowBalloon(
                        "MiHome 仍在运行",
                        "右键托盘图标可以打开主界面、切换跨设备剪贴板或退出。");
                }
            }
            else
            {
                // 不收托盘时也走统一退出流程：先结束自己拉起的 MiPcContinuity，再真正关窗
                args.Cancel = true;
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
        AppWindow.Show();
        Activate();
    }

    /// <summary>允许真正关闭窗口（托盘菜单的退出走这里）。</summary>
    public void AllowClose() => _allowClose = true;

    /// <summary>弹一条提示。</summary>
    public void ShowNotification(string message, bool error)
    {
        if (!AppWindow.IsVisible)
        {
            // 窗口在托盘里时不弹提示条，避免用户完全看不到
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
