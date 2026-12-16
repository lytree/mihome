using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using MiHome.Desktop.Services;
using MiHome.Desktop.Views;

namespace MiHome.Desktop;

/// <summary>
/// 主窗口外壳：持有 AwAUI <see cref="Window"/>（无边框），内容由 <see cref="MainShell"/> 绘制
/// （48 高顶栏 + 96 宽图标导航栏 + 内容区 + 提示条 + 账号浮层）。
/// </summary>
/// <remarks>
/// 2026-12-16 起界面栈是 AwAUI（由 WPF 整体替换）。AwAUI 的 <see cref="Window"/> 是密封类型，
/// 这里用组合包装：窗口操作（拖动 / 最大化 / 收托盘 / 关闭）暴露成方法给主壳与 App 调用。
/// 关闭窗口默认收进托盘（托盘不可用时不能拦，否则用户没有入口把窗口叫回来）。
/// </remarks>
public sealed class MainWindow
{
    private readonly MainShell _shell;
    private bool _allowClose;

    /// <summary>创建主窗口。</summary>
    public MainWindow()
    {
        var settings = App.Current.Settings;
        InnerWindow = new Window(new WindowOptions
        {
            Title = "小米互联",
            Size = new Size(1160, 756),
            MinWidth = 900,
            MinHeight = 620,
            Resizable = true,
            Decorations = WindowDecorations.None,
            StartupLocation = WindowStartupLocation.Manual,
            ShowInTaskbar = true,
            AppId = "com.xiaomi.mihome.desktop",
        });
        MiHome.Desktop.Services.WindowPlacement.Center(
            InnerWindow,
            Math.Clamp(settings.WindowWidth, 900, 3840),
            Math.Clamp(settings.WindowHeight, 620, 2160));

        _shell = new MainShell();
        InnerWindow.Content = _shell;

        InnerWindow.ClosingRequested += OnClosingRequested;
        InnerWindow.Activated += OnActivated;
        InnerWindow.StateChanged += OnStateChanged;
    }

    /// <summary>底层 AwAUI 窗口（交给生命周期管理器显示）。</summary>
    public Window InnerWindow { get; }

    /// <summary>当前停在哪一页。</summary>
    public string CurrentTag => _shell.CurrentTag;

    /// <summary>窗口句柄（文件选择器 / WinRT 交互用）。</summary>
    public nint Handle => InnerWindow.TryGetPlatformHandle()?.Handle ?? 0;

    /// <summary>窗口是否真的显示在屏幕上（收进托盘时为 false）。</summary>
    public bool IsVisible => InnerWindow.IsVisible;

    /// <summary>窗口是否真的显示在屏幕上（收进托盘时为 false）。</summary>
    public bool IsVisibleToUser => InnerWindow.IsVisible && InnerWindow.WindowState != WindowState.Minimized;

    /// <summary>窗口第一次显示完成。</summary>
    public event Action<Window>? Opened
    {
        add => InnerWindow.Opened += value;
        remove => InnerWindow.Opened -= value;
    }

    /// <summary>按导航 Tag 切换页面（托盘菜单、页内快捷入口共用）。</summary>
    public void Navigate(string tag) => _shell.Navigate(tag);

    /// <summary>弹一条底部提示（窗口被收进托盘时不弹）。</summary>
    public void ShowNotification(string message, bool error)
    {
        if (!InnerWindow.IsVisible)
        {
            return;
        }

        _shell.ShowToast(message, error);
    }

    /// <summary>收进托盘（不退出进程）。</summary>
    public void HideToTray()
    {
        SaveWindowSize();
        InnerWindow.Hide();
    }

    /// <summary>从托盘恢复并把窗口叫到前台。</summary>
    public void RestoreFromTray()
    {
        if (InnerWindow.WindowState == WindowState.Minimized)
        {
            InnerWindow.WindowState = WindowState.Normal;
        }

        InnerWindow.BringToFront();
        InnerWindow.Topmost = true;
        InnerWindow.Topmost = false;
    }

    /// <summary>允许真正关闭窗口（退出流程走这里，否则会先收进托盘）。</summary>
    public void AllowClose() => _allowClose = true;

    /// <summary>关闭窗口（调用前要么 AllowClose，要么已进入退出流程）。</summary>
    public void Close() => InnerWindow.Close();

    /// <summary>顶栏最小化按钮。</summary>
    public void MinimizeFromTitleBar()
    {
        if (App.Current.Settings.MinimizeToTrayOnMinimize && App.Current.Tray?.IsAvailable == true)
        {
            HideToTray();
            App.Current.ShowTrayHintOnce();
            return;
        }

        InnerWindow.Minimize();
    }

    /// <summary>顶栏最大化 / 还原按钮。</summary>
    public void ToggleMaximize() => InnerWindow.ToggleMaximize();

    /// <summary>顶栏关闭按钮。</summary>
    public void CloseFromTitleBar()
    {
        if (!_allowClose && TryHideToTray())
        {
            return;
        }

        App.Current.ExitApplication();
    }

    private void OnActivated(Window window)
    {
        // 从官方登录窗 / 别的应用切回来时重新给满账号重试次数
        _shell.OnWindowActivated();
    }

    private void OnStateChanged(Window window)
    {
        if (window.WindowState == WindowState.Normal)
        {
            SaveWindowSize();
        }
    }

    private void OnClosingRequested(WindowClosingEventArgs args)
    {
        if (_allowClose)
        {
            SaveWindowSize();
            _shell.DetachCurrentPage();
            return;
        }

        if (TryHideToTray())
        {
            args.Cancel = true;
            return;
        }

        // 走退出流程：先取消这次关闭，再排到下一轮由 ExitApplication 统一关闭
        args.Cancel = true;
        App.Current.Ui.Post(() => App.Current.ExitApplication());
    }

    private bool TryHideToTray()
    {
        var settings = App.Current.Settings;
        if (!settings.MinimizeToTray || App.Current.Tray?.IsAvailable != true)
        {
            return false;
        }

        SaveWindowSize();
        SettingsStore.Save(settings);
        InnerWindow.Hide();
        App.Current.ShowTrayHintOnce();
        return true;
    }

    private void SaveWindowSize()
    {
        if (InnerWindow.WindowState != WindowState.Normal)
        {
            return;
        }

        var size = InnerWindow.ClientSize;
        var settings = App.Current.Settings;
        if (size.Width >= 900 && size.Height >= 620)
        {
            settings.WindowWidth = (int)Math.Round(size.Width);
            settings.WindowHeight = (int)Math.Round(size.Height);
        }
    }
}
