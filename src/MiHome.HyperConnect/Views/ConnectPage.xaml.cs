using MiHome.HyperConnect.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace MiHome.HyperConnect.Views;

/// <summary>「设备互联」页：复刻电脑管家的互联开关列表（开关直接落本地设置）。</summary>
public sealed partial class ConnectPage : Page
{
    public ConnectPage()
    {
        ViewModel = new ConnectSettingsViewModel();
        InitializeComponent();
    }

    public ConnectSettingsViewModel ViewModel { get; }

    private async void OnOpenOfficialClick(object sender, RoutedEventArgs e)
        => await Launcher.LaunchUriAsync(new Uri("https://www.mi.com"));
}
