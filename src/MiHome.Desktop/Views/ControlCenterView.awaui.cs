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

/// <summary>
/// 托盘控制中心浮层内容（328×568）：首页设备行 + 四项能力宫格，
/// 以及互传 / 妙享桌面 / 设备互联 / 跨设备剪贴板 / 设备详情子页。
/// </summary>
public partial class ControlCenterView : AwAUI.UI.Component
{
    private readonly State<int> _rev = new(0);
    private readonly Stack<string> _history = new();
    private readonly UiTimer _contentTimer;

    private bool _mounted;
    private bool _dropActive;
    private bool _dropAccepted;
    private string _dropHintText = string.Empty;
    private string _dropErrorText = "当前不能发送";

    private string _shortcutBack = string.Empty;
    private string _shortcutDesktop = string.Empty;
    private string _shortcutRecent = string.Empty;
    private string _capsShortcut = string.Empty;
    private string? _historyStatus;
    private int _historyStatusVersion;
    private bool _openingClipboardWindow;
    private bool _clipboardBusy;

    private string _clipboardShortState = "已关闭";

    private ClipboardContentPreview _lastPreview = new("empty", "剪贴板为空", "空", false);

    public ControlCenterView()
    {
        _contentTimer = new UiTimer(App.Current.Ui)
        {
            IsRepeating = true,
            Interval = TimeSpan.FromSeconds(2),
        };
        _contentTimer.Tick += (_, _) =>
        {
            if (_mounted && CurrentTag == "clipboard")
            {
                _ = RefreshClipboardPreviewAsync();
            }
        };
    }

    /// <summary>设备互联 ViewModel（持有屏幕与互传子 VM）。</summary>
    public DevicesViewModel Devices { get; } = new();

    /// <summary>剪贴板 ViewModel（开关、快捷键与托盘回读）。</summary>
    public CapabilitiesViewModel Caps { get; } = new();

    private ScreenViewModel Screen => Devices.Screen;

    private TransfersViewModel Transfers => Devices.Transfers;

    /// <summary>当前停在哪个子页（home / transfers / screen / devices / clipboard / detail）。</summary>
    public string CurrentTag { get; private set; } = "home";

    private bool CanGoBack => CurrentTag != "home";

    private string PageTitle => CurrentTag switch
    {
        "transfers" => "小米互传",
        "screen" => "妙享桌面",
        "devices" => "设备互联",
        "clipboard" => "跨设备剪贴板",
        "detail" => "设备详情",
        _ => "控制中心",
    };

    // ---------------------------------------------------------------- 生命周期

    protected override void OnMount()
    {
        _mounted = true;
        SyncShortcuts();
        SyncCapsShortcut();
        SyncClipboardShortState();

        Devices.PropertyChanged += OnDevicesPropertyChanged;
        Devices.Devices.CollectionChanged += OnDevicesCollectionChanged;
        Devices.ToastRequested += OnToastRequested;
        Screen.PropertyChanged += OnScreenPropertyChanged;
        Screen.ToastRequested += OnToastRequested;
        Screen.RecentApps.CollectionChanged += OnRecentAppsChanged;
        foreach (var app in Screen.RecentApps)
        {
            app.PropertyChanged += OnRecentAppPropertyChanged;
        }

        Transfers.PropertyChanged += OnTransfersPropertyChanged;
        Transfers.Transfers.CollectionChanged += OnTransfersCollectionChanged;
        Transfers.DevicePageTransfers.CollectionChanged += OnTransfersCollectionChanged;
        Transfers.MyDevices.CollectionChanged += OnTransfersCollectionChanged;
        Transfers.OtherDevices.CollectionChanged += OnTransfersCollectionChanged;
        Caps.PropertyChanged += OnCapsPropertyChanged;

        AppServices.Clipboard.StateChanged += OnClipboardStateChanged;
        AppServices.Interconnect.StateChanged += OnClipboardStateChanged;
        UiTheme.Changed += OnThemeChanged;

        _contentTimer.Start();
        ShowHome();
        _ = RefreshAllAsync();
        _ = RefreshClipboardPageAsync();
    }

    protected override void OnUnmount() => Detach();

    /// <summary>浮层弹出时刷新当前数据。</summary>
    public void OnShown()
    {
        SyncShortcuts();
        SyncCapsShortcut();
        SyncClipboardShortState();
        _rev.Value++;
        _ = RefreshAllAsync();
        if (CurrentTag == "clipboard")
        {
            _ = RefreshClipboardPageAsync();
        }
    }

