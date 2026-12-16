using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Input;
using AwAUI.Platform;
using AwAUI.Svg;
using AwAUI.UI;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;
using MiHome.Interconnect.Client;

namespace MiHome.Desktop.Views;

/// <summary>「概览」页：当前设备大卡片 + 互传 / 妙享桌面 / 最近应用 / 剪贴板 / 设备互联五张能力卡。</summary>
/// <remarks>
/// 互传卡片同时是拖放区：拖文件进来发给当前选中设备；管理员权限下系统会拦掉拖拽，
/// 卡片上直接说明原因并保留「选择文件发送」。剪贴板卡片只显示内容预览，每 2 秒回读一次。
/// </remarks>
public partial class OverviewPage : AwAUI.UI.Component, IRefreshablePage
{
    private readonly State<int> _rev = new(0);
    private readonly UiTimer _contentTimer;
    private bool _mounted;
    private bool _dropActive;
    private bool _dropAccepted;
    private bool _clipboardBusy;

    private ClipboardContentPreview _lastPreview =
        new("empty", "剪贴板为空", "空", false);

    /// <summary>设备互联 ViewModel（持有屏幕与互传子 VM）。</summary>
    public DevicesViewModel ViewModel { get; } = new();

    /// <inheritdoc />
    public string PageTag => "ihome";

    public OverviewPage()
    {
        _contentTimer = new UiTimer(App.Current.Ui) { IsRepeating = true, Interval = TimeSpan.FromSeconds(2) };
        _contentTimer.Tick += (_, _) => _ = RefreshClipboardPreviewAsync();
    }

    protected override void OnMount()
    {
        _mounted = true;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.Devices.CollectionChanged += OnDevicesChanged;
        ViewModel.Screen.PropertyChanged += OnScreenPropertyChanged;
        ViewModel.Screen.RecentApps.CollectionChanged += OnRecentAppsChanged;
        foreach (var item in ViewModel.Screen.RecentApps)
        {
            item.PropertyChanged += OnRecentAppPropertyChanged;
        }
        ViewModel.Transfers.PropertyChanged += OnTransfersPropertyChanged;
        ViewModel.Transfers.Transfers.CollectionChanged += OnTransfersCollectionChanged;
        ViewModel.ToastRequested += OnToastRequested;
        ViewModel.Screen.ToastRequested += OnToastRequested;
        ViewModel.Transfers.Settings.PropertyChanged += OnSettingsPropertyChanged;

        AppServices.Clipboard.StateChanged += OnClipboardStateChanged;
        UiTheme.Changed += OnThemeChanged;

        SyncClipboardState();
        _ = RefreshAsync();
        _ = RefreshClipboardStateAsync();
        _ = RefreshClipboardPreviewAsync();
        _contentTimer.Start();
    }

    protected override void OnUnmount() => Detach();

    /// <inheritdoc />
    public void Refresh() => _ = RefreshAsync();

    /// <inheritdoc />
    public void Detach()
    {
        if (!_mounted)
        {
            return;
        }

        _mounted = false;
        _contentTimer.Stop();
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.Devices.CollectionChanged -= OnDevicesChanged;
        ViewModel.Screen.PropertyChanged -= OnScreenPropertyChanged;
        ViewModel.Screen.RecentApps.CollectionChanged -= OnRecentAppsChanged;
        foreach (var item in ViewModel.Screen.RecentApps)
        {
            item.PropertyChanged -= OnRecentAppPropertyChanged;
        }
        ViewModel.Transfers.PropertyChanged -= OnTransfersPropertyChanged;
        ViewModel.Transfers.Transfers.CollectionChanged -= OnTransfersCollectionChanged;
        ViewModel.Transfers.Settings.PropertyChanged -= OnSettingsPropertyChanged;
        ViewModel.ToastRequested -= OnToastRequested;
        ViewModel.Screen.ToastRequested -= OnToastRequested;
        AppServices.Clipboard.StateChanged -= OnClipboardStateChanged;
        UiTheme.Changed -= OnThemeChanged;
        ViewModel.Detach();
        ViewModel.Screen.Detach();
        ViewModel.Transfers.Detach();
    }

