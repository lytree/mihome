using MiHome.HyperConnect.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MiHome.HyperConnect.Views;

/// <summary>
/// 电脑管家能力页：按导航参数在同一页面内切换「屏幕扩展 / 键鼠共享 / 跨设备剪贴板」三个分区。
/// </summary>
public sealed partial class CapabilitiesPage : Page
{
    public CapabilitiesPage()
    {
        InitializeComponent();
        ViewModel = new CapabilitiesViewModel();
        Unloaded += OnUnloaded;
        _ = ViewModel.RefreshAsync();
    }

    public CapabilitiesViewModel ViewModel { get; }

    /// <summary>导航参数为功能分区：extension / keyboard / clipboard。</summary>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var section = e.Parameter as string ?? "extension";
        ViewModel.SetSection(section);
        ApplySectionIcon(section);
    }

    /// <summary>侧栏在同一页面内切换分区时由 MainWindow 直接调用。</summary>
    public void ShowSection(string section)
    {
        ViewModel.SetSection(section);
        ApplySectionIcon(section);
    }

    /// <summary>页头图标跟随分区（Segoe Fluent Icons 字形）。</summary>
    private void ApplySectionIcon(string section)
        => SectionIcon.Glyph = section switch
        {
            "keyboard" => "\uE765",
            "clipboard" => "\uE8BD",
            _ => "\uE740",
        };

    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.Detach();
}
