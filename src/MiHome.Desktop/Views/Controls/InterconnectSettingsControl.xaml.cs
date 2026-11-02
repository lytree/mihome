using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views.Controls;

/// <summary>设置页里的「设备互联」分区：账号、互联功能开关、数据来源与环境自检。</summary>
public sealed partial class InterconnectSettingsControl : UserControl
{
    private bool _watchingAccountChannel;

    /// <summary>创建设置分区。</summary>
    public InterconnectSettingsControl()
    {
        InitializeComponent();
        ViewModel = new InterconnectSettingsViewModel();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _ = ViewModel.RefreshAsync();
    }

    /// <summary>分区 ViewModel（XAML 的 x:Bind 数据源）。</summary>
    public InterconnectSettingsViewModel ViewModel { get; }

    /// <summary>进可视树才开始盯账号通道，避免页面没显示时白白刷新。</summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_watchingAccountChannel)
        {
            return;
        }

        AppServices.Accounts.Pipe.ConnectionChanged += OnAccountChannelChanged;
        _watchingAccountChannel = true;
        ViewModel.RefreshMiServiceStatus();
    }

    /// <summary>离开页面就退订：ViewModel 随控件重建，别让管道事件一直握着旧实例。</summary>
    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (!_watchingAccountChannel)
        {
            return;
        }

        AppServices.Accounts.Pipe.ConnectionChanged -= OnAccountChannelChanged;
        _watchingAccountChannel = false;
    }

    private void OnAccountChannelChanged(bool connected)
        => AppServices.Post(ViewModel.RefreshMiServiceStatus);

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
