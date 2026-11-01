using MiHome.HyperConnect.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.HyperConnect.Views;

/// <summary>「设备互联」页：左侧设备面板 + 右侧能力卡片（复刻电脑管家互联页）。</summary>
public sealed partial class DevicesPage : Page
{
    public DevicesPage()
    {
        ViewModel = new DevicesViewModel();
        InitializeComponent();

        // 子控件用经典绑定，页面把 VM 放到 DataContext 上即可
        DataContext = ViewModel;

        Unloaded += OnUnloaded;
        _ = ViewModel.RefreshAsync();
    }

    public DevicesViewModel ViewModel { get; }

    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.Detach();
}
