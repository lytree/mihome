using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace MiHome.Desktop.Views;

/// <summary>设备列表页：按房间分组，卡片上直接开关，点开进详情。</summary>
public sealed partial class DevicesPage : Page
{
    private readonly DispatcherTimer _refreshTimer = new();

    /// <summary>创建页面。</summary>
    public DevicesPage()
    {
        InitializeComponent();

        var app = App.Current;
        ViewModel = new DevicesPageViewModel(app.Hub, app.Settings, DispatcherQueue);

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>视图模型。</summary>
    public DevicesPageViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadAsync(force: false);

        var seconds = App.Current.Settings.RefreshSeconds;
        if (seconds > 0)
        {
            _refreshTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(seconds, 15, 3600));
            _refreshTimer.Tick += OnRefreshTick;
            _refreshTimer.Start();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _refreshTimer.Stop();
        _refreshTimer.Tick -= OnRefreshTick;
        ViewModel.Detach();
    }

    private async void OnRefreshTick(object? sender, object e) => await ViewModel.RefreshValuesAsync();

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await ViewModel.LoadAsync(force: true);

    /// <summary>空态里的登录入口：和启动时同一层扫码对话框。</summary>
    private void OnSignInClick(object sender, RoutedEventArgs e) => App.Current.ShowLogin();

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            ViewModel.SearchText = sender.Text;
        }
    }

    private void OnAllRoomsClick(object sender, RoutedEventArgs e) => ViewModel.SelectAllRooms();

    private void OnRoomTagClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: RoomTagViewModel tag })
        {
            ViewModel.SelectRoom(tag.Name);
        }
    }

    private void OnRoomTagsReordered(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        // ListView 已经把 RoomTags 集合调整成拖拽后的顺序，这里落盘
        ViewModel.SaveRoomOrder();
    }

    private void OnTileTapped(object sender, TappedRoutedEventArgs e)
    {
        // 点到开关时不跳转，否则「关灯」会顺手把详情页也打开
        if (e.OriginalSource is DependencyObject source && HasAncestor<ToggleSwitch>(source))
        {
            return;
        }

        if (sender is FrameworkElement { DataContext: DeviceTileViewModel tile })
        {
            App.Current.ShellFrame?.Navigate(typeof(DeviceDetailPage), tile.Did);
        }
    }

    private static bool HasAncestor<T>(DependencyObject node)
        where T : DependencyObject
    {
        for (var current = node; current is not null; current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current))
        {
            if (current is T)
            {
                return true;
            }
        }

        return false;
    }
}
