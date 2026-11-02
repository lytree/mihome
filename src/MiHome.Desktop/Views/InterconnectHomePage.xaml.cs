using MiHome.Desktop.Mvvm;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace MiHome.Desktop.Views;

/// <summary>首页：本机名 + 两张功能卡片（复刻电脑管家首页，去掉换机助手/扫描/充电/加速/驱动管理）。</summary>
public sealed partial class InterconnectHomePage : Page
{
    public InterconnectHomePage()
    {
        ViewModel = new InterconnectHomeViewModel();
        InitializeComponent();
    }

    public InterconnectHomeViewModel ViewModel { get; }

    private void OnAboutClick(object sender, RoutedEventArgs e)
        => App.Current.SelectNav("settings");

    private void OnTransferTapped(object sender, TappedRoutedEventArgs e)
        => App.Current.SelectNav("transfers");

    private void OnSharedDesktopTapped(object sender, TappedRoutedEventArgs e)
        => App.Current.SelectNav("screen");
}

/// <summary>首页标题：本机名 + 的电脑（原版是「用户名的 型号」）。</summary>
public sealed class InterconnectHomeViewModel : ObservableObject
{
    public string HostTitle { get; } = $"{Environment.MachineName} 的电脑";
}
