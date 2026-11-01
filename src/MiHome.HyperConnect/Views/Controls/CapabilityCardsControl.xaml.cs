using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace MiHome.HyperConnect.Views.Controls;

/// <summary>互联页右侧的三张能力卡片：小米互传 / 妙享桌面 / 网络协同。</summary>
public sealed partial class CapabilityCardsControl : UserControl
{
    public CapabilityCardsControl() => InitializeComponent();

    private void OnFileTransferTapped(object sender, TappedRoutedEventArgs e)
        => App.MainWindow?.SelectNav("transfers");

    private void OnSharedDesktopTapped(object sender, TappedRoutedEventArgs e)
        => App.MainWindow?.SelectNav("screen");

    private void OnScreenExtensionTapped(object sender, TappedRoutedEventArgs e)
        => App.MainWindow?.SelectNav("extension");
}
