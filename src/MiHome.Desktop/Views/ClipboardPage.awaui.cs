using System.ComponentModel;
using AwAUI.UI;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>跨设备剪贴板页：只做原生支持的开关、快捷键与托盘回读（内容预览在控制中心里）。</summary>
public partial class ClipboardPage : AwAUI.UI.Component, IRefreshablePage
{
    private readonly State<int> _rev = new(0);
    private string _shortcutText = string.Empty;
    private string? _historyStatus;
    private int _historyStatusVersion;
    private bool _openingClipboardWindow;

    /// <summary>剪贴板 ViewModel（开关、快捷键、托盘回读与设置都在这里）。</summary>
    public CapabilitiesViewModel ViewModel { get; } = new();

    /// <inheritdoc />
    public string PageTag => "clipboard";

    protected override void OnMount()
    {
        _shortcutText = ViewModel.ClipboardToggleShortcut;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        UiTheme.Changed += OnThemeChanged;
        Refresh();
    }

    protected override void OnUnmount() => Detach();

    /// <inheritdoc />
    public void Refresh()
    {
        _shortcutText = ViewModel.ClipboardToggleShortcut;
        _rev.Value++;
        _ = RefreshAsync();
    }

    /// <inheritdoc />
    public void Detach()
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        UiTheme.Changed -= OnThemeChanged;
        ViewModel.Detach();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CapabilitiesViewModel.ClipboardToggleShortcut))
        {
            _shortcutText = ViewModel.ClipboardToggleShortcut;
        }

        _rev.Value++;
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        IconLoader.ClearCache();
        _rev.Value++;
    }

    private async Task RefreshAsync()
    {
        try
        {
            await ViewModel.RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"刷新跨设备剪贴板状态失败：{ex.Message}");
        }
    }

    private void OnRefreshClick()
    {
        _ = RefreshAsync();
    }

    private void CommitShortcut(string? value)
    {
        _shortcutText = value ?? string.Empty;
        ViewModel.ClipboardToggleShortcut = _shortcutText;
        _rev.Value++;
    }

    /// <summary>打开官方剪贴板历史窗（XiaomiClipboard.exe），历史与缩略图都由官方组件维护。</summary>
    private async Task OnOpenClipboardHistoryClickAsync()
    {
        if (_openingClipboardWindow)
        {
            return;
        }

        _openingClipboardWindow = true;
        try
        {
            var result = await OfficialClipboardWindow.OpenAsync().ConfigureAwait(true);
            ShowHistoryStatus(result switch
            {
                ClipboardWindowOpenResult.Opened or ClipboardWindowOpenResult.Started
                    => "已打开剪贴板历史窗口。",
                ClipboardWindowOpenResult.NotInstalled
                    => "未找到 XiaomiClipboard.exe：小米电脑管家未安装或缺少剪贴板组件。",
                _ => "剪贴板窗口没有响应，请确认小米电脑管家运行正常后重试。",
            });
        }
        catch (OperationCanceledException)
        {
            // 页面提前关闭，忽略
        }
        catch (Exception ex)
        {
            AppLog.Warn($"打开剪贴板历史失败：{ex.GetType().Name}: {ex.Message}");
            ShowHistoryStatus($"打开剪贴板历史失败：{ex.Message}");
        }
        finally
        {
            _openingClipboardWindow = false;
        }
    }

    private void ShowHistoryStatus(string text)
    {
        var version = ++_historyStatusVersion;
        _historyStatus = text;
        _rev.Value++;
        _ = HideHistoryStatusAsync(version);
    }

    private async Task HideHistoryStatusAsync(int version)
    {
        await Task.Delay(TimeSpan.FromSeconds(6)).ConfigureAwait(true);
        if (version == _historyStatusVersion)
        {
            _historyStatus = null;
            _rev.Value++;
        }
    }
}
