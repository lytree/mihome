using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;
using MiHome.Interconnect.Client;

namespace MiHome.Desktop.Views;

/// <summary>
/// 「概览」页：左侧设备大图与协同功能入口，右侧四张能力卡片（互传 / 妙享桌面 / 剪贴板 / 设备互联）。
/// </summary>
/// <remarks>
/// 右侧卡片只有主按钮，不再挂「更多」二级入口：发送走文件选择器或拖拽，妙享桌面直接开关，
/// 剪贴板直接显示当前内容（同步开关在「设置」页），设备管理走「管理设备」。
/// 页内入口用 <see cref="App.NavigateMain"/> 切导航，不再内嵌子页宿主
/// （控制中心浮层的注册可能还压在 <see cref="InterconnectHost"/> 栈顶，全局转发会把页面开进看不见的浮层）。
/// 点设备大图与电脑管家一致：进设备详情，而不是设备列表。
/// </remarks>
public sealed partial class InterconnectOverviewPage : UserControl, IRefreshablePage
{
    private readonly ClipboardSyncService _clipboard = AppServices.Clipboard;

    /// <summary>剪贴板内容轮询：只在本页打开时跑，卸载即停。</summary>
    private readonly DispatcherQueueTimer _contentTimer;

    private ClipboardContentPreview _lastPreview = new("empty", string.Empty, string.Empty, false);

    /// <summary>拖放区常态文案：提权时换成「不可用」，否则拖拽被拦下来时会误导成没拖对位置。</summary>
    private readonly string _idleDropText;

    /// <summary>创建概览页。</summary>
    public InterconnectOverviewPage()
    {
        InitializeComponent();
        ViewModel = new DevicesViewModel();
        DataContext = ViewModel;

        // 管理员权限下 UIPI 会拦掉资源管理器的拖放（连 DragEnter 都不来），
        // 光留一条「拖拽文件到此处发送」等于骗人，这里直接换成原因说明。
        var dragBlocked = DragDropNotice.IsBlocked;
        _idleDropText = dragBlocked ? DragDropNotice.BlockedPlaceholder : "拖拽文件到此处发送";
        DropZoneText.Text = _idleDropText;
        if (dragBlocked)
        {
            DropBlockedHint.Text = DragDropNotice.Blocked;
            DropBlockedHint.Visibility = Visibility.Visible;
            AppLog.Warn("概览页互传卡片收不到拖放：应用以管理员权限运行，UIPI 会拦掉资源管理器的拖放");
        }

        // Popup 不在可视树里，XAML 的 ElementName 绑定拿不到按钮，只能在这里直接指定位目标
        DeviceMenuPopup.PlacementTarget = DeviceMenuButton;

        _contentTimer = AppServices.Dispatcher!.CreateTimer();
        _contentTimer.Interval = TimeSpan.FromSeconds(2);
        _contentTimer.IsRepeating = true;
        _contentTimer.Tick += (_, _) => RefreshClipboardContent();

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
        RefreshClipboardContent();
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
        RefreshClipboardContent();
        _contentTimer.Start();
        Refresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _contentTimer.Stop();
        _clipboard.StateChanged -= OnClipboardStateChanged;
        Detach();
    }

    // ---------------------------------------------------------------- 剪贴板

    /// <summary>剪贴板状态由后台线程回读，统一切回界面线程再写控件。</summary>
    private void OnClipboardStateChanged() => AppServices.Post(SyncClipboardState);

    /// <summary>卡片状态与托盘入口一致：只有原生回读为开启且目标设备在线支持时才算「已开启」。</summary>
    private void SyncClipboardState()
    {
        var target = _clipboard.TargetDeviceName;

        if (!_clipboard.IsEnabled)
        {
            ClipboardStateText.Text = _clipboard.Confirmed.Enabled ? "已开启（未生效）" : "已关闭";
            ClipboardStateText.SetResourceReference(
                TextBlock.ForegroundProperty,
                _clipboard.Confirmed.Enabled ? "WarningBrush" : "TextSecondaryBrush");
            return;
        }

        ClipboardStateText.Text = string.IsNullOrWhiteSpace(target)
            ? "已开启"
            : $"已开启 · {target}";
        ClipboardStateText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
    }

    /// <summary>回读当前剪贴板内容；内容没变就不动控件（读取器本身也按剪贴板序列号缓存）。</summary>
    private void RefreshClipboardContent()
    {
        // 卡片高度只够 3 行：按 3 行裁剪，截断处带省略号而不是被 MaxHeight 切掉半行
        var preview = ClipboardContentReader.Read(3);
        if (preview == _lastPreview)
        {
            return;
        }

        _lastPreview = preview;
        ClipboardImage.Source = preview.Image;
        ClipboardImage.Visibility = preview.Image is null ? Visibility.Collapsed : Visibility.Visible;
        ClipboardContentText.Visibility = preview.Image is null ? Visibility.Visible : Visibility.Collapsed;
        ClipboardContentText.Text = preview.Text;
        ClipboardContentText.SetResourceReference(
            TextBlock.ForegroundProperty,
            preview.HasContent ? "TextPrimaryBrush" : "TextSecondaryBrush");
        ClipboardMetaText.Text = preview.Meta;
    }

    private void OnClipboardRefreshClick(object sender, RoutedEventArgs e) => RefreshClipboardContent();

    // ---------------------------------------------------------------- 互传

    /// <summary>
    /// 拖拽悬停：只在「带文件 + 已选中可用目标设备」时给复制光标，
    /// 判定与互传页同一套（<see cref="DevicesViewModel.CanSendFiles"/>），拖进来不会才发现没地方发。
    /// </summary>
    private void OnTransferDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;

