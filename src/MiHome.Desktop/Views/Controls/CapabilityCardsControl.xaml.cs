using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;

namespace MiHome.Desktop.Views.Controls;

/// <summary>
/// 互联页右侧的能力卡片：小米互传 / 妙享桌面。
/// <para>
/// 「小米互传」卡片本身是发送入口：拖文件到卡片上、或点「选择文件」直接发到当前选中设备
/// （目标设备与校验都由 <see cref="DevicesViewModel"/> 负责）；「查看全部传输记录」才跳转互传页。
/// </para>
/// </summary>
public sealed partial class CapabilityCardsControl : UserControl
{
    public CapabilityCardsControl() => InitializeComponent();

    private DevicesViewModel? ViewModel => DataContext as DevicesViewModel;

    private void OnSharedDesktopTapped(object sender, TappedRoutedEventArgs e)
        => App.Current.SelectNav("screen");

    private void OnOpenTransfersTapped(object sender, TappedRoutedEventArgs e)
        => App.Current.SelectNav("transfers");

    // ---------------------------------------------------------------- 拖放

    private void OnFileTransferDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "发送到当前设备";
            e.DragUIOverride.IsCaptionVisible = true;
            DropHighlight.Visibility = Visibility.Visible;
            return;
        }

        e.AcceptedOperation = DataPackageOperation.None;
        DropHighlight.Visibility = Visibility.Collapsed;
    }

    private void OnFileTransferDragLeave(object sender, DragEventArgs e)
        => DropHighlight.Visibility = Visibility.Collapsed;

    private async void OnFileTransferDrop(object sender, DragEventArgs e)
    {
        DropHighlight.Visibility = Visibility.Collapsed;
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var deferral = e.GetDeferral();
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();

            // 文件夹与空路径也交给 ViewModel 判定，避免"拖了没反应"
            var paths = items.Select(item => item.Path).ToArray();
            if (ViewModel is { } viewModel)
            {
                await viewModel.SendFilesAsync(paths);
            }
        }
        catch (Exception exception)
        {
            ViewModel?.ReportError(exception);
        }
        finally
        {
            deferral.Complete();
        }
    }

    // ---------------------------------------------------------------- 选择文件

    private void OnPickFilesClick(object sender, RoutedEventArgs e) => _ = PickAndSendAsync();

    private async Task PickAndSendAsync()
    {
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                ViewMode = PickerViewMode.List,
            };
            picker.FileTypeFilter.Add("*");

            // 非打包 WinUI3：选择器必须挂到窗口句柄上
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Current.WindowHandle);

            var files = await picker.PickMultipleFilesAsync();
            if (files is null || files.Count == 0)
            {
                return;
            }

            if (ViewModel is { } viewModel)
            {
                await viewModel.SendFilesAsync(files.Select(file => file.Path).ToArray());
            }
        }
        catch (Exception exception)
        {
            ViewModel?.ReportError(exception);
        }
    }
}