    private void Detach()
    {
        if (!_mounted)
        {
            return;
        }

        _mounted = false;
        _contentTimer.Stop();
        Devices.PropertyChanged -= OnDevicesPropertyChanged;
        Devices.Devices.CollectionChanged -= OnDevicesCollectionChanged;
        Devices.ToastRequested -= OnToastRequested;
        Screen.PropertyChanged -= OnScreenPropertyChanged;
        Screen.ToastRequested -= OnToastRequested;
        Screen.RecentApps.CollectionChanged -= OnRecentAppsChanged;
        foreach (var app in Screen.RecentApps)
        {
            app.PropertyChanged -= OnRecentAppPropertyChanged;
        }

        Transfers.PropertyChanged -= OnTransfersPropertyChanged;
        Transfers.Transfers.CollectionChanged -= OnTransfersCollectionChanged;
        Transfers.DevicePageTransfers.CollectionChanged -= OnTransfersCollectionChanged;
        Transfers.MyDevices.CollectionChanged -= OnTransfersCollectionChanged;
        Transfers.OtherDevices.CollectionChanged -= OnTransfersCollectionChanged;
        Caps.PropertyChanged -= OnCapsPropertyChanged;

        AppServices.Clipboard.StateChanged -= OnClipboardStateChanged;
        AppServices.Interconnect.StateChanged -= OnClipboardStateChanged;
        UiTheme.Changed -= OnThemeChanged;

        Devices.Detach();
        Screen.Detach();
        Transfers.Detach();
        Caps.Detach();
    }

    // ---------------------------------------------------------------- 统一刷新

    private async Task RefreshAllAsync()
    {
        try
        {
            await Devices.RefreshAsync().ConfigureAwait(true);
            await Screen.RefreshAsync().ConfigureAwait(true);
            await Transfers.RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"刷新控制中心失败：{ex.Message}");
        }

