using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views;

/// <summary>
/// 跨设备剪贴板页：HC <c>setFeatureSetting</c> 开关 + 生效状态 + 全局热键 + 托盘入口。
/// </summary>
public sealed partial class CapabilitiesPage : Page
{
    public CapabilitiesPage()
    {
        InitializeComponent();
        ViewModel = new CapabilitiesViewModel();
        Unloaded += OnUnloaded;
    }

    public CapabilitiesViewModel ViewModel { get; }

    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.Detach();
}
