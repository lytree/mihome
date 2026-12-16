using System.ComponentModel;
using AwAUI.UI;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>妙享桌面页：目标设备设置与快捷键（最近应用与共享控制在概览 / 控制中心里）。</summary>
public partial class ScreenPage : AwAUI.UI.Component, IRefreshablePage
{
    private readonly State<int> _rev = new(0);
    private bool _loaded;
    private string _shortcutBack = string.Empty;
    private string _shortcutDesktop = string.Empty;
    private string _shortcutRecentTask = string.Empty;

    /// <summary>妙享桌面 ViewModel。</summary>
    public ScreenViewModel ViewModel { get; } = new();

    /// <inheritdoc />
    public string PageTag => "screen";

    protected override void OnMount()
    {
        SyncShortcuts();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.Settings.PropertyChanged += OnSettingsPropertyChanged;

        ViewModel.ToastRequested += OnToastRequested;
        UiTheme.Changed += OnThemeChanged;

        if (!_loaded)
        {
            _loaded = true;
            _ = ViewModel.RefreshAsync();
        }
    }

    protected override void OnUnmount() => Detach();

    /// <inheritdoc />
    public void Refresh()
    {
        SyncShortcuts();
        _rev.Value++;
        _ = ViewModel.RefreshAsync();
    }

    /// <inheritdoc />
    public void Detach()
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.Settings.PropertyChanged -= OnSettingsPropertyChanged;

        ViewModel.ToastRequested -= OnToastRequested;
        UiTheme.Changed -= OnThemeChanged;
        ViewModel.Detach();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ScreenViewModel.ShortcutBack) or nameof(ScreenViewModel.ShortcutDesktop) or nameof(ScreenViewModel.ShortcutRecentTask))
        {
            SyncShortcuts();
        }

        _rev.Value++;
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        SyncShortcuts();
        _rev.Value++;
    }

    private void OnToastRequested(string text)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            App.Current.Notify(text);
        }
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        IconLoader.ClearCache();
        _rev.Value++;
    }

    private void SyncShortcuts()
    {
        _shortcutBack = ViewModel.ShortcutBack;
        _shortcutDesktop = ViewModel.ShortcutDesktop;
        _shortcutRecentTask = ViewModel.ShortcutRecentTask;
    }

    private void OnRefreshClick() => _ = ViewModel.RefreshAsync();

    private void CommitShortcutBack(string? value)
    {
        _shortcutBack = value ?? string.Empty;
        ViewModel.ShortcutBack = _shortcutBack;
        _rev.Value++;
    }

    private void CommitShortcutDesktop(string? value)
    {
        _shortcutDesktop = value ?? string.Empty;
        ViewModel.ShortcutDesktop = _shortcutDesktop;
        _rev.Value++;
    }

    private void CommitShortcutRecent(string? value)
    {
        _shortcutRecentTask = value ?? string.Empty;
        ViewModel.ShortcutRecentTask = _shortcutRecentTask;
        _rev.Value++;
    }
}
