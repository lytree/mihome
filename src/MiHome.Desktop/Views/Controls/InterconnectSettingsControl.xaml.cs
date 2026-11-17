using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace MiHome.Desktop.Views.Controls;

/// <summary>
/// 设置页「设备互联」区块：展示小米电脑管家后端状态、宿主位置与互传目录。
/// </summary>
public sealed partial class InterconnectSettingsControl : UserControl
{
    public InterconnectSettingsControl()
    {
        InitializeComponent();
        ViewModel = new InterconnectSettingsViewModel();
        Loaded += (_, _) => ViewModel.Attach();
        Unloaded += (_, _) => ViewModel.Detach();
    }

    public InterconnectSettingsViewModel ViewModel { get; }

    /// <summary>选一个目录作为互传接收目录（XPM <c>midrop.setDownloadFolder</c>）。</summary>
    private async void OnChangeReceiveFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FolderPicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads,
            };

            picker.FileTypeFilter.Add("*");

            // 非打包应用必须把选择器绑到主窗口，否则直接抛异常
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Current.WindowHandle);

            var folder = await picker.PickSingleFolderAsync();
            if (folder is null)
            {
                return;
            }

            await ViewModel.SetReceiveFolderAsync(folder.Path);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"选择接收目录失败：{ex.Message}");
        }
    }
}
