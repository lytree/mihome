using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MiHome.Desktop.Views;

/// <summary>场景页：一键执行米家 App 里的手动场景。</summary>
public sealed partial class ScenesPage : Page
{
    /// <summary>创建页面。</summary>
    public ScenesPage()
    {
        InitializeComponent();
        ViewModel = new ScenesPageViewModel(App.Current.Hub);
    }

    /// <summary>视图模型。</summary>
    public ScenesPageViewModel ViewModel { get; }

    /// <inheritdoc />
    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.LoadAsync(force: false);
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await ViewModel.LoadAsync(force: true);

    private async void OnRunClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SceneTileViewModel scene })
        {
            await ViewModel.RunAsync(scene);
        }
    }
}
