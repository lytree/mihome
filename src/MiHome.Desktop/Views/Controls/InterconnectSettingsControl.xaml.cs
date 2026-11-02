using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views.Controls;

/// <summary>设置页里的「设备互联」分区：账号、互联功能开关、数据来源与环境自检。</summary>
public sealed partial class InterconnectSettingsControl : UserControl
{
    /// <summary>创建设置分区。</summary>
    public InterconnectSettingsControl()
    {
        InitializeComponent();
        ViewModel = new InterconnectSettingsViewModel();
        _ = ViewModel.RefreshAsync();
    }

    /// <summary>分区 ViewModel（XAML 的 x:Bind 数据源）。</summary>
    public InterconnectSettingsViewModel ViewModel { get; }

    private async void OnPickSaveDirectoryClick(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Current.WindowHandle);

        var folder = await picker.PickSingleFolderAsync();
        if (folder is null)
        {
            return;
        }

        await ViewModel.SetSaveDirectoryAsync(folder.Path);
    }
}
