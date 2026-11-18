using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>「设备」页：按房间分组的米家设备卡片，卡片上可直接开关，点开进详情。</summary>
public sealed partial class DevicesPage : UserControl, IRefreshablePage
{
    private bool _loaded;

    /// <summary>创建设备列表页。</summary>
    public DevicesPage()
    {
        InitializeComponent();

        var app = App.Current;
        ViewModel = new DevicesPageViewModel(app.Hub, app.Settings, app.Ui);
        DataContext = ViewModel;

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>页面 ViewModel（登录态变化后由主窗口直接触发重读）。</summary>
    public DevicesPageViewModel ViewModel { get; }

    /// <inheritdoc />
    public string PageTag => "devices";

    /// <inheritdoc />
    public void Refresh() => _ = ReloadAsync(force: true);

    /// <inheritdoc />
    public void Detach()
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.Detach();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 页面实例只进一次内容宿主：重复 Loaded 不重复拉设备
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        await ReloadAsync(force: false);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Detach();

    private async Task ReloadAsync(bool force)
    {
        try
        {
            await ViewModel.LoadAsync(force);
        }
        finally
        {
            UpdateState();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DevicesPageViewModel.IsEmpty)
            or nameof(DevicesPageViewModel.Status)
            or nameof(DevicesPageViewModel.IsAllRoomsSelected))
        {
            UpdateState();
        }
    }

    /// <summary>登录态、空态与摘要都跟着 ViewModel 的最新一轮结果走。</summary>
    private void UpdateState()
    {
        var signedOut = ViewModel.SignInVisibility == Visibility.Visible;
        var isEmpty = ViewModel.IsEmpty;

        SignedOutPanel.Visibility = signedOut ? Visibility.Visible : Visibility.Collapsed;
        EmptyPanel.Visibility = !signedOut && isEmpty ? Visibility.Visible : Visibility.Collapsed;

        // 房间标签只在「有设备可筛」时露出；某个房间恰好为空时仍保留，用户才能切回去
        RoomChipBar.Visibility = signedOut || ViewModel.TotalCount == 0
            ? Visibility.Collapsed
            : Visibility.Visible;

        var tiles = ViewModel.Groups.SelectMany(group => group.Devices).ToList();
        SummaryText.Text = signedOut || tiles.Count == 0
            ? string.Empty
            : $"共 {tiles.Count} 台 · 在线 {tiles.Count(tile => tile.Online)}";
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await ReloadAsync(force: true);

    private void OnSignInClick(object sender, RoutedEventArgs e) => App.Current.ShowLogin();

    private void OnAllRoomsClick(object sender, RoutedEventArgs e)
    {
        ViewModel.SelectAllRooms();
        UpdateState();
    }

    private void OnRoomChipClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: RoomTagViewModel tag })
        {
            ViewModel.SelectRoom(tag.Name);
            UpdateState();
        }
    }

    private void OnTileClick(object sender, MouseButtonEventArgs e)
    {
        // 点到开关时不跳转，否则「关灯」会顺手把详情页也打开
        if (e.OriginalSource is DependencyObject source && HasAncestor<CheckBox>(source))
        {
            return;
        }

        if (sender is FrameworkElement { DataContext: DeviceTileViewModel tile })
        {
            App.Current.Window.ShowDeviceDetail(tile.Did, tile.Name);
        }
    }

    private static bool HasAncestor<T>(DependencyObject node)
        where T : DependencyObject
    {
        DependencyObject? current = node;
        while (current is not null)
        {
            if (current is T)
            {
                return true;
            }

            // 文本命中的原始源可能不是 Visual（Run 等内容元素），统一按各自的树上溯
            current = current is Visual
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }
}