    private async Task RefreshAsync()
    {
        await ViewModel.RefreshAsync().ConfigureAwait(true);
        await ViewModel.Screen.RefreshAsync().ConfigureAwait(true);
        await ViewModel.Transfers.RefreshAsync().ConfigureAwait(true);
        _rev.Value++;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) => _rev.Value++;

    private void OnScreenPropertyChanged(object? sender, PropertyChangedEventArgs e) => _rev.Value++;

    private void OnRecentAppsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (RecentAppItem item in e.OldItems)
            {
                item.PropertyChanged -= OnRecentAppPropertyChanged;
            }
        }

        if (e.NewItems is not null)
        {
            foreach (RecentAppItem item in e.NewItems)
            {
                item.PropertyChanged -= OnRecentAppPropertyChanged;
                item.PropertyChanged += OnRecentAppPropertyChanged;
            }
        }

        _rev.Value++;
    }

    private void OnRecentAppPropertyChanged(object? sender, PropertyChangedEventArgs e) => _rev.Value++;

    private void OnTransfersPropertyChanged(object? sender, PropertyChangedEventArgs e) => _rev.Value++;

    private void OnTransfersCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => _rev.Value++;

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e) => _rev.Value++;

    private void OnDevicesChanged(object? sender, NotifyCollectionChangedEventArgs e) => _rev.Value++;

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

    private void OnRefreshClick() => _ = RefreshAsync();

    private void OnDevicesClick() => InterconnectHost.Open("devices");

    private void OnTransfersClick() => InterconnectHost.Open("transfers");

    private void OnScreenClick() => InterconnectHost.Open("screen");

    private void OnClipboardClick() => InterconnectHost.Open("clipboard");

    // ---------------------------------------------------------------- 当前设备

    private static bool IsSameDevice(InterconnectDevice a, InterconnectDevice? b)
        => b is not null && string.Equals(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);

    private void SelectDevice(InterconnectDevice device) => ViewModel.SelectedDevice = device;

    private async Task PinSelectedAsync()
    {
        try
        {
            await ViewModel.PinDeviceAsync(ViewModel.SelectedDevice).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ViewModel.ReportError(ex);
        }
    }

    private void OnDeviceDetailClick()
    {
        if (!ViewModel.HasSelectedDevice)
        {
            return;
        }

        InterconnectHost.PendingDetailDevice = ViewModel.SelectedDevice;
        InterconnectHost.Open("detail");
    }

    private static SvgDocument? DeviceIcon(string? type) => IconLoader.Load(type?.ToLowerInvariant() switch
    {
        "pad" or "tablet" => "btnicon/pad",
        "tv" => "btnicon/tv",
        "earphone" or "earbuds" => "btnicon/earphone",
        "pc" or "computer" or "notebook" => "btnicon/midrop_pc",
        _ => "btnicon/phone",
    });

    private string TransferSummary
    {
        get
        {
            if (ViewModel.Transfers.HasPending)
            {
                return ViewModel.Transfers.IncomingText;
            }

            if (!string.IsNullOrWhiteSpace(ViewModel.Transfers.StatusMessage)
                && ViewModel.Transfers.StatusMessage != (ViewModel.Transfers.TransferStatusText ?? string.Empty))
            {
                return ViewModel.Transfers.StatusMessage!;
            }

            var target = ViewModel.SelectedDevice is { } device
                ? $"当前目标：{device.DisplayName}"
                : "当前没有选中设备";

            var active = ViewModel.Transfers.Transfers.Count(item => item.IsActive);
            return active > 0
                ? $"{target} · 进行中 {active} 条传输"
                : $"{target} · 把文件拖进下方区域或点「选择文件发送」";
        }
    }

    private string ScreenSummary
    {
        get
        {
            if (ViewModel.Screen.DesktopStatus == "open")
            {
                return $"正在和 {ViewModel.CurrentDeviceName} 共享桌面（{ViewModel.Screen.DesktopStatusText}）。";
            }

            return string.IsNullOrWhiteSpace(ViewModel.Screen.StatusMessage)
                ? $"与 {ViewModel.CurrentDeviceName} 打开妙享桌面；在手机上启动后这里会显示画面。"
                : ViewModel.Screen.StatusMessage;
        }
    }

    private void OnScreenToggleClick()
    {
        var screen = ViewModel.Screen;
        var command = screen.DesktopStatus == "open" ? screen.DisconnectCommand : screen.OpenCommand;
        RunCommand(command);
    }

    private static void RunCommand(ICommand? command)
    {
        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
        }
    }

    private static void RunRecentApp(RecentAppItem item, bool open)
    {
        var command = open ? item.OpenCommand : item.DisconnectCommand;
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }
    }

    // ---------------------------------------------------------------- 剪贴板预览

    private ClipboardContentPreview ClipboardPreview => _lastPreview;

    private string ClipboardPreviewText => string.IsNullOrWhiteSpace(_lastPreview.Text) ? "剪贴板为空" : _lastPreview.Text;

    private string ClipboardStateText => _clipboardStateText;

    private string ClipboardStateClass => _clipboardWarning ? "body warning-text" : "body";

    private string _clipboardStateText = "跨设备剪贴板状态未知";

    private bool _clipboardWarning;

    private void SyncClipboardState()
    {
        var clipboard = AppServices.Clipboard;
        if (clipboard.IsEnabled)
        {
            _clipboardStateText = $"已开启（{clipboard.TargetDeviceName ?? "当前设备"}）";
            _clipboardWarning = false;
            return;
        }

        _clipboardStateText = clipboard.Confirmed.Enabled ? "已开启（未生效）" : "已关闭";
        _clipboardWarning = clipboard.Confirmed.Enabled;
    }

    private void OnClipboardStateChanged()
    {
        App.Current.Ui.TryEnqueue(() =>
        {
            SyncClipboardState();
            _rev.Value++;
        });
    }

    private async Task RefreshClipboardStateAsync()
    {
        try
        {
            await AppServices.Clipboard.RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"刷新剪贴板状态失败：{ex.Message}");
        }

        SyncClipboardState();
        _rev.Value++;
    }

    private async Task RefreshClipboardPreviewAsync()
    {
        if (_clipboardBusy || !_mounted)
        {
            return;
        }

        _clipboardBusy = true;
        try
        {
            var preview = await ClipboardContentReader.ReadAsync(3).ConfigureAwait(true);
            if (!SamePreview(preview, _lastPreview))
            {
                _lastPreview = preview;
                _rev.Value++;
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException or IOException)
        {
            AppLog.Warn($"读取剪贴板预览失败：{ex.Message}");
        }
        finally
        {
            _clipboardBusy = false;
        }
    }

    private static bool SamePreview(ClipboardContentPreview a, ClipboardContentPreview b)
        => a.Kind == b.Kind
            && a.Text == b.Text
            && a.Meta == b.Meta
            && a.HasContent == b.HasContent
            && ReferenceEquals(a.Image, b.Image);

    // ---------------------------------------------------------------- 拖放发送

    private string DropZoneClass
    {
        get
        {
            if (!_dropActive)
            {
                return "drop-zone";
            }

            return _dropAccepted ? "drop-zone active" : "drop-zone active error";
        }
    }

    private string DropZoneText
    {
        get
        {
            if (_dropActive)
            {
                return _dropAccepted ? _dropHintText : _dropErrorText;
            }

            if (!ViewModel.HasSelectedDevice)
            {
                return "先选择一台设备";
            }

            if (ViewModel.IsSending)
            {
                return "正在发送…";
            }

            if (!ViewModel.CanSendFiles)
            {
                return string.IsNullOrWhiteSpace(ViewModel.Transfers.StatusMessage)
                    ? ViewModel.FileTransferHint
                    : ViewModel.Transfers.StatusMessage;
            }

            return DragDropNotice.IsBlocked
                ? DragDropNotice.BlockedPlaceholder
                : $"拖到这里发送给 {ViewModel.CurrentDeviceName}";
        }
    }

    private string _dropHintText = string.Empty;
    private string _dropErrorText = "当前不能发送";

    private static string[] ReadDroppedPaths(DragEvent e)
    {
        if (e.Data.Files.Count == 0)
        {
            return [];
        }

        return e.Data.Files
            .Select(file => file.Path)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private void OnFileDragOver(DragEvent e)
    {
        var paths = ReadDroppedPaths(e);
        if (paths.Length == 0)
        {
            e.Effect = DragDropEffects.None;
            HideDropHint();
            return;
        }

        var accepted = ViewModel.CanSendFiles && ViewModel.HasSelectedDevice && !ViewModel.IsSending;
        if (accepted)
        {
            e.Effect = e.AllowedEffects.HasFlag(DragDropEffects.Copy)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            _dropHintText = $"松开即可发送 {paths.Length} 个文件到 {ViewModel.CurrentDeviceName}";
        }
        else
        {
            e.Effect = DragDropEffects.None;
            _dropErrorText = !ViewModel.HasSelectedDevice
                ? "先选择一台设备"
                : ViewModel.IsSending
                    ? "正在发送，稍后再拖入文件"
                    : string.IsNullOrWhiteSpace(ViewModel.Transfers.StatusMessage)
                        ? ViewModel.FileTransferHint
                        : ViewModel.Transfers.StatusMessage;
        }

        if (!_dropActive || _dropAccepted != accepted)
        {
            _dropActive = true;
            _dropAccepted = accepted;
            _rev.Value++;
        }
    }

    private void OnFileDragLeave(DragEvent e) => HideDropHint();

    private void HideDropHint()
    {
        if (!_dropActive)
        {
            return;
        }

        _dropActive = false;
        _dropAccepted = false;
        _rev.Value++;
    }

    private void OnFileDrop(DragEvent e)
    {
        var paths = ReadDroppedPaths(e);
        HideDropHint();
        if (paths.Length == 0)
        {
            return;
        }

        if (!ViewModel.CanSendFiles || !ViewModel.HasSelectedDevice)
        {
            App.Current.Notify(
                string.IsNullOrWhiteSpace(ViewModel.Transfers.StatusMessage)
                    ? ViewModel.FileTransferHint
                    : ViewModel.Transfers.StatusMessage,
                error: true);
            return;
        }

        _ = SendDroppedAsync(paths);
    }

    private async Task SendDroppedAsync(string[] paths)
    {
        try
        {
            await ViewModel.SendFilesAsync(paths).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ViewModel.ReportError(ex);
        }

        _rev.Value++;
    }

    private void OnPickFilesClick() => _ = PickFilesAsync();

    private async Task PickFilesAsync()
    {
        var provider = App.Current.WindowOrNull?.InnerWindow.StorageProvider;
        if (provider is null)
        {
            App.Current.Notify("当前环境不支持文件选择器", error: true);
            return;
        }

        try
        {
            var files = await provider.OpenFilesAsync(new FilePickerOptions
            {
                Title = "选择要发送的文件",
                AllowMultiple = true,
            }).ConfigureAwait(true);
            var paths = files
                .Select(file => file.Path)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .ToArray();

            if (paths.Length == 0)
            {
                return;
            }

            if (!ViewModel.CanSendFiles || !ViewModel.HasSelectedDevice)
            {
                App.Current.Notify(
                    string.IsNullOrWhiteSpace(ViewModel.Transfers.StatusMessage)
                        ? ViewModel.FileTransferHint
                        : ViewModel.Transfers.StatusMessage,
                    error: true);
                return;
            }

            await SendDroppedAsync(paths).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ViewModel.ReportError(ex);
            _rev.Value++;
        }
    }
}
