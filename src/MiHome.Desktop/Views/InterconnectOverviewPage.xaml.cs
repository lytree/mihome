using System.Windows;
using System.Windows.Controls;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;
using MiHome.Interconnect.Client;

namespace MiHome.Desktop.Views;

/// <summary>
/// 「概览」页：左侧设备面板 + 右侧能力卡片（小米互传 / 妙享桌面 / 设备互联 / 跨设备剪贴板），互联的主入口。
/// </summary>
/// <remarks>
/// 只做仪表盘：四个能力页与设备详情都是主窗口的独立导航项，
/// 页内入口直接 <see cref="App.NavigateMain"/> 切导航，不再内嵌子页宿主
/// （控制中心浮层的注册可能还压在 <see cref="InterconnectHost"/> 栈顶，全局转发会把页面开进看不见的浮层）。
/// 点设备行与电脑管家一致：进设备详情，而不是设备列表。
/// </remarks>
public sealed partial class InterconnectOverviewPage : UserControl, IRefreshablePage
{
    private readonly ClipboardSyncService _clipboard = AppServices.Clipboard;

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
        _clipboard.StateChanged += OnClipboardStateChanged;
        SyncClipboardState();
        Refresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _clipboard.StateChanged -= OnClipboardStateChanged;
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

    private void OnRefreshClick(object sender, RoutedEventArgs e) => Refresh();

    private void OnEnvironmentClick(object sender, RoutedEventArgs e) => App.NavigateMain("environment");

    private void OnOpenTransfersClick(object sender, RoutedEventArgs e) => App.NavigateMain("transfers");

    private void OnOpenScreenClick(object sender, RoutedEventArgs e) => App.NavigateMain("screen");

    private void OnOpenDevicesClick(object sender, RoutedEventArgs e) => App.NavigateMain("devices");

    private void OnOpenClipboardClick(object sender, RoutedEventArgs e) => App.NavigateMain("clipboard");

    /// <summary>点设备行：记下这台设备再进设备详情（与电脑管家一致，不是进设备列表）。</summary>
    private void OnDeviceRowClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: InterconnectDevice device })
        {
            InterconnectHost.PendingDetailDevice = device;
            App.NavigateMain("detail");
        }
    }
}
