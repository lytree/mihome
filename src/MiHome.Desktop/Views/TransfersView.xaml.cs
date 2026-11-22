using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>小米互传子页：发送（选择文件 / 拖拽）、接收确认、进行中的任务与失败记录。</summary>
/// <remarks>
/// 目标设备、进度、待确认请求全部来自 <see cref="TransfersViewModel"/>；
/// 本类只负责取文件路径、把路径交给 ViewModel，以及在卸载时摘掉订阅并停掉轮询。
/// 拖拽与选择器共用 <c>TransferDropPolicy</c> 的同一套判定，这里不做第二份校验。
/// 既是控制中心的子页，也是主窗口的独立导航页（<see cref="IRefreshablePage"/>）。
/// </remarks>
public sealed partial class TransfersView : UserControl, IRefreshablePage
{
    /// <summary>创建互传页。</summary>
    public TransfersView()
    {
        InitializeComponent();
        ViewModel = new TransfersViewModel();
        DataContext = ViewModel;

        // 管理员权限下 UIPI 拦掉整条拖放链路（连 DragEnter 都不来），先把原因摆在拖放区下面
        if (DragDropNotice.IsBlocked)
        {
            DropZoneText.Text = DragDropNotice.BlockedPlaceholder;
            DropBlockedHint.Text = DragDropNotice.Blocked;
            DropBlockedHint.Visibility = Visibility.Visible;
        }

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>互传 ViewModel。</summary>
    public TransfersViewModel ViewModel { get; }

    /// <inheritdoc />
    public string PageTag => "transfers";

    /// <inheritdoc />
    public void Refresh() => _ = ViewModel.RefreshAsync();

    /// <inheritdoc />
    public void Detach() => ViewModel.Detach();

    private void OnLoaded(object sender, RoutedEventArgs e) => _ = ViewModel.RefreshAsync();

    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.Detach();

    private void OnRefreshClick(object sender, RoutedEventArgs e) => _ = ViewModel.RefreshAsync();

    /// <summary>
    /// 取消进行中的传输：先弹官方同款确认浮窗（322×210），确认后交给 VM 的 <see cref="TransfersViewModel.CancelCommand"/>。
    /// 浮层在失焦时会自动收起，所以弹窗前同样压住自动收起。
    /// </summary>
    private void OnCancelTransferClick(object sender, RoutedEventArgs e)
    {
        var item = ViewModel.ActiveTransfer;
        if (item is null)
        {
            return;
        }

        var owner = Window.GetWindow(this);
        var popup = owner as ControlCenterWindow;
        popup?.SuppressAutoHide();
        try
        {
            var dialog = new CancelTransferDialog(item.Direction == "接收");
            if (owner is not null)
            {
                dialog.Owner = owner;
            }

            if (dialog.ShowDialog() == true && ViewModel.CancelCommand.CanExecute(null))
            {
                ViewModel.CancelCommand.Execute(null);
            }
        }
        finally
        {
            popup?.ResumeAutoHide();
        }
    }

    /// <summary>
    /// 拖拽悬停：只在「带文件 + 已选中可用目标设备」时给复制光标，
    /// 否则连光标都不成立，避免拖进来才发现没地方发。判定仍在 VM 里复算一次。
    /// </summary>
    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;

        var paths = ReadDropPaths(e);
        if (paths.Count == 0)
        {
            e.Effects = DragDropEffects.None;
            ShowDropHint(false);
            return;
        }

        var target = ViewModel.SelectedDevice;
        var accepted = target is { IsOnline: true, Capabilities.FileTransfer: true };
        e.Effects = accepted ? DragDropEffects.Copy : DragDropEffects.None;
        ShowDropHint(accepted, paths.Count, target?.DisplayName);
    }

    private void OnDragLeave(object sender, DragEventArgs e) => ShowDropHint(false);

    /// <summary>松开鼠标：路径原样交给 VM，反悔 / 非法项由 <c>TransferDropPolicy</c> 整体拒绝并提示。</summary>
    private async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        ShowDropHint(false);

        var paths = ReadDropPaths(e);
        if (paths.Count == 0)
        {
            // 拖的是文本 / 链接之类，不当成一次失败的发送
            AppLog.Write("互传页拖放：数据对象里没有文件路径，忽略");
            return;
        }

        AppLog.Write($"互传页拖放：收到 {paths.Count} 个路径，目标={ViewModel.SelectedDevice?.DisplayName ?? "无"}");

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

    /// <summary>拖拽时的可视反馈：卡片描边切强调色 + 一条「松开即可发送 n 个文件」。</summary>
    private void ShowDropHint(bool visible, int count = 0, string? targetName = null)
    {
        if (!visible)
        {
            DropHint.Visibility = Visibility.Collapsed;
            SendCard.ClearValue(Border.BorderBrushProperty);
            SendCard.ClearValue(Border.BorderThicknessProperty);
            return;
        }

        DropHintText.Text = string.IsNullOrWhiteSpace(targetName)
            ? $"松开即可发送 {count} 个文件"
            : count > 1
                ? $"松开即可发送 {count} 个文件到「{targetName}」"
                : $"松开即可发送到「{targetName}」";
        DropHint.Visibility = Visibility.Visible;

        SendCard.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        SendCard.BorderThickness = new Thickness(1);
    }

    /// <summary>系统文件选择器 → <see cref="TransfersViewModel.SendFilesAsync"/>（校验与提示都在 VM 里）。</summary>
    private async void OnPickFilesClick(object sender, RoutedEventArgs e)
    {
        // 控制中心浮层在失焦时会自动收起：选择器抢走激活前先压住，选完再恢复。
        var popup = Window.GetWindow(this) as ControlCenterWindow;
        popup?.SuppressAutoHide();
        try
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

            await ViewModel.SendFilesAsync(dialog.FileNames);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            ViewModel.ReportError(ex);
        }
        finally
        {
            popup?.ResumeAutoHide();
        }
    }
}