        _rev.Value++;
    }

    private async Task RefreshClipboardPageAsync()
    {
        try
        {
            await Caps.RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"刷新跨设备剪贴板状态失败：{ex.Message}");
        }

        SyncClipboardShortState();
        await RefreshClipboardPreviewAsync().ConfigureAwait(true);
        _rev.Value++;
    }

    // ---------------------------------------------------------------- 事件订阅

    private void OnDevicesPropertyChanged(object? sender, PropertyChangedEventArgs e) => _rev.Value++;

    private void OnDevicesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => _rev.Value++;

    private void OnScreenPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ScreenViewModel.ShortcutBack)
            or nameof(ScreenViewModel.ShortcutDesktop)
            or nameof(ScreenViewModel.ShortcutRecentTask))
        {
            SyncShortcuts();
        }

        _rev.Value++;
    }

    private void OnTransfersPropertyChanged(object? sender, PropertyChangedEventArgs e) => _rev.Value++;

    private void OnTransfersCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => _rev.Value++;

    private void OnCapsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CapabilitiesViewModel.ClipboardToggleShortcut))
        {
            SyncCapsShortcut();
        }

        _rev.Value++;
    }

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

    private void OnToastRequested(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        App.Current.Ui.TryEnqueue(() => App.Current.Notify(text));
    }

    private void OnClipboardStateChanged()
    {
        App.Current.Ui.TryEnqueue(() =>
        {
            SyncClipboardShortState();
            _rev.Value++;
        });
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        IconLoader.ClearCache();
        _rev.Value++;
    }

    // ---------------------------------------------------------------- 导航

    /// <summary>切到子页（transfers / screen / devices / clipboard / detail）。</summary>
    public void OpenSub(string tag)
    {
        if (tag is not ("transfers" or "screen" or "devices" or "clipboard" or "detail"))
        {
            return;
        }

        if (tag == CurrentTag)
        {
            return;
        }

        if (CurrentTag != "home")
        {
            _history.Push(CurrentTag);
        }

        CurrentTag = tag;
        _rev.Value++;

        switch (tag)
        {
            case "transfers":
                _ = Transfers.RefreshAsync();
                break;
            case "screen":
                _ = Screen.RefreshAsync();
                break;
            case "devices":
                _ = Devices.RefreshAsync();
                break;
            case "clipboard":
                _ = RefreshClipboardPageAsync();
                break;
        }
    }

    /// <summary>返回上一页；已经在首页时保持不动。</summary>
    public void GoHome()
    {
        CurrentTag = _history.Count > 0 ? _history.Pop() : "home";
        _rev.Value++;
        if (CurrentTag == "home")
        {
            _ = RefreshAllAsync();
        }
    }

    private void ShowHome()
    {
        _history.Clear();
        CurrentTag = "home";
        _rev.Value++;
    }

    private void OnBackClick() => GoHome();

    private void OnOpenMainClick() => App.Current.ShowMainWindow();

    private void OnRefreshClick()
    {
        _ = RefreshAllAsync();
        if (CurrentTag == "clipboard")
        {
            _ = RefreshClipboardPageAsync();
        }
    }

    private void OnOpenTransfersClick() => OpenSub("transfers");

    private void OnOpenScreenClick() => OpenSub("screen");

    private void OnOpenDevicesClick() => OpenSub("devices");

    private void OnOpenClipboardClick() => OpenSub("clipboard");

    private void OnOpenDetailClick() => OpenSub("detail");

    // ---------------------------------------------------------------- 首页

    private static bool IsSameDevice(InterconnectDevice a, InterconnectDevice? b)
        => b is not null && string.Equals(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);

    private void SelectDevice(InterconnectDevice device)
    {
        Devices.SelectedDevice = device;
        _rev.Value++;
    }

    private static SvgDocument? DeviceIcon(string? type) => IconLoader.Load(type?.ToLowerInvariant() switch
    {
        "pad" or "tablet" => "btnicon/pad",
        "tv" => "btnicon/tv",
        "earphone" or "earbuds" => "btnicon/earphone",
        "pc" or "computer" or "notebook" => "btnicon/midrop_pc",
        _ => "btnicon/phone",
    });

    private string TransfersSummary
    {
        get
        {
            if (Transfers.HasPending)
            {
                return Transfers.IncomingText;
            }

            var active = Transfers.Transfers.Count(item => item.IsActive);
            return active > 0 ? $"进行中 {active} 条传输" : "发送文件到手机 / 平板";
        }
    }

    private string ClipboardShortState => _clipboardShortState;

    private void SyncClipboardShortState()
    {
        var clipboard = AppServices.Clipboard;
        _clipboardShortState = clipboard.IsEnabled
            ? "已开启"
            : clipboard.Confirmed.Enabled ? "未生效" : "已关闭";
    }

    // ---------------------------------------------------------------- 设备互联

    private async Task PinAsync(InterconnectDevice device)
    {
        try
        {
            await Devices.PinDeviceAsync(device).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Devices.ReportError(ex);
        }

        _rev.Value++;
    }

    // ---------------------------------------------------------------- 小米互传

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

            if (Transfers.IsDevicePageOpen)
            {
                if (Transfers.IsBusy)
                {
                    return "正在发送…";
                }

                return DragDropNotice.IsBlocked
                    ? DragDropNotice.BlockedPlaceholder
                    : $"拖到这里发送给 {Transfers.DevicePageDeviceName}";
            }

            return DragDropNotice.IsBlocked
                ? DragDropNotice.BlockedPlaceholder
                : "拖到这里选择要发送的文件";
        }
    }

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

        var accepted = !Transfers.IsBusy;
        if (accepted)
        {
            e.Effect = e.AllowedEffects.HasFlag(DragDropEffects.Copy)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            _dropHintText = Transfers.IsDevicePageOpen
                ? $"松开即可发送 {paths.Length} 个文件到 {Transfers.DevicePageDeviceName}"
                : $"松开即可选择 {paths.Length} 个文件";
        }
        else
        {
            e.Effect = DragDropEffects.None;
            _dropErrorText = "正在发送，稍后再拖入文件";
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
        ControlCenterWindow.Current?.NotifyFileDropped();
        var paths = ReadDroppedPaths(e);
        HideDropHint();
        if (paths.Length == 0)
        {
            return;
        }

        _ = SendDroppedAsync(paths);
    }

    private async Task SendDroppedAsync(string[] paths)
    {
        try
        {
            Transfers.SelectFiles(paths);
            if (Transfers.DevicePageDevice is { } device)
            {
                await Transfers.SendSelectedToDeviceAsync(device).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            Transfers.ReportError(ex);
        }

        _rev.Value++;
    }

    private void OnPickFilesClick() => _ = PickFilesAsync(sendToDevice: Transfers.IsDevicePageOpen);

    private async Task PickFilesAsync(bool sendToDevice)
    {
        if (Transfers.IsBusy)
        {
            return;
        }

        var provider = HostWindow?.StorageProvider
            ?? App.Current.WindowOrNull?.InnerWindow.StorageProvider;
        if (provider is null)
        {
            Transfers.ReportStatus("当前环境不支持文件选择器");
            return;
        }

        var window = ControlCenterWindow.Current;
        window?.SuppressAutoHide();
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

            Transfers.SelectFiles(paths);
            if (sendToDevice && Transfers.DevicePageDevice is { } device)
            {
                await Transfers.SendSelectedToDeviceAsync(device).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Transfers.ReportError(ex);
        }
        finally
        {
            window?.ResumeAutoHide();
            _rev.Value++;
        }
    }

    private async Task OpenDeviceTileAsync(TransferDeviceTile tile)
    {
        try
        {
            await Transfers.OpenDeviceAsync(tile).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            Transfers.ReportError(ex);
        }

        _rev.Value++;
    }

    private void OnCloseDevicePageClick()
    {
        Transfers.CloseDevicePage();
        _rev.Value++;
    }

    private void TransferAction(TransferItem item)
    {
        if (item.CanRemove)
        {
            Transfers.RemoveTransfer(item);
            _rev.Value++;
            return;
        }

        _ = ConfirmCancelTransferAsync(item);
    }

    private async Task ConfirmCancelTransferAsync(TransferItem item)
    {
        var window = ControlCenterWindow.Current;
        window?.SuppressAutoHide();
        try
        {
            var title = item.Direction == "接收" ? "取消接收" : "取消发送";
            var confirmed = await DialogService.ConfirmAsync(
                title,
                $"确定要取消当前传输吗？\n{item.TitleText}",
                "取消传输",
                "继续传输").ConfigureAwait(true);
            if (confirmed)
            {
                await Transfers.CancelTransferAsync(item).ConfigureAwait(true);
            }
        }
        finally
        {
            window?.ResumeAutoHide();
            _rev.Value++;
        }
    }

    // ---------------------------------------------------------------- 妙享桌面

    private string[] ScreenDeviceNames => Screen.Devices.Select(device => device.DisplayName).ToArray();

    private int ScreenDeviceIndex
    {
        get
        {
            var selected = Screen.SelectedDevice;
            if (selected is null)
            {
                return -1;
            }

            for (var i = 0; i < Screen.Devices.Count; i++)
            {
                if (string.Equals(Screen.Devices[i].Id, selected.Id, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return -1;
        }
    }

    private void OnScreenDeviceChanged(int index)
    {
        if (index < 0 || index >= Screen.Devices.Count)
        {
            return;
        }

        var device = Screen.Devices[index];
        if (Screen.SelectedDevice is { } current &&
            string.Equals(current.Id, device.Id, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Screen.SelectedDevice = device;
        _rev.Value++;
    }

    private string ScreenStateClass => Screen.DesktopStatus switch
    {
        "open" => "body success-text",
        "opening" or "interrupted" => "body warning-text",
        "failed" => "body error-text",
        _ => "caption",
    };

    private void SyncShortcuts()
    {
        _shortcutBack = Screen.ShortcutBack;
        _shortcutDesktop = Screen.ShortcutDesktop;
        _shortcutRecent = Screen.ShortcutRecentTask;
    }

    private void CommitShortcutBack(string? value)
    {
        _shortcutBack = value ?? string.Empty;
        Screen.ShortcutBack = _shortcutBack;
        _rev.Value++;
    }

    private void CommitShortcutDesktop(string? value)
    {
        _shortcutDesktop = value ?? string.Empty;
        Screen.ShortcutDesktop = _shortcutDesktop;
        _rev.Value++;
    }

    private void CommitShortcutRecent(string? value)
    {
        _shortcutRecent = value ?? string.Empty;
        Screen.ShortcutRecentTask = _shortcutRecent;
        _rev.Value++;
    }

    private void OnDetailDesktopClick()
    {
        var command = Screen.DesktopStatus == "open" ? Screen.DisconnectCommand : Screen.OpenCommand;
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }
    }

    // ---------------------------------------------------------------- 跨设备剪贴板

    private ClipboardContentPreview ClipboardPreview => _lastPreview;

    private string ClipboardPreviewText
        => string.IsNullOrWhiteSpace(_lastPreview.Text) ? "剪贴板为空" : _lastPreview.Text;

    private void SyncCapsShortcut() => _capsShortcut = Caps.ClipboardToggleShortcut;

    private void CommitCapsShortcut(string? value)
    {
        _capsShortcut = value ?? string.Empty;
        Caps.ClipboardToggleShortcut = _capsShortcut;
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
            var preview = await ClipboardContentReader.ReadAsync(6).ConfigureAwait(true);
            if (!SamePreview(preview, _lastPreview))
            {
                _lastPreview = preview;
                _rev.Value++;
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException
            or InvalidOperationException or IOException)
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

    private async Task OpenClipboardHistoryAsync()
    {
        if (_openingClipboardWindow)
        {
            return;
        }

        _openingClipboardWindow = true;
        var window = ControlCenterWindow.Current;
        window?.SuppressAutoHide();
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
            window?.ResumeAutoHide();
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
