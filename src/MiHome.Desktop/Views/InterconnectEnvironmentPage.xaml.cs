using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views;

/// <summary>「运行环境」页：小米电脑管家安装 / 宿主 / 服务监测、防火墙入向放行、检查更新与官方卸载入口。</summary>
public sealed partial class InterconnectEnvironmentPage : Page
{
    public InterconnectEnvironmentPage()
    {
        InitializeComponent();
        ViewModel = new InterconnectEnvironmentViewModel();
        Loaded += (_, _) => ViewModel.Attach();
        Unloaded += (_, _) => ViewModel.Detach();
    }

    public InterconnectEnvironmentViewModel ViewModel { get; }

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

    /// <summary>以管理员权限重启：确认后拉起提权实例，再让当前进程正常退出（见 <see cref="ElevatedRelaunch"/>）。</summary>
    private async void OnRestartElevatedClick(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "以管理员权限重启",
            Content = "程序会先退出，再以管理员权限重新打开（会弹一次 UAC），窗口消失几秒属正常；"
                      + "设置、登录态与互联会话都会自动恢复。\n\n"
                      + "提示：管理员权限运行时，从资源管理器把文件拖进窗口会被系统（UIPI）拦掉，小米互传请用「选择文件」。",
            PrimaryButtonText = "重启",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        if (ViewModel.TryRestartElevated())
        {
            App.Current.ExitApplication();
        }
    }
}
