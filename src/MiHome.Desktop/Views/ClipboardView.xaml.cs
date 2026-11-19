using System.Windows;
using System.Windows.Controls;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>跨设备剪贴板子页：只读展示当前剪贴板内容与原生回读状态；开关与快捷键在「设置」页。</summary>
/// <remarks>
/// 内容预览走 <see cref="ClipboardContentReader"/>：只读当前内容，不监听、不留历史、不落盘；
/// 页面打开期间每 2 秒回读一次，手机复制的内容由小米电脑管家写进本机剪贴板后能自动出现。
/// 开关与回读结果仍来自 <see cref="ClipboardSyncService"/>，写入入口统一在设置页。
/// 既是控制中心的子页，也是主窗口的独立导航页（<see cref="IRefreshablePage"/>）。
/// </remarks>
public sealed partial class ClipboardView : UserControl, IRefreshablePage
{
    private readonly ClipboardSyncService _clipboard = AppServices.Clipboard;

    /// <summary>剪贴板内容轮询：只在本页打开时跑，卸载即停。</summary>
    private readonly DispatcherQueueTimer _contentTimer;

    private ClipboardContentPreview _lastPreview = new("empty", string.Empty, string.Empty, false);

    public ClipboardView()
    {
        InitializeComponent();
        ViewModel = new InterconnectSettingsViewModel();
        DataContext = ViewModel;

        _contentTimer = AppServices.Dispatcher!.CreateTimer();
        _contentTimer.Interval = TimeSpan.FromSeconds(2);
        _contentTimer.IsRepeating = true;
        _contentTimer.Tick += (_, _) => RefreshContent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>互联设置 ViewModel（剪贴板分区，只用于只读状态与面板快捷键）。</summary>
    public InterconnectSettingsViewModel ViewModel { get; }

    /// <inheritdoc />
    public string PageTag => "clipboard";

    /// <inheritdoc />
    public void Refresh()
    {
        _ = RefreshAsync();
        RefreshContent();
    }

    /// <inheritdoc />
    public void Detach() => ViewModel.Detach();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.Attach();
        _clipboard.StateChanged += OnClipboardStateChanged;
        SyncClipboard();
        SyncHotkey();
        RefreshContent();
        _contentTimer.Start();
        _ = RefreshAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        // 视图每次切页都会重建，服务是单例，不摘订阅会一直累积处理器
        _contentTimer.Stop();
        _clipboard.StateChanged -= OnClipboardStateChanged;
        ViewModel.Detach();
    }

    private async Task RefreshAsync()
    {
        try
        {
            await _clipboard.RefreshAsync().ConfigureAwait(true);
            await ViewModel.RefreshFeatureSettingsAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"刷新跨设备剪贴板状态失败：{ex.Message}");
        }

        SyncClipboard();
        SyncHotkey();
    }

    private void OnClipboardStateChanged() => AppServices.Post(() =>
    {
        SyncClipboard();
        SyncHotkey();
    });

    /// <summary>回读当前剪贴板内容；内容没变就不动控件，避免每 2 秒重排一次文本。</summary>
    private void RefreshContent()
    {
        var preview = ClipboardContentReader.Read(6);
        if (preview == _lastPreview)
        {
            return;
        }

        _lastPreview = preview;
        ClipboardImage.Source = preview.Image;
        ClipboardImage.Visibility = preview.Image is null ? Visibility.Collapsed : Visibility.Visible;
        ClipboardContentText.Visibility = preview.Image is null ? Visibility.Visible : Visibility.Collapsed;
        ClipboardContentText.Text = preview.Text;
        ClipboardContentText.SetResourceReference(
            TextBlock.ForegroundProperty,
            preview.HasContent ? "TextPrimaryBrush" : "TextSecondaryBrush");
        ClipboardMetaText.Text = preview.Meta;
    }

    /// <summary>把服务的真实状态回填到只读文字上。</summary>
    private void SyncClipboard()
    {
        var connected = AppServices.Interconnect.IsConnected;
        var enabled = _clipboard.Confirmed.Enabled;

        ClipboardStateText.Text = !connected
            ? "未知（未连接小米电脑管家）"
            : enabled ? "启用" : "禁用";
        ClipboardStateText.SetResourceReference(
            TextBlock.ForegroundProperty,
            !connected ? "WarningBrush" : enabled && _clipboard.IsEnabled ? "SuccessBrush" : "TextSecondaryBrush");

        ClipboardDetailText.Text = _clipboard.StatusText;
        TrayStatusText.Text = _clipboard.TrayStatusText;
    }

    private void SyncHotkey() => HotkeyStatusText.Text = AppServices.ClipboardHotkeys.StatusText;

    private void OnRefreshClick(object sender, RoutedEventArgs e) => Refresh();

    private void OnOpenSettingsClick(object sender, RoutedEventArgs e) => App.NavigateMain("settings");
}
