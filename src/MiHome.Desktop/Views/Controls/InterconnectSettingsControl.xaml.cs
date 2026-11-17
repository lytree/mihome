using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml;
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

    /// <summary>清理前二次确认：只启动官方卸载程序，不做文件删除。</summary>
    private async void OnUninstallHyperConnectClick(object sender, RoutedEventArgs e)
        => await ConfirmAndUninstallAsync(
            "卸载小米互联服务",
            "将调用「小米互联服务」（HyperConnect）自带的官方卸载程序，需要管理员授权。\n"
            + "卸载会移除它自己的服务与登录自启，不影响小米电脑管家的设备互联。",
            ViewModel.UninstallHyperConnectAsync);

    private async void OnUninstallAiServiceClick(object sender, RoutedEventArgs e)
        => await ConfirmAndUninstallAsync(
            "卸载 AIService",
            "将调用 AIService 自带的官方卸载程序，需要管理员授权。\n"
            + "卸载后小米电脑管家的 AI 搜索等功能不可用，不影响设备互联。",
            ViewModel.UninstallAiServiceAsync);

    private async Task ConfirmAndUninstallAsync(string title, string message, Func<Task> uninstall)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = message,
            PrimaryButtonText = "继续卸载",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await uninstall();
        }
    }
}