        var paths = ReadDropPaths(e);
        if (paths.Count == 0)
        {
            e.Effects = DragDropEffects.None;
            ShowDropHint(false);
            return;
        }

        var accepted = ViewModel.CanSendFiles;
        e.Effects = accepted ? DragDropEffects.Copy : DragDropEffects.None;
        ShowDropHint(true, accepted, paths.Count, ViewModel.SelectedDevice?.DisplayName);
    }

    private void OnTransferDragLeave(object sender, DragEventArgs e) => ShowDropHint(false);

    /// <summary>松开鼠标：路径原样交给 VM，非法项由 <c>TransferDropPolicy</c> 整体拒绝并提示。</summary>
    private async void OnTransferDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        ShowDropHint(false);

        var paths = ReadDropPaths(e);
        if (paths.Count == 0)
        {
            // 拖的是文本 / 链接之类，不当成一次失败的发送
            AppLog.Write("互传卡片拖放：数据对象里没有文件路径，忽略");
            return;
        }

        // 拖放这条链路中间隔着 OLE 与 UIPI，出问题时日志里必须能看到它到底有没有到达
        AppLog.Write($"互传卡片拖放：收到 {paths.Count} 个路径，目标={ViewModel.SelectedDevice?.DisplayName ?? "无"}，" +
                     $"可发送={ViewModel.CanSendFiles}");

        try
        {
            await ViewModel.SendFilesAsync(paths);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            ViewModel.ReportError(ex);
        }
    }

    /// <summary>取拖拽里的文件路径；不是文件拖拽时返回空列表。</summary>
    private static IReadOnlyList<string> ReadDropPaths(DragEventArgs e)
        => e.Data.GetDataPresent(DataFormats.FileDrop)
            && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files
            ? files
            : [];

    /// <summary>拖拽反馈：虚线框切强调色 + 一句「松开即可发送」。</summary>
    private void ShowDropHint(bool visible, bool accepted = false, int count = 0, string? targetName = null)
    {
        if (!visible)
        {
            DropOutline.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "CardBorderBrush");
            DropZoneText.Text = _idleDropText;
            DropZoneText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            return;
        }

        if (!accepted)
        {
            DropOutline.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "WarningBrush");
            DropZoneText.Text = string.IsNullOrWhiteSpace(targetName)
                ? "先在上面选一台设备，再拖文件进来"
                : $"「{targetName}」当前不能接收文件";
            DropZoneText.SetResourceReference(TextBlock.ForegroundProperty, "WarningBrush");
            return;
        }

        DropOutline.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "AccentBrush");
        DropZoneText.Text = string.IsNullOrWhiteSpace(targetName)
            ? $"松开即可发送 {count} 个文件"
            : count > 1
                ? $"松开即可发送 {count} 个文件到「{targetName}」"
                : $"松开即可发送到「{targetName}」";
        DropZoneText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
    }

    /// <summary>系统文件选择器 → <see cref="DevicesViewModel.SendFilesAsync"/>（校验与提示都在 VM 里）。</summary>
    private async void OnPickFilesClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择要发送的文件",
            Multiselect = true,
            CheckFileExists = true,
            Filter = "所有文件 (*.*)|*.*",
        };

        var owner = Window.GetWindow(this);
        var accepted = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        if (accepted != true)
        {
            return;
        }

        try
        {
            await ViewModel.SendFilesAsync(dialog.FileNames);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            ViewModel.ReportError(ex);
        }
    }

    // ---------------------------------------------------------------- 导航

    private void OnRefreshClick(object sender, RoutedEventArgs e) => Refresh();

    private void OnEnvironmentClick(object sender, RoutedEventArgs e) => App.NavigateMain("environment");

    private void OnOpenDevicesClick(object sender, RoutedEventArgs e) => App.NavigateMain("devices");

    /// <summary>剪贴板卡的「设置」：开关与快捷键都在设置页维护。</summary>
    private void OnOpenSettingsClick(object sender, RoutedEventArgs e) => App.NavigateMain("settings");

    /// <summary>
    /// 点设备名：展开 / 收起设备切换浮层。
    /// </summary>
    /// <remarks>
    /// 直接置 <c>IsOpen</c> 会被同一次点击的 MouseUp 顶掉（<c>StaysOpen=False</c> 把按钮也算作外部点击），
    /// 所以推迟到 Input 优先级再开（与顶栏账号浮层同一写法）。
    /// </remarks>
    private void OnDeviceMenuClick(object sender, RoutedEventArgs e)
    {
        if (DeviceMenuPopup.IsOpen)
        {
            DeviceMenuPopup.IsOpen = false;
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => DeviceMenuPopup.IsOpen = true));
    }

    /// <summary>点设备大图：记下这台设备再进设备详情（与电脑管家一致，不是进设备列表）。</summary>
    private void OnDeviceHeroClick(object sender, RoutedEventArgs e) => OpenDetail(ViewModel.SelectedDevice);

    private void OnSwitchDeviceClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: InterconnectDevice device })
        {
            ViewModel.SelectedDevice = device;
            DeviceMenuPopup.IsOpen = false;
        }
    }

    /// <summary>设置为常用 = <c>switchDevice</c>；已置顶的那台按钮在样式里禁用。</summary>
    private async void OnPinDeviceClick(object sender, RoutedEventArgs e)
        => await ViewModel.PinDeviceAsync(ViewModel.SelectedDevice);

    private static void OpenDetail(InterconnectDevice? device)
    {
        InterconnectHost.PendingDetailDevice = device;
        App.NavigateMain("detail");
    }
}
