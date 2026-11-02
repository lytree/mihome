using System.Runtime.InteropServices;
using MiHome.HyperConnect.Services;
using MiHome.HyperConnect.ViewModels;
using MiHome.HyperConnect.Views;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;

namespace MiHome.HyperConnect;

public sealed partial class MainWindow : Microsoft.UI.Xaml.Window
{
    public MainWindow()
    {
        InitializeComponent();
        ViewModel = new ShellViewModel();

        AppServices.Dispatcher = DispatcherQueue;

        ApplyBackdrop();
        ConfigureWindow();
        ApplyThemePreference();

        // 首页作为启动页；赋值会触发 SelectionChanged，由它统一负责导航
        Nav.SelectedItem = FindNavItem("home");

        ShellRoot.ActualThemeChanged += (_, _) => ApplyTitleBarTheme();
        ShellRoot.SizeChanged += OnShellSizeChanged;
        Activated += OnFirstActivated;
    }

    public ShellViewModel ViewModel { get; }

    /// <summary>按本地设置应用浅色 / 深色 / 跟随系统（设置页切换主题时也会调用）。</summary>
    public void ApplyThemePreference()
    {
        ShellRoot.RequestedTheme = AppServices.Settings.ThemeMode switch
        {
            "light" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };

        ApplyTitleBarTheme();
    }

    /// <summary>窄窗口自动收起导航面板，给内容让出宽度。</summary>
    private void OnShellSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 860;
        if (Nav.IsPaneOpen == !compact && Nav.IsPaneToggleButtonVisible == compact)
        {
            return;
        }

        Nav.IsPaneOpen = !compact;
        Nav.IsPaneToggleButtonVisible = compact;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    /// <summary>
    /// Mica（Windows 11）：窗口背景交给合成器，内容区用半透明材质叠在其上；
    /// 不支持 Mica 的环境（Windows 10）回落到主题底色，保证始终有可读背景。
    /// </summary>
    private void ApplyBackdrop()
    {
        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop();
            ShellRoot.Background = new SolidColorBrush(Colors.Transparent);
        }
    }

    /// <summary>自绘标题栏：左上角小图标随内容排布，窗口按钮颜色随明暗主题。 </summary>
    private void ConfigureWindow()
    {
        Title = "小米电脑管家";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        ApplyTitleBarTheme();
    }

    private void ApplyTitleBarTheme()
    {
        var dark = ShellRoot.ActualTheme == ElementTheme.Dark;
        var foreground = dark ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(255, 26, 26, 26);
        var inactive = dark ? Color.FromArgb(255, 128, 128, 128) : Color.FromArgb(255, 117, 117, 117);
        var hover = dark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(12, 0, 0, 0);
        var pressed = dark ? Color.FromArgb(48, 255, 255, 255) : Color.FromArgb(24, 0, 0, 0);

        var titleBar = AppWindow.TitleBar;
        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        titleBar.ButtonHoverBackgroundColor = hover;
        titleBar.ButtonPressedBackgroundColor = pressed;
        titleBar.ButtonForegroundColor = foreground;
        titleBar.ButtonInactiveForegroundColor = inactive;
    }

    private async void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= OnFirstActivated;

        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        if (scale <= 0)
        {
            scale = 1;
        }

        // AppWindow.Resize 收的是物理像素：按窗口 DPI 换算，否则 150% 缩放屏上界面会被挤成一半
        AppWindow.Resize(new SizeInt32((int)(1120 * scale), (int)(700 * scale)));

        await AppServices.InitializeAsync();
        ViewModel.Refresh();
        await ViewModel.RefreshAccountAsync();
    }

    /// <summary>导航选择变化：Fluent 2 的 NavigationView 自己维护选中态，这里只做页面切换。</summary>
    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            NavigateTo("settings");
            return;
        }

        if (args.SelectedItemContainer is NavigationViewItem { Tag: string tag })
        {
            NavigateTo(tag);
        }
    }

    /// <summary>供页面内的快捷入口调用（例如首页卡片跳「小米互传」），同时同步左侧选中项。</summary>
    public void SelectNav(string tag)
    {
        if (tag == "settings")
        {
            if (ReferenceEquals(Nav.SelectedItem, Nav.SettingsItem))
            {
                NavigateTo(tag);
                return;
            }

            Nav.SelectedItem = Nav.SettingsItem;
            return;
        }

        var item = FindNavItem(tag);
        if (item is null)
        {
            NavigateTo(tag);
            return;
        }

        // 已经是当前项时不会再触发 SelectionChanged（例如从剪贴板卡片再点一次剪贴板）
        if (ReferenceEquals(Nav.SelectedItem, item))
        {
            NavigateTo(tag);
            return;
        }

        Nav.SelectedItem = item;
    }

    private NavigationViewItem? FindNavItem(string tag)
        => Nav.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(item => item.Tag as string == tag);

    /// <summary>
    /// 导航标签 → 页面。屏幕扩展 / 键鼠共享 / 跨设备剪贴板共用 <see cref="CapabilitiesPage"/>，
    /// 用导航参数区分当前展示的功能分区。
    /// </summary>
    private void NavigateTo(string tag)
    {
        switch (tag)
        {
            case "home":
                ShowPage(typeof(HomePage));
                return;
            case "devices":
            case "dashboard":
                ShowPage(typeof(DevicesPage));
                return;
            case "transfers":
                ShowPage(typeof(TransfersPage));
                return;
            case "screen":
                ShowPage(typeof(ScreenPage));
                return;
            case "mirror":
                ShowPage(typeof(MirrorPage));
                return;
            case "extension":
            case "keyboard":
            case "clipboard":
                ShowCapabilities(tag);
                return;
            case "connect":
                ShowPage(typeof(ConnectPage));
                return;
            case "settings":
                ShowPage(typeof(SettingsPage));
                return;
            default:
                ShowPage(typeof(DevicesPage));
                return;
        }
    }

    private void ShowPage(Type pageType)
    {
        if (ContentFrame.CurrentSourcePageType != pageType)
        {
            ContentFrame.Navigate(pageType);
        }
    }

    private void ShowCapabilities(string section)
    {
        if (ContentFrame.CurrentSourcePageType == typeof(CapabilitiesPage) && ContentFrame.Content is CapabilitiesPage page)
        {
            page.ShowSection(section);
            return;
        }

        ContentFrame.Navigate(typeof(CapabilitiesPage), section);
    }
}
