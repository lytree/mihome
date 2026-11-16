using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml.Controls;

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
}
