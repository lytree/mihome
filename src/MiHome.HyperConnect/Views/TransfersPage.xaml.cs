using MiHome.HyperConnect.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace MiHome.HyperConnect.Views;

public sealed partial class TransfersPage : Page
{
    public TransfersPage()
    {
        InitializeComponent();
        ViewModel = new TransfersViewModel();
        Loaded += (_, _) => _ = ViewModel.RefreshAsync();
        Unloaded += (_, _) => ViewModel.Detach();
    }

    public TransfersViewModel ViewModel { get; }

    /// <summary>选择接收文件的保存目录（本地设置 + 原生 fileTransferSaveDirectory）。</summary>
    private async void OnPickSaveDirectoryClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (App.MainWindow is null)
            {
                return;
            }

            // 非打包 WinUI3：必须把选择器挂到窗口句柄上（第二个参数是 HWND 本身）
            var picker = new Windows.Storage.Pickers.FolderPicker();
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindowHandle);

            var folder = await picker.PickSingleFolderAsync();
            if (folder is null)
            {
                return;
            }

            await ViewModel.SetSaveDirectoryAsync(folder.Path);
        }
        catch (Exception exception)
        {
            ViewModel.ReportError(exception);
        }
    }

    private void OnSendFilesClick(object sender, RoutedEventArgs e)
    {
        _ = PickAndSendAsync();
    }

    private async Task PickAndSendAsync()
    {
        try
        {
            if (App.MainWindow is null)
            {
                return;
            }

            var picker = new Windows.Storage.Pickers.FileOpenPicker
            {
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
                ViewMode = Windows.Storage.Pickers.PickerViewMode.List,
            };
            picker.FileTypeFilter.Add("*");

            // 非打包 WinUI3：必须把选择器挂到窗口句柄上（第二个参数是 HWND 本身）
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindowHandle);

            ViewModel.ReportStatus("正在打开文件选择器…");
            var files = await picker.PickMultipleFilesAsync();
            if (files is null || files.Count == 0)
            {
                ViewModel.ReportStatus("已取消选择文件");
                return;
            }

            await ViewModel.SendFilesAsync(files.Select(file => file.Path).ToArray());
        }
        catch (Exception exception)
        {
            ViewModel.ReportError(exception);
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "发送到设备";
            e.DragUIOverride.IsCaptionVisible = true;
            DropHint.Visibility = Visibility.Visible;
            return;
        }

        e.AcceptedOperation = DataPackageOperation.None;
        DropHint.Visibility = Visibility.Collapsed;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
        => DropHint.Visibility = Visibility.Collapsed;

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DropHint.Visibility = Visibility.Collapsed;
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var deferral = e.GetDeferral();
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            var paths = items.OfType<StorageFile>().Select(file => file.Path).ToArray();
            if (paths.Length == 0)
            {
                return;
            }

            await ViewModel.SendFilesAsync(paths);
        }
        finally
        {
            deferral.Complete();
        }
    }
}
