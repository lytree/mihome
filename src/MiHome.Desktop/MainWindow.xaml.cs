using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace MiHome.Desktop;

/// <summary>主窗口：只负责承载根 Frame 与全局提示条。</summary>
public sealed partial class MainWindow : Window
{
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(6) };

    /// <summary>创建窗口。</summary>
    public MainWindow()
    {
        InitializeComponent();

        Title = "米家桌面控制台";

        var settings = App.Current.Settings;
        AppWindow.Resize(new SizeInt32(
            (int)Math.Clamp(settings.WindowWidth, 900, 3840),
            (int)Math.Clamp(settings.WindowHeight, 620, 2160)));

        AppWindow.Closing += (_, _) =>
        {
            settings.WindowWidth = AppWindow.Size.Width;
            settings.WindowHeight = AppWindow.Size.Height;
            Services.SettingsStore.Save(settings);
        };

        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBar.IsOpen = false;
        };
    }

    /// <summary>根导航 Frame（App 启动时用它决定先进登录页还是主界面）。</summary>
    public Frame RootFrameHost => RootFrame;

    /// <summary>弹一条提示。</summary>
    public void ShowNotification(string message, bool error)
    {
        ToastBar.Title = error ? "出错了" : "提示";
        ToastBar.Message = message;
        ToastBar.Severity = error ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
        ToastBar.IsOpen = true;

        _toastTimer.Stop();
        _toastTimer.Start();
    }
}
