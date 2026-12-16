using System.Windows;
using System.Windows.Controls;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>妙享桌面子页：目标设备与状态、打开 / 断开 / 激活与最近应用；设置项在「设置」页。</summary>
/// <remarks>
/// 设备、状态与最近应用全部来自 <see cref="ScreenViewModel"/>；
/// 控制栏位置、标题栏 / 任务栏入口与快捷键已归到「设置 → 妙享桌面」，本页只留一句指引。
/// 本类只做首次刷新、最近应用图标的按需解码与卸载时的摘订。
/// 既是控制中心的子页，也是主窗口的独立导航页（<see cref="IRefreshablePage"/>）。
/// </remarks>
public sealed partial class ScreenView : UserControl, IRefreshablePage
{
    /// <summary>创建妙享桌面页。</summary>
    public ScreenView()
    {
        InitializeComponent();
        ViewModel = new ScreenViewModel();
        DataContext = ViewModel;

        Unloaded += OnUnloaded;
        Loaded += OnLoaded;

        _ = ViewModel.RefreshAsync();
    }

    /// <summary>妙享桌面 ViewModel。</summary>
    public ScreenViewModel ViewModel { get; }

    /// <inheritdoc />
    public string PageTag => "screen";

    /// <inheritdoc />
    public void Refresh() => _ = ViewModel.RefreshAsync();

    /// <inheritdoc />
    public void Detach() => ViewModel.Detach();

    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.Detach();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 主窗口的「妙享桌面」页只保留设置与最近应用；共享控制在控制中心子页
        ScreenControlCard.Visibility = Window.GetWindow(this) is ControlCenterWindow
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <summary>列表项进树时补一次图标解码（<c>iconUrl</c> 是裸 base64，只解一次）。</summary>
    private void OnRecentAppLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: RecentAppItem item })
        {
            _ = item.EnsureIconAsync();
        }
    }
}
