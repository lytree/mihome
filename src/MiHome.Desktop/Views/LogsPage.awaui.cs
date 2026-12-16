using System.Collections.Specialized;
using System.ComponentModel;
using System.Text;
using AwAUI.UI;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>「日志」页：读取最新日志文件并按级别 / 关键字筛选。</summary>
public partial class LogsPage : AwAUI.UI.Component, IRefreshablePage
{
    private readonly State<int> _rev = new(0);
    private bool _loaded;
    private string _keywordText = string.Empty;

    /// <summary>页面 ViewModel。</summary>
    public LogsPageViewModel ViewModel { get; } = new();

    /// <inheritdoc />
    public string PageTag => "logs";

    protected override void OnMount()
    {
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.Entries.CollectionChanged += OnEntriesChanged;
        UiTheme.Changed += OnThemeChanged;
        if (!_loaded)
        {
            _loaded = true;
            _ = LoadAsync();
        }
    }

    protected override void OnUnmount() => Detach();

    /// <inheritdoc />
    public void Refresh() => _ = LoadAsync();

    /// <inheritdoc />
    public void Detach()
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.Entries.CollectionChanged -= OnEntriesChanged;
        UiTheme.Changed -= OnThemeChanged;
    }

    private async Task LoadAsync()
    {
        await ViewModel.LoadAsync().ConfigureAwait(true);
        _rev.Value++;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) => _rev.Value++;

    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e) => _rev.Value++;

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        IconLoader.ClearCache();
        _rev.Value++;
    }

    private void OnKeywordChanged(string? text)
    {
        _keywordText = text ?? string.Empty;
        ViewModel.Keyword = _keywordText;
        _rev.Value++;
    }

    private void OnRefreshClick() => _ = LoadAsync();

    private void OnOpenDirectoryClick() => _ = ViewModel.OpenDirectoryAsync();

    private async Task OnCopyClickAsync()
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
            await App.Current.Platform.Clipboard.SetTextAsync(builder.ToString()).ConfigureAwait(true);
            App.Current.Notify($"已复制 {ViewModel.Entries.Count} 条日志");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            App.Current.Notify($"复制失败：{ex.Message}", error: true);
        }
    }
}
