using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views.Controls;

/// <summary>
/// 设置页「设备互联」区块：只展示 HyperConnect 原生宿主、MiService 账号通道与本地诊断状态。
/// </summary>
public sealed partial class InterconnectSettingsControl : UserControl
{
    public InterconnectSettingsControl()
    {
        InitializeComponent();
        ViewModel = new InterconnectSettingsViewModel();
    }

    public InterconnectSettingsViewModel ViewModel { get; }
}
