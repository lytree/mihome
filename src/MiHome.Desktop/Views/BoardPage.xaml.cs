using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace MiHome.Desktop.Views;

/// <summary>快捷控制面板 / 桌面挂件的内容页。</summary>
public sealed partial class BoardPage : Page
{
    private bool _collapsed;

    /// <summary>创建内容页。</summary>
    public BoardPage(DeviceHub hub, AppSettings settings, DispatcherQueue dispatcher)
    {
        InitializeComponent();
        ViewModel = new BoardViewModel(hub, settings, dispatcher);

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>视图模型。</summary>
    public BoardViewModel ViewModel { get; }

    /// <summary>可拖动的标题区域（窗口用它做自定义标题栏）。</summary>
    public FrameworkElement DragRegionElement => DragRegion;

    /// <summary>收起状态变化（由窗口调整高度）。</summary>
    public event Action<bool>? CollapseChanged;

    /// <summary>请求隐藏窗口。</summary>
    public event Action? HideRequested;

    /// <summary>请求回到主窗口。</summary>
    public event Action? OpenMainRequested;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.Attach();
        await ViewModel.LoadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.Detach();

    private void OnCollapseClick(object sender, RoutedEventArgs e)
    {
        _collapsed = !_collapsed;
        ContentPanel.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
        CollapseChanged?.Invoke(_collapsed);
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadAsync(force: true);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => HideRequested?.Invoke();

    private void OnOpenMainClick(object sender, RoutedEventArgs e) => OpenMainRequested?.Invoke();

    private async void OnSceneClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SceneTileViewModel scene })
        {
            return;
        }

        await ViewModel.RunSceneAsync(scene);
    }

    private async void OnEditClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadAsync();
        var selectable = await ViewModel.GetSelectableDevicesAsync();

        var checkedIds = new HashSet<string>(ViewModel.PinnedDevices, StringComparer.Ordinal);

        var panel = new StackPanel { Spacing = 6 };
        foreach (var (did, name) in selectable)
        {
            panel.Children.Add(new CheckBox
            {
                Content = name,
                Tag = did,
                IsChecked = checkedIds.Contains(did),
                MinWidth = 220,
            });
        }

        if (panel.Children.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = "没有可放在挂件上的设备" });
        }

        var hint = new TextBlock
        {
            Text = "不选任何设备时，挂件自动显示前 12 台可控制的设备。",
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 260,
            Style = Application.Current.Resources["CaptionStyle"] as Style,
        };

        var dialog = new ContentDialog
        {
            Title = "挂件显示哪些设备",
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            MaxWidth = 340,
            XamlRoot = XamlRoot,
            Content = new StackPanel
            {
                Spacing = 8,
                MaxHeight = 360,
                Children =
                {
                    hint,
                    new ScrollViewer
                    {
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        Content = panel,
                    },
                },
            },
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var selected = panel.Children
            .OfType<CheckBox>()
            .Where(box => box.IsChecked == true)
            .Select(box => box.Tag as string)
            .Where(did => did is not null)
            .Select(did => did!)
            .ToList();

        ViewModel.SetPinnedDevices(selected);
    }
}
