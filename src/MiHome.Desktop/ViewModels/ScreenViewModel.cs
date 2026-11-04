using System.Collections.ObjectModel;
using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 妙享桌面页：共享桌面的打开、激活、断开、返回键与状态。
/// <para>
/// 主口径是 HyperConnect：打开 = <c>openSharedDesktop{deviceId}</c>、激活 = <c>activateSharedDesktop{deviceId}</c>、
/// 断开 = <c>disconnectSharedDesktop{reason}</c>、返回键 = <c>sendNavigationCommand{command:"back",down}</c>、
/// 状态 = <c>getSharedDesktopStatus</c> / <c>sharedDesktopStatus</c> 事件、HWND 嵌入走 <c>MirrorWindowHost</c>。
/// </para>
/// </summary>
public sealed class ScreenViewModel : ObservableObject
{
    private readonly InterconnectSession _hc = AppServices.Interconnect;
    private readonly SettingsService _settings = AppServices.Settings;

    private InterconnectDevice? _selectedDevice;
    private string _statusMessage = "就绪";
    private string _desktopStatus = "closed";
    private string _recentAppsStatus = "选择设备后可查看手机最近使用的应用";
    private bool _isBusy;
    private bool _embedMirrorWindow;
    private string _mirrorStatusText = "未共享桌面（打开共享桌面后这里会显示投屏画面）";
    private string? _recentAppsDeviceId;
    private int _recentAppsSeq;
    private bool _suppressRecentAppsReload;
    private CancellationTokenSource? _openWatchdog;

    public ScreenViewModel()
    {
        Devices = [];
        RecentApps = [];
        _embedMirrorWindow = _settings.EmbedMirrorWindow;
        _hc.DevicesChanged += OnDevicesChanged;
        _hc.SharedDesktopStatusChanged += OnSharedDesktopStatus;
        _hc.RecentAppsChanged += OnRecentAppsChanged;

        RefreshCommand = TrackAsync(RefreshAsync, () => !IsBusy, ShowError);
        OpenCommand = TrackAsync(OpenAsync, () => SelectedDevice is not null && !IsBusy, ShowError);
        ActivateCommand = TrackAsync(ActivateAsync, () => SelectedDevice is not null && !IsBusy, ShowError);
        DisconnectCommand = TrackAsync(DisconnectAsync, () => SelectedDevice is not null && !IsBusy, ShowError);
        BackCommand = TrackAsync(SendBackAsync, () => DesktopStatus == "open" && !IsBusy, ShowError);
        ResetShortcutsCommand = TrackAsync(ResetShortcutsAsync, null, ShowError);
        RefreshRecentAppsCommand = TrackAsync(LoadRecentAppsAsync, () => SelectedDevice is not null && !IsBusy, ShowError);
    }

    /// <summary>可共享桌面的设备（HC 能力位 <c>sharedDesktop</c> / <c>screenMirroring</c>）。</summary>
    public ObservableCollection<InterconnectDevice> Devices { get; }

