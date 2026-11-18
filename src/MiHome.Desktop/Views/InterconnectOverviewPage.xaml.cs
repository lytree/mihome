using System.Windows;
using System.Windows.Controls;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>
/// 「概览」页：左侧设备面板 + 右侧能力卡片（小米互传 / 妙享桌面 / 设备互联 / 跨设备剪贴板），互联的主入口。
/// </summary>
/// <remarks>
/// 本页同时是互联子页的宿主：通过 <see cref="InterconnectHost"/> 注册导航，
/// 子页视图复用的仍是控制中心那一套（<see cref="InterconnectViews.CreateSub"/>），
/// 不在这里另造一份。页内自身的入口直接调 <c>OpenSub</c>：
/// 控制中心浮层只是隐藏、注册不会摘掉，走全局转发会把子页开进看不见的窗口。
/// </remarks>
public sealed partial class InterconnectOverviewPage : UserControl, IRefreshablePage
{
    private readonly ClipboardSyncService _clipboard = AppServices.Clipboard;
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
        _ = _clipboard.RefreshAsync();
        SyncClipboardState();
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
        _clipboard.StateChanged += OnClipboardStateChanged;
        SyncClipboardState();
        Refresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _clipboard.StateChanged -= OnClipboardStateChanged;
        _navigation?.Dispose();
        _navigation = null;
        Detach();
    }

    /// <summary>剪贴板状态由后台线程回读，统一切回界面线程再写控件。</summary>
    private void OnClipboardStateChanged() => AppServices.Post(SyncClipboardState);

    /// <summary>卡片状态与托盘入口一致：只有原生回读为开启且目标设备在线支持时才算「已开启」。</summary>
    private void SyncClipboardState()
    {
        if (!_clipboard.IsEnabled)
        {
            ClipboardStateText.Text = _clipboard.Confirmed.Enabled ? "已开启（未生效）" : "已关闭";
            return;
        }

        var target = _clipboard.TargetDeviceName;
        ClipboardStateText.Text = string.IsNullOrWhiteSpace(target)
            ? "已开启"
            : $"已开启 · {target}";
    }

    /// <summary>切到子页：隐藏概览主体，显示返回栏与子页视图。</summary>
    private void OpenSub(string tag)
    {
        // 设备详情页复用本页的 VM：切设备写回同一份选中，概览右侧卡片跟着一起变。
        var view = tag == "detail"
            ? InterconnectViews.CreateDetail(ViewModel, navigate: OpenSub)
            : InterconnectViews.CreateSub(tag);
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
            "detail" => "设备详情",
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

    private void OnOpenClipboardClick(object sender, RoutedEventArgs e) => OpenSub("clipboard");

    /// <summary>点设备行：先把这台设为当前设备，再进设备详情（与电脑管家一致，不是进设备列表）。</summary>
    private void OnDeviceRowClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MiHome.Interconnect.Client.InterconnectDevice device })
        {
            ViewModel.SelectedDevice = device;
        }

        OpenSub("detail");
    }
}
