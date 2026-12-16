using System.Collections.Specialized;
using System.ComponentModel;
using AwAUI.Platform;
using AwAUI.UI;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>主窗口的「小米互传」页：保留互传设置（拖放与设备列表在托盘控制中心里）。</summary>
public partial class TransfersPage : AwAUI.UI.Component, IRefreshablePage
{
    private readonly State<int> _rev = new(0);
    private static readonly string[] ReceiveScopeOptions = ["仅同账号设备", "所有人"];
    private bool _syncingDirectory;
    private bool _saveDirBusy;

    /// <summary>互传 ViewModel。</summary>
    public TransfersViewModel ViewModel { get; } = new();

    /// <inheritdoc />
    public string PageTag => "transfers";

    protected override void OnMount()
    {
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.Settings.PropertyChanged += OnSettingsPropertyChanged;
        ViewModel.Settings.SaveDirectoryOptions.CollectionChanged += OnSaveDirectoryOptionsChanged;
        UiTheme.Changed += OnThemeChanged;
        Refresh();
    }

    protected override void OnUnmount() => Detach();

    /// <inheritdoc />
    public void Refresh()
    {
        _rev.Value++;
        _ = ViewModel.RefreshAsync();
    }

    /// <inheritdoc />
    public void Detach()
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.Settings.PropertyChanged -= OnSettingsPropertyChanged;
        ViewModel.Settings.SaveDirectoryOptions.CollectionChanged -= OnSaveDirectoryOptionsChanged;
        UiTheme.Changed -= OnThemeChanged;
        ViewModel.Detach();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) => _rev.Value++;

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e) => _rev.Value++;

    private void OnSaveDirectoryOptionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => _rev.Value++;

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        IconLoader.ClearCache();
        _rev.Value++;
    }

    private void OnRefreshClick() => _ = ViewModel.RefreshAsync();

    private int SelectedSaveDirectoryIndex
    {
        get
        {
            var selected = ViewModel.Settings.SelectedSaveDirectory;
            if (selected is null)
            {
                return -1;
            }

            var index = ViewModel.Settings.SaveDirectoryOptions.IndexOf(selected);
            return index;
        }
    }

    private void SetNotifyOnTransfer(bool value)
    {
        ViewModel.Settings.NotifyOnTransfer = value;
        _rev.Value++;
    }

    private void OnSaveDirectoryChanged(int index) => _ = OnSaveDirectoryChangedAsync(index);

    private async Task OnSaveDirectoryChangedAsync(int index)
    {
        if (_syncingDirectory || _saveDirBusy)
        {
            return;
        }

        var options = ViewModel.Settings.SaveDirectoryOptions;
        if (index < 0 || index >= options.Count)
        {
            return;
        }

        var option = options[index];
        if (option.IsPicker)
        {
            await PickDirectoryAsync().ConfigureAwait(true);
            return;
        }

        if (string.Equals(option.Path, ViewModel.Settings.SaveDirectoryText, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await SaveDirectoryAsync(option.Path).ConfigureAwait(true);
    }

    private async Task PickDirectoryAsync()
    {
        _saveDirBusy = true;
        _syncingDirectory = true;
        try
        {
            var provider = App.Current.WindowOrNull?.InnerWindow.StorageProvider;
            if (provider is not null)
            {
                var folder = await provider.OpenFolderAsync(new FilePickerOptions
                {
                    Title = "选择接收文件的保存目录",
                }).ConfigureAwait(true);

                if (folder is null || string.IsNullOrWhiteSpace(folder.Path))
                {
                    ReloadSaveDirectorySelection();
                    return;
                }

                await ViewModel.Settings.SetSaveDirectoryAsync(folder.Path).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ViewModel.ReportError(ex);
        }
        finally
        {
            _saveDirBusy = false;
            _syncingDirectory = false;
            ReloadSaveDirectorySelection();
        }
    }

    private async Task SaveDirectoryAsync(string path)
    {
        _saveDirBusy = true;
        _syncingDirectory = true;
        try
        {
            await ViewModel.Settings.SetSaveDirectoryAsync(path).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ViewModel.ReportError(ex);
        }
        finally
        {
            _saveDirBusy = false;
            _syncingDirectory = false;
            ReloadSaveDirectorySelection();
        }
    }

    private void ReloadSaveDirectorySelection()
    {
        _syncingDirectory = true;
        try
        {
            ViewModel.Settings.ReloadSaveDirectoryOptions();
        }
        finally
        {
            _syncingDirectory = false;
        }

        _rev.Value++;
    }
}
