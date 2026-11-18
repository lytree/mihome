using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>「场景」页：一键执行米家 App 里的手动场景。</summary>
/// <remarks>
/// 场景属于米家账号，未登录时只给登录入口：这里不调 <see cref="ScenesPageViewModel.LoadAsync"/>，
/// 避免用空账号去请求场景目录。
/// </remarks>
public sealed partial class ScenesPage : UserControl, IRefreshablePage
{
    private bool _loaded;

    /// <summary>创建场景页。</summary>
    public ScenesPage()
    {
        InitializeComponent();

        ViewModel = new ScenesPageViewModel(App.Current.Hub);
        DataContext = ViewModel;

        App.Current.AuthChanged += OnAuthChanged;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Loaded += OnLoaded;
        Unloaded += (_, _) => Detach();

        UpdateSignedIn();
    }

    /// <summary>页面 ViewModel。</summary>
    public ScenesPageViewModel ViewModel { get; }

    /// <inheritdoc />
    public string PageTag => "scenes";

    /// <inheritdoc />
    public void Refresh()
    {
        UpdateSignedIn();
        if (App.Current.Hub.HasCredentials)
        {
            _ = ViewModel.LoadAsync(force: true);
        }
    }

    /// <inheritdoc />
    public void Detach()
    {
        App.Current.AuthChanged -= OnAuthChanged;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 页面实例只进一次内容宿主：重复 Loaded 不重复拉场景
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        UpdateSignedIn();

        if (App.Current.Hub.HasCredentials)
        {
            await ViewModel.LoadAsync(force: false);
        }
    }

    private void OnAuthChanged(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Refresh));

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ScenesPageViewModel.EmptyVisibility))
        {
            UpdateSignedIn();
        }
    }

    /// <summary>未登录时隐藏场景网格、状态行与空态，只留登录卡片。</summary>
    private void UpdateSignedIn()
    {
        var signedIn = App.Current.Hub.HasCredentials;

        SignedOutPanel.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
        SceneList.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        EmptyPanel.Visibility = signedIn ? ViewModel.EmptyVisibility : Visibility.Collapsed;
        RefreshButton.IsEnabled = signedIn;
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => Refresh();

    private void OnSignInClick(object sender, RoutedEventArgs e) => App.Current.ShowLogin();

    private async void OnRunClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SceneTileViewModel scene })
        {
            await ViewModel.RunAsync(scene);
        }
    }
}
