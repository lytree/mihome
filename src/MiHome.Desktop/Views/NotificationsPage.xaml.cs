using MiHome.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views;

/// <summary>通知中心：最近的推送记录，点一条即标为已读。</summary>
public sealed partial class NotificationsPage : Page
{
    /// <summary>创建页面并订阅通知变化。</summary>
    public NotificationsPage()
    {
        InitializeComponent();
        Center.Changed += OnCenterChanged;
        Unloaded += OnUnloaded;
        RefreshEmptyState();
    }

    /// <summary>应用内通知中心。</summary>
    public NotificationCenter Center => App.Current.NotificationCenter;

    private void OnUnloaded(object sender, RoutedEventArgs e) => Center.Changed -= OnCenterChanged;

    private void OnCenterChanged() => RefreshEmptyState();

    private void RefreshEmptyState()
        => EmptyText.Visibility = Center.Entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnEntryTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: NotificationEntry entry })
        {
            Center.MarkRead(entry);
        }
    }

    private void OnMarkAllReadClick(object sender, RoutedEventArgs e) => Center.MarkAllRead();

    private void OnClearClick(object sender, RoutedEventArgs e) => Center.Clear();
}
