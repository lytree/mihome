using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views.Controls;

/// <summary>
/// 设置页「设备互联」区块：展示 HyperConnect 原生宿主、MiService 账号通道、
/// 互联隐私协议（真实提交给原生）与本地诊断（一键体检）。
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

    /// <summary>撤回协议是不可逆的外部动作，先弹确认框再提交。</summary>
    private async void OnWithdrawPrivacyClick(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "撤回互联隐私协议",
            Content = "撤回后原生宿主会停止互联数据处理，妙享桌面、小米互传等跨设备功能可能不可用。",
            PrimaryButtonText = "撤回",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.WithdrawPrivacyAsync();
        }
    }
}
