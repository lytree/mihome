using MiHome.HyperConnect.Mvvm;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace MiHome.HyperConnect.Views;

/// <summary>首页：本机名 + 两张功能卡片（复刻电脑管家首页，去掉换机助手/扫描/充电/加速/驱动管理）。</summary>
public sealed partial class HomePage : Page
{
    public HomePage()
    {
        ViewModel = new HomeViewModel();
        InitializeComponent();
    }

    public HomeViewModel ViewModel { get; }

    private void OnAboutClick(object sender, RoutedEventArgs e)
        => App.MainWindow?.SelectNav("settings");

    private void OnTransferTapped(object sender, TappedRoutedEventArgs e)
        => App.MainWindow?.SelectNav("transfers");

    private void OnSharedDesktopTapped(object sender, TappedRoutedEventArgs e)
        => App.MainWindow?.SelectNav("screen");
}

/// <summary>首页标题：本机名 + 的电脑（原版是「用户名的 型号」）。</summary>
public sealed class HomeViewModel : ObservableObject
{
    public string HostTitle { get; } = $"{Environment.MachineName} 的电脑";
}
