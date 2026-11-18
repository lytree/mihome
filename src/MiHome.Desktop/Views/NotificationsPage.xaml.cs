using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.Views;

/// <summary>「通知」页：应用内通知中心（定时 / 自动化 / 设备 / 互传）。</summary>
/// <remarks>
/// 进入页面即全部标为已读，所以「已读 / 未读」样式主要给页面打开期间新到的记录用。
/// 集合本身是常驻的 <see cref="NotificationCenter.Entries"/>，这里只订阅 <c>Changed</c> 维护空态。
/// </remarks>
public sealed partial class NotificationsPage : UserControl, IRefreshablePage
{
    private bool _loaded;

    /// <summary>创建通知页并订阅通知变化。</summary>
    public NotificationsPage()
    {
        InitializeComponent();

        // 页面没有自己的 ViewModel：绑定源就是通知中心本身
        DataContext = this;
        Center.Changed += OnCenterChanged;

        Loaded += OnLoaded;
        Unloaded += (_, _) => Detach();

        RefreshEmptyState();
    }

    /// <summary>应用内通知中心。</summary>
    public NotificationCenter Center => App.Current.NotificationCenter;

    /// <inheritdoc />
    public string PageTag => "notifications";

    /// <inheritdoc />
    public void Refresh()
    {
        Center.MarkAllRead();
        RefreshEmptyState();
    }

    /// <inheritdoc />
    public void Detach() => Center.Changed -= OnCenterChanged;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        Refresh();
    }

    private void OnCenterChanged() => RefreshEmptyState();

    private void RefreshEmptyState()
        => EmptyPanel.Visibility = Center.Entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnEntryClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is NotificationEntry entry)
        {
            Center.MarkRead(entry);
        }
    }

    private void OnMarkAllReadClick(object sender, RoutedEventArgs e) => Center.MarkAllRead();

    private void OnClearClick(object sender, RoutedEventArgs e) => Center.Clear();
}
