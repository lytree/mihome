using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace MiHome.Desktop.Views.Controls;

/// <summary>互联页右侧的能力卡片：小米互传 / 妙享桌面。</summary>
public sealed partial class CapabilityCardsControl : UserControl
{
    public CapabilityCardsControl() => InitializeComponent();

    private void OnFileTransferTapped(object sender, TappedRoutedEventArgs e)
        => App.Current.SelectNav("transfers");

    private void OnSharedDesktopTapped(object sender, TappedRoutedEventArgs e)
        => App.Current.SelectNav("screen");
}
