using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace MiHome.Desktop;

/// <summary>主窗口：只负责承载根 Frame 与全局提示条。</summary>
public sealed partial class MainWindow : Window
{
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private bool _allowClose;

    /// <summary>创建窗口。</summary>
    public MainWindow()
    {
        InitializeComponent();

        Title = "米家桌面控制台";

        var settings = App.Current.Settings;
        AppWindow.Resize(new SizeInt32(
            (int)Math.Clamp(settings.WindowWidth, 900, 3840),
            (int)Math.Clamp(settings.WindowHeight, 620, 2160)));

        RootScale.ScaleFactor = Math.Clamp(settings.UiScale, 50, 200) / 100.0;

        AppWindow.Closing += (_, args) =>
        {
            settings.WindowWidth = AppWindow.Size.Width;
            settings.WindowHeight = AppWindow.Size.Height;
            Services.SettingsStore.Save(settings);

            // 关窗即收进托盘：托盘不可用时不能拦，否则用户没有入口把窗口叫回来
            if (!_allowClose && settings.MinimizeToTray && App.Current.Tray?.IsAvailable == true)
            {
                args.Cancel = true;
                AppWindow.Hide();
            }
        };

        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBar.IsOpen = false;
        };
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
