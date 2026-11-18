using System.Windows;
using System.Windows.Controls;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>跨设备剪贴板子页：开关、回读状态、托盘入口与全局快捷键。</summary>
/// <remarks>
/// 开关与回读走 <see cref="ClipboardSyncService"/>（写入 → 原生回读 → 落盘），
/// 内容同步本身由小米电脑管家负责；托盘入口只有回读状态，没有可写入的原生接口，
/// 因此这里只展示。全局快捷键的注册入口在 <c>App.ApplyClipboardHotkey</c>。
/// 既是控制中心的子页，也是主窗口的独立导航页（<see cref="IRefreshablePage"/>）。
/// </remarks>
public sealed partial class ClipboardView : UserControl, IRefreshablePage
{
    private readonly ClipboardSyncService _clipboard = AppServices.Clipboard;

    /// <summary>代码里回填开关时不要触发写入：只有用户拨动才下发。</summary>
    private bool _syncing;

    public ClipboardView()
    {
        InitializeComponent();
        ViewModel = new InterconnectSettingsViewModel();
        DataContext = ViewModel;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>互联设置 ViewModel（剪贴板分区）。</summary>
    public InterconnectSettingsViewModel ViewModel { get; }

    /// <inheritdoc />
    public string PageTag => "clipboard";

    /// <inheritdoc />
    public void Refresh() => _ = RefreshAsync();

    /// <inheritdoc />
    public void Detach() => ViewModel.Detach();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.Attach();
        _clipboard.StateChanged += OnClipboardStateChanged;
        SyncClipboard();
        _ = RefreshAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        // 视图每次切页都会重建，服务是单例，不摘订阅会一直累积处理器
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

    /// <summary>把服务的真实状态回填到开关与文字上（回填期间屏蔽事件，避免自己触发写入）。</summary>
    private void SyncClipboard()
    {
        var connected = AppServices.Interconnect.IsConnected;
        var enabled = _clipboard.Confirmed.Enabled;

        _syncing = true;
        try
        {
            ClipboardSwitch.IsChecked = enabled;
        }
        finally
        {
            _syncing = false;
        }

        ClipboardStateText.Text = !connected
            ? "未知（未连接小米电脑管家）"
            : enabled ? "启用" : "禁用";
        ClipboardStateText.SetResourceReference(
            TextBlock.ForegroundProperty,
            !connected ? "WarningBrush" : enabled && _clipboard.IsEnabled ? "SuccessBrush" : "TextSecondaryBrush");

        ClipboardDetailText.Text = _clipboard.StatusText;
        TrayStatusText.Text = _clipboard.TrayStatusText;
    }

    private void SyncHotkey()
    {
        HotkeyStatusText.Text = AppServices.ClipboardHotkeys.StatusText;
        HotkeyShortcutText.Text = $"写入的快捷键：{AppServices.Settings.ClipboardToggleShortcut}";
    }

    private async void OnClipboardSwitchChanged(object sender, RoutedEventArgs e)
    {
        if (_syncing)
        {
            return;
        }

        var wanted = ClipboardSwitch.IsChecked == true;
        ClipboardSwitch.IsEnabled = false;
        try
        {
            var matched = await _clipboard.SetEnabledAsync(wanted).ConfigureAwait(true);
            SyncClipboard();
            App.Current.Notify(_clipboard.StatusText, error: !matched);
        }
        finally
        {
            ClipboardSwitch.IsEnabled = true;
        }
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => _ = RefreshAsync();

    private void OnReregisterHotkeyClick(object sender, RoutedEventArgs e)
    {
        App.Current.ApplyClipboardHotkey();
        SyncHotkey();
        App.Current.Notify(AppServices.ClipboardHotkeys.StatusText);
    }
}
