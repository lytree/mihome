using System.Windows;
using System.Windows.Controls;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>「运行环境」页：小米电脑管家检测、宿主 / 服务状态、运行管理、防火墙放行与提权。</summary>
/// <remarks>
/// 与控制中心里的 <see cref="EnvironmentView"/> 共用 <see cref="InterconnectEnvironmentViewModel"/>，
/// 差别只在宽度与卡片排布（这里两列，主窗口宽度足够）；所有启停、防火墙与提权动作都交给 ViewModel，
/// 页面自身只负责「以管理员权限重启」的二次确认与退出。
/// </remarks>
public sealed partial class InterconnectEnvironmentPage : UserControl, IRefreshablePage
{
    public InterconnectEnvironmentPage()
    {
        InitializeComponent();
        ViewModel = new InterconnectEnvironmentViewModel();
        DataContext = ViewModel;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>页面 ViewModel。</summary>
    public InterconnectEnvironmentViewModel ViewModel { get; }

    /// <inheritdoc />
    public string PageTag => "environment";

    /// <inheritdoc />
    public void Refresh() => _ = ViewModel.RefreshEnvironmentAsync();

    /// <inheritdoc />
    public void Detach() => ViewModel.Detach();

    private void OnLoaded(object sender, RoutedEventArgs e) => ViewModel.Attach();

    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.Detach();

    /// <summary>以管理员权限重启：确认后拉起提权实例并退出当前进程（提权逻辑全在 ViewModel / ElevatedRelaunch）。</summary>
    private void OnRestartElevatedClick(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(
            "程序会先退出，再以管理员权限重新打开（会弹一次 UAC），窗口消失几秒属正常。"
            + "设置、登录态与互联会话都会自动恢复。\n\n"
            + "提示：管理员权限运行时，从资源管理器把文件拖进窗口会被系统拦掉，小米互传请用「选择文件」。",
            "以管理员权限重启",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        if (ViewModel.TryRestartElevated())
        {
            App.Current.ExitApplication();
        }
    }
}
