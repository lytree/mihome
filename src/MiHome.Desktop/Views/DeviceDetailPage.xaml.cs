using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>控件形态 → 可见性：同一个行模板里只显示与 <see cref="ControlKind"/> 对应的那一个控件。</summary>
public sealed class ControlKindVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is ControlKind kind
           && parameter is string name
           && Enum.TryParse<ControlKind>(name, out var expected)
           && kind == expected
            ? Visibility.Visible
            : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>趋势曲线的 <see cref="Color"/> → 画刷（图例色块用）。</summary>
public sealed class ColorToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Color color ? new SolidColorBrush(color) : Brushes.Transparent;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>设备详情页：按 MIoT-Spec 现画属性控件，动作与历史曲线一页看全。</summary>
public sealed partial class DeviceDetailPage : UserControl, IRefreshablePage
{
    private readonly string _did;

    /// <summary>创建详情页（<paramref name="name"/> 只是入口提示，显示名以读到的设备信息为准）。</summary>
    public DeviceDetailPage(string did, string? name = null)
    {
        InitializeComponent();

        _did = did;
        ViewModel = new DeviceDetailViewModel(App.Current.Hub);
        Trend = new DeviceTrendViewModel(App.Current.Hub);
        DataContext = ViewModel;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;

        // 滑块拖拽松手才写云端：拖动过程中一次只更新数值文本
        AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(OnNumberDragCompleted));
    }

    /// <summary>详情页 ViewModel。</summary>
    public DeviceDetailViewModel ViewModel { get; }

    /// <summary>趋势区 ViewModel（历史采样由后台定时写入）。</summary>
    public DeviceTrendViewModel Trend { get; }

    /// <inheritdoc />
    public string PageTag => "device-detail";

    /// <inheritdoc />
    public void Refresh() => _ = ReloadAsync();

    /// <inheritdoc />
    public void Detach() => App.Current.Hub.ValueChanged -= OnHubValueChanged;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.Current.Hub.ValueChanged -= OnHubValueChanged;
        App.Current.Hub.ValueChanged += OnHubValueChanged;
        await ReloadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Detach();

    private async Task ReloadAsync()
    {
        try
        {
            await ViewModel.LoadAsync(_did, refresh: true);
        }
        finally
        {
            Trend.Load(_did);
            Chart.SetSeries(Trend.ChartSeries);
            ActionsPanel.Visibility = ViewModel.Actions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            NoSpecPanel.Visibility = !ViewModel.HasSpec && ViewModel.SpecError is not null
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void OnBackClick(object sender, RoutedEventArgs e) => App.Current.Window.BackToDevices();

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await ReloadAsync();

    private async void OnActionClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ActionRowViewModel action })
        {
            await ViewModel.RunActionAsync(action);
        }
    }

    /// <summary>滑块松手或键盘改完才写云端：拖动过程中一次只更新数值文本。</summary>
    private async void OnNumberCommit(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ControlRowViewModel row)
        {
            await row.CommitNumberAsync();
        }
    }

    /// <summary>拖拽松手：从被拖的 Thumb 往上找所属的属性行再提交。</summary>
    private void OnNumberDragCompleted(object? sender, DragCompletedEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && FindRow(source) is { Kind: ControlKind.Number, Writable: true } row)
        {
            _ = row.CommitNumberAsync();
        }
    }

    private static ControlRowViewModel? FindRow(DependencyObject node)
    {
        DependencyObject? current = node;
        while (current is not null)
        {
            if (current is FrameworkElement { DataContext: ControlRowViewModel row })
            {
                return row;
            }

            current = current is Visual
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private void OnTrendWindowClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag })
        {
            return;
        }

        var window = tag switch
        {
            "6" => Trend.Windows[0],
            "24" => Trend.Windows[1],
            "168" => Trend.Windows[2],
            _ => null,
        };

        if (window is null || ReferenceEquals(window, Trend.SelectedWindow))
        {
            return;
        }

        Trend.SelectedWindow = window;
        Trend.Load(_did);
        Chart.SetSeries(Trend.ChartSeries);
    }

    private void OnHubValueChanged(object? sender, DeviceValueEventArgs e)
    {
        if (!string.Equals(e.Did, _did, StringComparison.Ordinal))
        {
            return;
        }

        App.Current.Ui.TryEnqueue(() => ViewModel.FindRow(e.Siid, e.Piid)?.RefreshValue(e.Value));
    }

    private void OnRenameClick(object sender, RoutedEventArgs e)
    {
        RenameBox.Text = ViewModel.Name;
        RenamePanel.Visibility = Visibility.Visible;
        RenameBox.Focus();
        RenameBox.SelectAll();
    }

    private void OnRenameSave(object sender, RoutedEventArgs e)
    {
        ViewModel.Rename(RenameBox.Text);
        RenamePanel.Visibility = Visibility.Collapsed;
    }

    private void OnRenameReset(object sender, RoutedEventArgs e)
    {
        ViewModel.Rename(null);
        RenamePanel.Visibility = Visibility.Collapsed;
    }

    private void OnRenameCancel(object sender, RoutedEventArgs e) => RenamePanel.Visibility = Visibility.Collapsed;
}
