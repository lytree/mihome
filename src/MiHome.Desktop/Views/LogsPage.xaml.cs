using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>「日志」页：查看运行日志，用于排障设备控制与设备互联的请求、回执与失败原因。</summary>
/// <remarks>
/// 列表用 <see cref="ListBox"/> 而不是外层 ScrollViewer + ItemsControl：一次最多 800 条，
/// 让它自己滚动才能保留 WPF 的虚拟化。
/// </remarks>
public sealed partial class LogsPage : UserControl, IRefreshablePage
{
    private bool _loaded;

    /// <summary>创建日志页。</summary>
    public LogsPage()
    {
        InitializeComponent();

        ViewModel = new LogsPageViewModel();
        DataContext = ViewModel;

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Loaded += OnLoaded;
        Unloaded += (_, _) => Detach();

        UpdateEmptyState();
    }

    /// <summary>页面 ViewModel。</summary>
    public LogsPageViewModel ViewModel { get; }

    /// <inheritdoc />
    public string PageTag => "logs";

    /// <inheritdoc />
    public void Refresh() => _ = LoadAsync();

    /// <inheritdoc />
    public void Detach() => ViewModel.PropertyChanged -= OnViewModelPropertyChanged;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        await ViewModel.LoadAsync();
        UpdateEmptyState();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LogsPageViewModel.HasEntries))
        {
            UpdateEmptyState();
        }
    }

    private void UpdateEmptyState()
    {
        var hasEntries = ViewModel.HasEntries;
        EmptyPanel.Visibility = hasEntries ? Visibility.Collapsed : Visibility.Visible;
        LogList.Visibility = hasEntries ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private void OnOpenDirectoryClick(object sender, RoutedEventArgs e)
        => ViewModel.OpenDirectoryCommand.Execute(null);

    private void OnKeywordChanged(object sender, TextChangedEventArgs e) => ViewModel.Keyword = KeywordBox.Text;

    /// <summary>复制当前筛选结果的纯文本（含异常堆栈），方便贴到 issue 里。</summary>
    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Entries.Count == 0)
        {
            App.Current.Notify("没有可复制的日志", error: true);
            return;
        }

        var builder = new StringBuilder();
        foreach (var entry in ViewModel.Entries)
        {
            builder.Append(entry.TimeText)
                .Append(" [").Append(entry.Level).Append("] [")
                .Append(entry.Module).Append("] ")
                .AppendLine(entry.Message);

            if (entry.HasDetails)
            {
                builder.AppendLine(entry.Details);
            }
        }

        try
        {
            Clipboard.SetText(builder.ToString());
            App.Current.Notify($"已复制 {ViewModel.Entries.Count} 条日志");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or System.Threading.ThreadStateException)
        {
            App.Current.Notify($"复制失败：{ex.Message}", error: true);
        }
    }
}