    public InterconnectDevice? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (SetProperty(ref _selectedDevice, value))
            {
                // 换设备就重新拉一次最近应用（HC 的 getRecentApps 必须带 deviceId）。
                // 列表刷新时会由 RefreshAsync 统一拉一次，避免重复往返。
                if (!_suppressRecentAppsReload)
                {
                    _ = LoadRecentAppsAsync();
                }
            }
        }
    }

    /// <summary>共享桌面状态：closed / opening / open / interrupted / failed。</summary>
    public string DesktopStatus
    {
        get => _desktopStatus;
        private set
        {
            if (SetProperty(ref _desktopStatus, value))
            {
                OnPropertyChanged(nameof(DesktopStatusText));
                OnPropertyChanged(nameof(CanSendBack));
            }
        }
    }

    public bool CanSendBack => DesktopStatus == "open";

    public string DesktopStatusText => DesktopStatus switch
    {
        "closed" => "未共享",
        "opening" => "正在连接…",
        "open" => "共享中",
        "interrupted" => "已中断",
        "failed" => "打开失败",
        _ => DesktopStatus,
    };

    /// <summary>是否把原生投屏窗口嵌入本窗口（关闭时使用 MiScreenShare.exe 的独立窗口）。</summary>
    public bool EmbedMirrorWindow
    {
        get => _embedMirrorWindow;
        set
        {
            if (SetProperty(ref _embedMirrorWindow, value))
            {
                _settings.EmbedMirrorWindow = value;
                UpdateMirrorStatus(value ? MirrorHostState.Waiting : MirrorHostState.Detached);
            }
        }
    }

    public string MirrorStatusText
    {
        get => _mirrorStatusText;
        private set => SetProperty(ref _mirrorStatusText, value);
    }

    public void UpdateMirrorStatus(MirrorHostState state) => MirrorStatusText = state switch
    {
        MirrorHostState.Waiting => "共享桌面已打开，正在等待投屏画面窗口…",
        MirrorHostState.Embedded => "投屏画面已嵌入当前窗口（键盘鼠标仍由原生宿主接管）",
        MirrorHostState.Detached => "使用原生投屏独立窗口（MiScreenShare.exe）",
        MirrorHostState.Failed => "投屏画面嵌入失败，已回退到原生独立窗口",
        _ => "未共享桌面（打开共享桌面后这里会显示投屏画面）",
    };

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public ICommand RefreshCommand { get; }

    /// <summary>打开共享桌面（HC <c>openSharedDesktop</c>）。</summary>
    public ICommand OpenCommand { get; }

    /// <summary>激活已打开的共享桌面（HC <c>activateSharedDesktop</c>）。</summary>
    public ICommand ActivateCommand { get; }

    public ICommand DisconnectCommand { get; }

    /// <summary>返回键：HC <c>sendNavigationCommand{command:"back",down}</c>。</summary>
    public ICommand BackCommand { get; }

    public ICommand ResetShortcutsCommand { get; }

    // ---------------------------------------------------------------- 最近应用

    /// <summary>当前设备的最近应用（HC <c>getRecentApps{deviceId}</c>）。</summary>
    public ObservableCollection<RecentAppItem> RecentApps { get; }

    /// <summary>列表为空 / 未加载时给界面用的一句话。</summary>
    public string RecentAppsStatus
    {
        get => _recentAppsStatus;
        private set => SetProperty(ref _recentAppsStatus, value);
    }

    public bool HasRecentApps => RecentApps.Count > 0;

    public ICommand RefreshRecentAppsCommand { get; }

    // ---------------------------------------------------------------- 妙享桌面设置（本地持久化）

    public bool TaskbarEntry
    {
        get => _settings.SharedDesktopTaskbarEntry;
        set
        {
            if (value == _settings.SharedDesktopTaskbarEntry)
            {
                return;
            }

            _settings.SharedDesktopTaskbarEntry = value;
            OnPropertyChanged();
        }
    }

    public bool AutoHideTitleBar
    {
        get => _settings.SharedDesktopAutoHideTitleBar;
        set
        {
            if (value == _settings.SharedDesktopAutoHideTitleBar)
            {
                return;
            }

            _settings.SharedDesktopAutoHideTitleBar = value;
            OnPropertyChanged();
        }
    }

    public string ShortcutBack
    {
        get => _settings.SharedDesktopShortcutBack;
        set => SetShortcut(_settings.SharedDesktopShortcutBack, value, v => _settings.SharedDesktopShortcutBack = v, nameof(ShortcutBack));
    }

    public string ShortcutDesktop
    {
        get => _settings.SharedDesktopShortcutDesktop;
        set => SetShortcut(_settings.SharedDesktopShortcutDesktop, value, v => _settings.SharedDesktopShortcutDesktop = v, nameof(ShortcutDesktop));
    }

    public string ShortcutRecentTask
    {
        get => _settings.SharedDesktopShortcutRecentTask;
        set => SetShortcut(_settings.SharedDesktopShortcutRecentTask, value, v => _settings.SharedDesktopShortcutRecentTask = v, nameof(ShortcutRecentTask));
    }

    // ---------------------------------------------------------------- 屏幕镜像设置

    public int ControlBarPosition
    {
        get => _settings.MirrorControlBarPosition;
        set
        {
            if (value == _settings.MirrorControlBarPosition)
            {
                return;
            }

            _settings.MirrorControlBarPosition = value;
            OnPropertyChanged();
        }
    }

    public int AspectMode
    {
        get => _settings.MirrorAspectMode;
        set
        {
            if (value == _settings.MirrorAspectMode)
            {
                return;
            }

            _settings.MirrorAspectMode = value;
            OnPropertyChanged();
        }
    }

    public int AudioOutput
    {
        get => _settings.MirrorAudioOutput;
        set
        {
            if (value == _settings.MirrorAudioOutput)
            {
                return;
            }

            _settings.MirrorAudioOutput = value;
            OnPropertyChanged();
        }
    }

    public bool ControlBarHidden
    {
        get => ControlBarPosition == 0;
        set
        {
            if (value)
            {
                ControlBarPosition = 0;
                NotifyControlBar();
            }
        }
    }

    public bool ControlBarLeft
    {
        get => ControlBarPosition == 1;
        set
        {
            if (value)
            {
                ControlBarPosition = 1;
                NotifyControlBar();
            }
        }
    }

    public bool ControlBarRight
    {
        get => ControlBarPosition == 2;
        set
        {
            if (value)
            {
                ControlBarPosition = 2;
                NotifyControlBar();
            }
        }
    }

    private void NotifyControlBar()
    {
        OnPropertyChanged(nameof(ControlBarPosition));
        OnPropertyChanged(nameof(ControlBarHidden));
        OnPropertyChanged(nameof(ControlBarLeft));
        OnPropertyChanged(nameof(ControlBarRight));
    }

    private void SetShortcut(string current, string value, Action<string> apply, string name)
    {
        if (value == current)
        {
            return;
        }

        apply(value);
        OnPropertyChanged(name);
    }

    private Task ResetShortcutsAsync()
    {
        _settings.SharedDesktopShortcutBack = "Alt+B";
        _settings.SharedDesktopShortcutDesktop = "Alt+H";
        _settings.SharedDesktopShortcutRecentTask = "Alt+R";
        OnPropertyChanged(nameof(ShortcutBack));
        OnPropertyChanged(nameof(ShortcutDesktop));
        OnPropertyChanged(nameof(ShortcutRecentTask));
        StatusMessage = "快捷键已恢复默认";
        return Task.CompletedTask;
    }

    public void Detach()
    {
        _hc.DevicesChanged -= OnDevicesChanged;
        _hc.SharedDesktopStatusChanged -= OnSharedDesktopStatus;
        _hc.RecentAppsChanged -= OnRecentAppsChanged;
        CancelOpenWatchdog();
    }

    public async Task RefreshAsync()
    {
        await _hc.InitializeAsync().ConfigureAwait(true);

        var client = _hc.Client;
        if (client is null)
        {
            StatusMessage = _hc.LastError ?? _hc.StatusText;
            ApplyRecentApps([]);
            RecentAppsStatus = _hc.LastError ?? "尚未连接 HyperConnect 原生宿主";
            return;
        }

        IsBusy = true;
        try
        {
            _suppressRecentAppsReload = true;
            try
            {
                ApplyDevices(await client.ListDevicesAsync().ConfigureAwait(true));
            }
            finally
            {
                _suppressRecentAppsReload = false;
            }

            ApplySharedDesktopStatus(await client.GetSharedDesktopStatusAsync().ConfigureAwait(true));
            await LoadRecentAppsAsync().ConfigureAwait(true);

            StatusMessage = Devices.Count == 0
                ? "未发现可共享桌面的设备"
                : $"已加载 {Devices.Count} 台可共享桌面的设备";
            AppLog.Write($"HC 妙享桌面页刷新：可共享设备 {Devices.Count} 台，状态 {DesktopStatus}");
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task OpenAsync()
    {
        var client = _hc.Client;
        var device = SelectedDevice;
        if (client is null || device is null)
        {
            StatusMessage = _hc.LastError ?? "先选择一台设备";
            return;
        }

        IsBusy = true;
        try
        {
            var receipt = await client.OpenSharedDesktopAsync(device.Id).ConfigureAwait(true);
            if (!receipt.Accepted)
            {
                DesktopStatus = "failed";
                StatusMessage = $"打开失败：{receipt.Reason ?? "原生未受理"}";
                return;
            }

            DesktopStatus = "opening";
            StatusMessage = $"已请求与 {device.DisplayName} 打开共享桌面，请在手机上确认（保持解锁、亮屏）";
            AppLog.Write($"HC 打开共享桌面：{device.DisplayName}（{device.Id}），等待手机确认");
            StartOpenWatchdog(device);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            DesktopStatus = "failed";
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ActivateAsync()
    {
        var client = _hc.Client;
        var device = SelectedDevice;
        if (client is null || device is null)
        {
            StatusMessage = _hc.LastError ?? "先选择一台设备";
            return;
        }

        try
        {
            var receipt = await client.ActivateSharedDesktopAsync(device.Id).ConfigureAwait(true);
            StatusMessage = receipt.Accepted
                ? $"已激活与 {device.DisplayName} 的共享桌面"
                : $"激活失败：{receipt.Reason ?? "原生未受理"}";
            if (receipt.Accepted)
            {
                DesktopStatus = "open";
            }
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = ex.Message;
        }
    }

    private async Task DisconnectAsync()
    {
        var client = _hc.Client;
        if (client is null)
        {
            StatusMessage = _hc.LastError ?? "尚未连接 HyperConnect 原生宿主";
            return;
        }

        try
        {
            var receipt = await client.DisconnectSharedDesktopAsync("user").ConfigureAwait(true);
            CancelOpenWatchdog();
            DesktopStatus = "closed";
            StatusMessage = receipt.Accepted ? "已断开共享桌面" : $"断开未受理：{receipt.Reason ?? "未知"}";
            AppLog.Write("HC 断开共享桌面");
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = ex.Message;
        }
    }

    /// <summary>返回键：HC 用按下 + 抬起两帧。</summary>
    private async Task SendBackAsync()
    {
        var client = _hc.Client;
        if (client is null)
        {
            return;
        }

        try
        {
            var sent = await client.SendBackNavigationAsync().ConfigureAwait(true);
            StatusMessage = sent
                ? "已发送返回键"
                : "当前原生宿主未实现返回键（sendNavigationCommand 不在 supportedMethods 里）";
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.MethodNotFound)
        {
            StatusMessage = "当前原生宿主未实现返回键";
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = ex.Message;
        }
    }

    /// <summary>
    /// 拉取当前设备的最近应用。
    /// <para>
    /// HC 的 <c>getRecentApps</c> **必须带 deviceId**（空参数实测一律回空列表），
    /// 所以这里跟着 <see cref="SelectedDevice"/> 走，设备切换时旧结果直接丢弃。
    /// </para>
    /// </summary>
    private async Task LoadRecentAppsAsync()
    {
        var client = _hc.Client;
        var device = SelectedDevice;
        var seq = ++_recentAppsSeq;
        _recentAppsDeviceId = device?.Id;

        ApplyRecentApps([]);

        if (device is null)
        {
            RecentAppsStatus = "选择设备后可查看手机最近使用的应用";
            return;
        }

        if (client is null)
        {
            RecentAppsStatus = _hc.LastError ?? "尚未连接 HyperConnect 原生宿主";
            return;
        }

        RecentAppsStatus = "正在读取最近应用…";
        try
        {
            var apps = await client.GetRecentAppsAsync(device.Id).ConfigureAwait(true);
            if (seq != _recentAppsSeq ||
                !string.Equals(_recentAppsDeviceId, device.Id, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            ApplyRecentApps(apps);
            RecentAppsStatus = apps.Count == 0
                ? $"{device.DisplayName} 当前没有可接续的最近应用"
                : $"共 {apps.Count} 个最近应用";
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            RecentAppsStatus = $"最近应用读取失败：{ex.Message}";
        }
    }

    private void ApplyRecentApps(IReadOnlyList<RecentApp> apps)
    {
        RecentApps.Clear();
        foreach (var app in apps)
        {
            var item = new RecentAppItem(app, OpenRecentAppAsync, DisconnectRecentAppAsync);
            RecentApps.Add(item);
            _ = item.EnsureIconAsync();
        }

        OnPropertyChanged(nameof(HasRecentApps));
    }

    /// <summary>
    /// 打开最近应用：先 <c>checkAppIsValid</c>，失效就回退到打开手机桌面（与 HC 的处理一致），
    /// 有效才 <c>openRecentApp</c>。
    /// </summary>
    private async Task OpenRecentAppAsync(RecentAppItem? item)
    {
        var client = _hc.Client;
        var device = SelectedDevice;
        if (item is null || client is null || device is null)
        {
            return;
        }

        item.IsBusy = true;
        try
        {
            if (!await client.CheckAppIsValidAsync(device.Id, item.Id).ConfigureAwait(true))
            {
                var fallback = await client.OpenSharedDesktopAsync(device.Id).ConfigureAwait(true);
                StatusMessage = fallback.Accepted
                    ? $"{item.Title} 已不可接续，已改为打开共享桌面"
                    : $"{item.Title} 已不可接续，打开共享桌面失败：{fallback.Reason ?? "原生未受理"}";
                return;
            }

            var receipt = await client.OpenRecentAppAsync(device.Id, item.Id).ConfigureAwait(true);
            StatusMessage = receipt.Accepted
                ? $"已在共享桌面打开 {item.Title}"
                : $"打开 {item.Title} 失败：{receipt.Reason ?? "原生未受理"}";
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            item.IsBusy = false;
        }
    }

    private async Task DisconnectRecentAppAsync(RecentAppItem? item)
    {
        var client = _hc.Client;
        var device = SelectedDevice;
        if (item is null || client is null || device is null)
        {
            return;
        }

        item.IsBusy = true;
        try
        {
            var receipt = await client.DisconnectRecentAppAsync(device.Id, item.Id).ConfigureAwait(true);
            StatusMessage = receipt.Accepted
                ? $"已断开 {item.Title}"
                : $"断开 {item.Title} 未受理：{receipt.Reason ?? "未知"}";
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            item.IsBusy = false;
        }
    }

    private void OnRecentAppsChanged(RecentAppsChange change)
        => AppServices.Post(() =>
        {
            var device = SelectedDevice;
            if (device is null || !string.Equals(change.DeviceId, device.Id, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            ApplyRecentApps(change.Apps);
            RecentAppsStatus = change.Apps.Count == 0
                ? $"{device.DisplayName} 当前没有可接续的最近应用"
                : $"共 {change.Apps.Count} 个最近应用";
        });

    private void OnDevicesChanged(IReadOnlyList<InterconnectDevice> devices)
        => AppServices.Post(() => ApplyDevices(devices));

    private void OnSharedDesktopStatus(SharedDesktopStatus status)
        => AppServices.Post(() => ApplySharedDesktopStatus(status));

    private void ApplySharedDesktopStatus(SharedDesktopStatus status)
    {
        DesktopStatus = status.Status?.ToLowerInvariant() switch
        {
            "open" or "opened" => "open",
            "opening" or "connecting" => "opening",
            "interrupted" => "interrupted",
            "failed" => "failed",
            "closed" or null or "" => "closed",
            _ => status.Status!.ToLowerInvariant(),
        };

        // 状态一旦离开 opening，就不再需要超时看门狗
        if (DesktopStatus != "opening")
        {
            CancelOpenWatchdog();
        }

        var code = status.Reason;
        var text = DescribeSharedDesktopStatus(DesktopStatus, code);
        if (!string.IsNullOrWhiteSpace(text))
        {
            StatusMessage = text;
        }

        // 原生 reason 是英文内部码（mirror-closed / main-window-closed …）：界面显示中文，
        // 原始码只进日志，出问题时能直接对照 AIoT 日志定位。
        AppLog.Write($"HC 共享桌面状态：{status.Status}（reason={code ?? "-"}）");
    }

    /// <summary>把原生的状态 / reason 码翻成用户能看懂的一句话。</summary>
    private static string? DescribeSharedDesktopStatus(string status, string? reason) => reason switch
    {
        "command-accepted" => "已向手机发起共享桌面请求，请保持手机解锁亮屏并在弹窗中允许",
        "mirror-connecting" => "正在与手机建立投屏通道…",
        "mirror-connected" => "已开始共享桌面",
        "command-closed" => "已断开共享桌面",
        "already-closed" => "共享桌面已经关闭",
        // 手机锁屏 / 息屏 / 切到安全界面时，手机侧会报告主屏不可见，原生随即终止投屏
        "main-window-closed" => "投屏已结束：手机主屏不再可见（锁屏、息屏或停在了安全界面）",
        "mirror-closed" => "投屏通道已断开（手机锁屏、切换应用或网络中断），可点「打开共享桌面」重试",
        _ => status switch
        {
            "open" => "共享中",
            "interrupted" => "投屏已中断，可点「打开共享桌面」重试",
            "failed" => string.IsNullOrWhiteSpace(reason) ? "打开失败" : $"打开失败：{reason}",
            _ => null,
        },
    };

    /// <summary>
    /// 打开请求的超时看门狗：原生在手机未解锁时只回 <c>command-accepted</c>，
    /// 之后不再有任何事件，界面会一直停在「正在连接…」。15 秒还没有进展就如实提示。
    /// </summary>
    private void StartOpenWatchdog(InterconnectDevice device)
    {
        CancelOpenWatchdog();

        var cts = new CancellationTokenSource();
        _openWatchdog = cts;
        AppLog.Write("HC 共享桌面：等待手机响应（15 秒超时监控已启动）");
        _ = WatchOpenAsync(device, cts.Token);
    }

    private async Task WatchOpenAsync(InterconnectDevice device, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            AppLog.Write("HC 共享桌面：手机已响应，超时监控取消");
            return;
        }

        AppServices.Post(() =>
        {
            if (cancellationToken.IsCancellationRequested || DesktopStatus != "opening")
            {
                return;
            }

            StatusMessage =
                $"手机没有响应共享桌面请求：请确认「{device.DisplayName}」已解锁并亮屏，" +
                "在手机弹窗里点允许，然后重试";
            AppLog.Write($"HC 共享桌面 15 秒仍在 opening（{device.DisplayName} / {device.Id}），提示用户重试");
        });
    }

    private void CancelOpenWatchdog()
    {
        var cts = _openWatchdog;
        _openWatchdog = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void ApplyDevices(IReadOnlyList<InterconnectDevice> devices)
    {
        var previousId = SelectedDevice?.Id;
        var supported = devices.Where(CanShareDesktop).ToList();

        Devices.Clear();
        foreach (var device in supported)
        {
            Devices.Add(device);
        }

        SelectedDevice = (previousId is null ? null : Devices.FirstOrDefault(d => d.Id == previousId))
            ?? Devices.FirstOrDefault(d => d.IsOnline)
            ?? Devices.FirstOrDefault();
    }

    /// <summary>可共享桌面的设备判定（HC 能力位）：<c>sharedDesktop</c> 或 <c>screenMirroring</c>。</summary>
    private static bool CanShareDesktop(InterconnectDevice device)
        => device.Capabilities.SharedDesktop || device.Capabilities.ScreenMirroring;

    private void ShowError(Exception ex) => StatusMessage = ex.Message;
}
