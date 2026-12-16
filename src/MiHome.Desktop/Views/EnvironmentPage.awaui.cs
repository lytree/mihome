using System.ComponentModel;
using System.Windows.Input;
using AwAUI.UI;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>「运行环境」页：小米电脑管家检测、宿主 / 服务状态、运行管理、防火墙放行与提权。</summary>
/// <remarks>
/// 所有检测、启停、防火墙与提权动作都交给 <see cref="InterconnectEnvironmentViewModel"/>；
/// 页面只负责命令调用、卸载 / 提权重启的二次确认。
/// </remarks>
public partial class EnvironmentPage : AwAUI.UI.Component, IRefreshablePage
{
    private readonly State<int> _rev = new(0);
    private bool _mounted;

    /// <summary>页面 ViewModel。</summary>
    public InterconnectEnvironmentViewModel ViewModel { get; } = new();

    /// <inheritdoc />
    public string PageTag => "environment";

    protected override void OnMount()
    {
        _mounted = true;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        UiTheme.Changed += OnThemeChanged;
        ViewModel.Attach();
    }

    protected override void OnUnmount() => Detach();

    /// <inheritdoc />
    public void Refresh() => _ = ViewModel.RefreshEnvironmentAsync();

    /// <inheritdoc />
    public void Detach()
    {
        if (!_mounted)
        {
            return;
        }

        _mounted = false;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        UiTheme.Changed -= OnThemeChanged;
        ViewModel.Detach();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) => _rev.Value++;

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        IconLoader.ClearCache();
        _rev.Value++;
    }

    private void RunCommand(ICommand? command)
    {
        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
        }
    }

    private async Task OnRestartElevatedClickAsync()
    {
        var confirmed = await DialogService.ConfirmAsync(
            "以管理员权限重启",
            "程序会先退出，再以管理员权限重新打开（会弹一次 UAC），窗口消失几秒属正常。设置、登录态与互联会话都会自动恢复。\n\n"
            + "提示：管理员权限运行时，从资源管理器把文件拖进窗口会被系统拦掉，小米互传请用「选择文件」。",
            "重启",
            "取消").ConfigureAwait(true);

        if (!confirmed)
        {
            return;
        }

        if (ViewModel.TryRestartElevated())
        {
            App.Current.ExitApplication();
        }
    }

    private async Task OnUninstallHyperConnectClickAsync()
    {
        var confirmed = await DialogService.ConfirmAsync(
            "卸载小米互联服务",
            "将启动小米互联服务（HyperConnect）自带的官方卸载程序，并在弹出的窗口中完成卸载。",
            "启动卸载",
            "取消").ConfigureAwait(true);

        if (confirmed)
        {
            await ViewModel.UninstallHyperConnectAsync().ConfigureAwait(true);
        }
    }

    private async Task OnUninstallAiServiceClickAsync()
    {
        var confirmed = await DialogService.ConfirmAsync(
            "卸载 AIService",
            "将启动 AIService 自带的官方卸载程序，并在弹出的窗口中完成卸载。",
            "启动卸载",
            "取消").ConfigureAwait(true);

        if (confirmed)
        {
            await ViewModel.UninstallAiServiceAsync().ConfigureAwait(true);
        }
    }
}
