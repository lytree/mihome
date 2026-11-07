using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views;

/// <summary>「设备互联」页：左侧设备面板 + 右侧能力卡片。</summary>
public sealed partial class InterconnectDevicesPage : Page
{
    public InterconnectDevicesPage()
    {
        ViewModel = new DevicesViewModel();
        InitializeComponent();

        // 子控件用经典绑定，页面把 VM 放到 DataContext 上即可
        DataContext = ViewModel;

        Unloaded += OnUnloaded;
        _ = ViewModel.RefreshAsync();
        // 右侧「妙享桌面 / 最近应用」卡片的状态自己拉一次（设备列表、桌面状态、最近应用）
        _ = ViewModel.Screen.RefreshAsync();
    }

    public DevicesViewModel ViewModel { get; }

    private bool _isNarrowLayout;

    /// <summary>
    /// 宽度不足时把右栏能力卡片切到下方堆叠，固定 384 宽不再挤压左侧设备面板。
    /// 这里的 ActualWidth 是 ScaleHost 换算后的有效布局宽度，所以断点与界面缩放倍数无关。
    /// </summary>
    private void OnContentGridSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 800;
        if (narrow == _isNarrowLayout)
        {
            return;
        }

        _isNarrowLayout = narrow;
        if (narrow)
        {
            CardsColumn.Width = new GridLength(0);
            PanelHost.SetValue(Grid.RowSpanProperty, 1);
            CardsHost.SetValue(Grid.ColumnProperty, 0);
            CardsHost.SetValue(Grid.RowProperty, 1);
            CardsHost.SetValue(Grid.RowSpanProperty, 1);
        }
        else
        {
            CardsColumn.Width = new GridLength(384);
            PanelHost.SetValue(Grid.RowSpanProperty, 2);
            CardsHost.SetValue(Grid.ColumnProperty, 1);
            CardsHost.SetValue(Grid.RowProperty, 0);
            CardsHost.SetValue(Grid.RowSpanProperty, 2);
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        // 概览页每次导航都是新实例，卸载时把三个 VM 的事件订阅/轮询都摘掉，避免累积
        ViewModel.Detach();
        ViewModel.Screen.Detach();
        ViewModel.Transfers.Detach();
    }
}
