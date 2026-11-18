using System.Windows;
using System.Windows.Controls;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>
/// 「概览」页：左侧设备面板 + 右侧能力卡片（小米互传 / 妙享桌面），互联的主入口。
/// </summary>
/// <remarks>
/// 本页同时是互联子页的宿主：通过 <see cref="InterconnectHost"/> 注册导航，
/// 子页视图复用的仍是控制中心那一套（<see cref="InterconnectViews.CreateSub"/>），
/// 不在这里另造一份。页内自身的入口直接调 <c>OpenSub</c>：
/// 控制中心浮层只是隐藏、注册不会摘掉，走全局转发会把子页开进看不见的窗口。
/// </remarks>
public sealed partial class InterconnectOverviewPage : UserControl, IRefreshablePage
{
    private IDisposable? _navigation;

    /// <summary>创建概览页。</summary>
    public InterconnectOverviewPage()
    {
        InitializeComponent();
        ViewModel = new DevicesViewModel();
        DataContext = ViewModel;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;

        _ = ViewModel.RefreshAsync();
        _ = ViewModel.Screen.RefreshAsync();
    }

    /// <summary>页面 ViewModel。</summary>
    public DevicesViewModel ViewModel { get; }

    /// <inheritdoc />
    public string PageTag => "ihome";

    /// <inheritdoc />
    public void Refresh()
    {
        _ = ViewModel.RefreshAsync();
        _ = ViewModel.Screen.RefreshAsync();
        _ = ViewModel.Transfers.RefreshAsync();
    }

    /// <inheritdoc />
    public void Detach()
    {
        ViewModel.Detach();
        ViewModel.Screen.Detach();
        ViewModel.Transfers.Detach();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _navigation ??= InterconnectHost.Attach(OpenSub, CloseSub);
        Refresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _navigation?.Dispose();
        _navigation = null;
        Detach();
    }

    /// <summary>切到子页：隐藏概览主体，显示返回栏与子页视图。</summary>
    private void OpenSub(string tag)
    {
        var view = InterconnectViews.CreateSub(tag);
        if (view is null)
        {
            return;
        }

        SubTitleText.Text = tag switch
        {
            "transfers" => "小米互传",
            "screen" => "妙享桌面",
            "devices" => "设备互联",
            "clipboard" => "跨设备剪贴板",
            "environment" => "运行环境",
            _ => "概览",
        };

        SubHost.Content = view;
        SubHost.Visibility = Visibility.Visible;
        SubBar.Visibility = Visibility.Visible;
        HomeContent.Visibility = Visibility.Collapsed;
    }

    /// <summary>回到概览：清掉子页视图，让它的 Unloaded 能正常跑（子页自己摘订阅）。</summary>
    private void CloseSub()
    {
        SubHost.Content = null;
        SubHost.Visibility = Visibility.Collapsed;
        SubBar.Visibility = Visibility.Collapsed;
        HomeContent.Visibility = Visibility.Visible;
        Refresh();
    }

    private void OnBackClick(object sender, RoutedEventArgs e) => CloseSub();

    private void OnRefreshClick(object sender, RoutedEventArgs e) => Refresh();

    // 本页自己的入口直接走页内切换：控制中心浮层是「隐藏」而不是「关闭」的，
    // 它会一直压在 InterconnectHost 栈顶，交给它转发会把子页开到一个看不见的窗口里。
    private void OnEnvironmentClick(object sender, RoutedEventArgs e) => OpenSub("environment");

    private void OnOpenTransfersClick(object sender, RoutedEventArgs e) => OpenSub("transfers");

    private void OnOpenScreenClick(object sender, RoutedEventArgs e) => OpenSub("screen");

    private void OnOpenDevicesClick(object sender, RoutedEventArgs e) => OpenSub("devices");

    /// <summary>点设备行：先把这台设为当前设备，再进设备互联子页（右侧卡片跟着同一台走）。</summary>
    private void OnDeviceRowClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MiHome.Interconnect.Client.InterconnectDevice device })
        {
            ViewModel.SelectedDevice = device;
        }

        OpenSub("devices");
    }
}
