using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>小米互传子页：按小米电脑管家 MiDropWindow 的结构重画。</summary>
/// <remarks>
/// 首页 = 拖放区 / 已选文件预览 + 「我的设备」+「其他的设备」；点设备进「传输列表」页。
/// 选文件只更新预览，点设备才真正发送（与官方一致），发送 / 接收 / 取消仍由
/// <see cref="TransfersViewModel"/> 走互联契约方法。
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

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 主窗口的「小米互传」页只保留设置；拖放与设备列表留在控制中心子页
        var isControlCenter = Window.GetWindow(this) is ControlCenterWindow;
        TransferBodyPanel.Visibility = isControlCenter ? Visibility.Visible : Visibility.Collapsed;
        AllowDrop = isControlCenter;

        // 控制中心只有 328 宽，下拉收窄给左侧说明留位置；主窗口按宽卡片给足路径
        SaveDirectoryCombo.Width = isControlCenter ? 150 : 240;

        _ = ViewModel.RefreshAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.Detach();

    /// <summary>首页 / 设备页的「添加文件」：只选中文件，等用户点设备再发送。</summary>
    private void OnSelectFileClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        PickFiles(sendToCurrentDevice: false);
    }

    /// <summary>设备页的「添加文件」：选中后直接发给当前设备。</summary>
    private void OnDevicePageSelectFileClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        PickFiles(sendToCurrentDevice: true);
    }

    private async void PickFiles(bool sendToCurrentDevice)
    {
        if (ViewModel.IsBusy)
        {
            return;
        }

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

            ViewModel.SelectFiles(dialog.FileNames);
            if (sendToCurrentDevice && ViewModel.DevicePageDevice is { } device)
            {
                await ViewModel.SendSelectedToDeviceAsync(device).ConfigureAwait(true);
            }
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

    /// <summary>点设备圆点：打开它的传输页；已选文件时立即发送。</summary>
    private async void OnDeviceTileClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TransferDeviceTile tile)
        {
            return;
        }

        try
        {
            await ViewModel.OpenDeviceAsync(tile).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            ViewModel.ReportError(ex);
        }
    }

    private void OnDevicePageBackClick(object sender, RoutedEventArgs e) => ViewModel.CloseDevicePage();

    // ---------------------------------------------------------------- 互传设置（保存位置下拉）

    private bool _syncingSaveDirectory;

    /// <summary>保存位置下拉：选中常用目录直接写原生；选「选择其他目录…」再弹目录选择器。</summary>
    private async void OnTransferSaveDirectoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSaveDirectory || ViewModel.Settings.SelectedSaveDirectory is not { } option)
        {
            return;
        }

        // 页面加载时绑定回落当前目录也会触发一次，路径没变就不用再写一遍原生
        if (!option.IsPicker
            && string.Equals(option.Path, ViewModel.Settings.SaveDirectoryText, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!option.IsPicker)
        {
            await SaveTransferDirectoryAsync(option.Path);
            return;
        }

        var popup = Window.GetWindow(this) as ControlCenterWindow;
        popup?.SuppressAutoHide();
        try
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "选择接收文件的保存目录",
                Multiselect = false,
            };

            var owner = Window.GetWindow(this);
            var accepted = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
            if (accepted != true || string.IsNullOrWhiteSpace(dialog.FolderName))
            {
                ReloadTransferDirectorySelection();
                return;
            }

            await SaveTransferDirectoryAsync(dialog.FolderName);
        }
        finally
        {
            popup?.ResumeAutoHide();
        }
    }

    private async Task SaveTransferDirectoryAsync(string path)
    {
        try
        {
            await ViewModel.Settings.SetSaveDirectoryAsync(path).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ViewModel.ReportError(ex);
        }
        finally
        {
            ReloadTransferDirectorySelection();
        }
    }

    /// <summary>重建候选并把选中项拨回当前目录；重入时由 <see cref="_syncingSaveDirectory"/> 挡住。</summary>
    private void ReloadTransferDirectorySelection()
    {
        _syncingSaveDirectory = true;
        try
        {
            ViewModel.Settings.ReloadSaveDirectoryOptions();
        }
        finally
        {
            _syncingSaveDirectory = false;
        }
    }

    /// <summary>传输卡片右侧的 X：进行中先弹官方取消确认窗，已结束直接从列表移除。</summary>
    private async void OnTransferActionClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TransferItem item)
        {
            return;
        }

        if (item.CanRemove)
        {
            ViewModel.RemoveTransfer(item);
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

            if (dialog.ShowDialog() == true)
            {
                await ViewModel.CancelTransferAsync(item).ConfigureAwait(true);
            }
        }
        finally
        {
            popup?.ResumeAutoHide();
        }
    }

    /// <summary>拖拽悬停：只有带文件时才给复制光标（设备页的拖放同样落在根上）。</summary>
    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = ReadDropPaths(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private void OnDragLeave(object sender, DragEventArgs e) => e.Handled = true;

    /// <summary>落下：首页只选中文件；设备页直接发给当前设备。</summary>
    private async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;

        var paths = ReadDropPaths(e);
        if (paths.Count == 0)
        {
            AppLog.Write("互传页拖放：数据对象里没有文件路径，忽略");
            return;
        }

        try
        {
            ViewModel.SelectFiles(paths);
            if (ViewModel.DevicePageDevice is { } device)
            {
                await ViewModel.SendSelectedToDeviceAsync(device).ConfigureAwait(true);
            }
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
}

/// <summary>
/// 官方 MiDropProgressArcConverter：53 圆上的进度环（从 12 点顺时针），
/// 几何参数与官方一致（中心 26.5、半径 25）以便两个尺寸下都不糊边。
/// </summary>
public sealed class MiDropProgressArcConverter : IValueConverter
{
    private const double Center = 26.5;
    private const double Radius = 25.0;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var percent = value switch
        {
            double d => d,
            float f => f,
            int i => i,
            long l => l,
            _ => 0d,
        };
        percent = Math.Clamp(percent, 0d, 100d);
        if (percent <= 0d)
        {
            return Geometry.Empty;
        }

        var sweep = Math.Min(percent / 100d * 360d, 359.99d);
        var radians = sweep * Math.PI / 180d;
        var end = new Point(Center + Radius * Math.Cos(radians), Center + Radius * Math.Sin(radians));

        var figure = new PathFigure
        {
            StartPoint = new Point(Center + Radius, Center),
            IsClosed = false,
            IsFilled = false,
        };
        figure.Segments.Add(new ArcSegment
        {
            Point = end,
            Size = new Size(Radius, Radius),
            SweepDirection = SweepDirection.Clockwise,
            IsLargeArc = sweep > 180d,
        });

        return new PathGeometry(new[] { figure });
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
