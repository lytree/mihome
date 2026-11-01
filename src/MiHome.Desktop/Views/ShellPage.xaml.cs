using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views;

/// <summary>主壳：左侧导航 + 内容 Frame。</summary>
public sealed partial class ShellPage : Page
{
    /// <summary>创建主壳。</summary>
    public ShellPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 详情页要用它跳转，放进 App 让页面之间不必互相持有引用
        App.Current.ShellFrame = ContentFrame;

        if (Nav.MenuItems.FirstOrDefault() is NavigationViewItem first)
        {
            Nav.SelectedItem = first;
        }
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem item || item.Tag is not string tag)
        {
            return;
        }

        var pageType = tag switch
        {
            "scenes" => typeof(ScenesPage),
            "settings" => typeof(SettingsPage),
            _ => typeof(DevicesPage),
        };

        if (ContentFrame.CurrentSourcePageType == pageType)
        {
            return;
        }

        ContentFrame.Navigate(pageType);
    }
}
