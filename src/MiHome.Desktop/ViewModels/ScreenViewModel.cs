using System.Collections.ObjectModel;
using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 妙享桌面页：共享桌面的打开、激活、断开、返回键与状态。
/// <para>
/// 契约方法：打开 = <c>openSharedDesktop{deviceId}</c>、激活 = <c>activateSharedDesktop{deviceId}</c>、
/// 断开 = <c>disconnectSharedDesktop{reason}</c>、返回键 = <c>sendNavigationCommand{command:"back",down}</c>、
/// 状态 = <c>getSharedDesktopStatus</c> / <c>sharedDesktopStatus</c> 事件（后端为小米电脑管家）。
/// 画面由小米电脑管家自己打开，本端不做 HWND 嵌入。
/// </para>
/// </summary>
public sealed class ScreenViewModel : ObservableObject
{
    private readonly InterconnectSession _hc = AppServices.Interconnect;
    private readonly SettingsService _settings = AppServices.Settings;
    private readonly SharedDesktopOpenPolicy _openPolicy = new();

    private InterconnectDevice? _selectedDevice;
    private string _statusMessage = "就绪";
    private string _desktopStatus = "closed";
    private string _recentAppsStatus = "选择设备后可查看手机最近使用的应用";
    private bool _isBusy;
    private string? _recentAppsDeviceId;
    private int _recentAppsSeq;
    private bool _suppressRecentAppsReload;
    private CancellationTokenSource? _openWatchdog;

    /// <summary>
    /// 15 秒看门狗已经报过「手机没响应」。此时若再次「打开」仍被原生判成 in-progress，
    /// 说明上一轮被强杀留下的会话僵住了（既没有画面、也没有 active 事件），需要先断开清场。
    /// </summary>
    private bool _openStalled;

    /// <summary>
    /// 已经发起过一次打开、正在等手机响应（看门狗未走完）。此期间再点「打开」只提示，
    /// 不再打原生——否则每点一次都会重置看门狗，超时永远等不到，会话卡住时更没机会自愈。
    /// </summary>
    private bool _openRequestPending;

    private bool _sessionResetInFlight;

    /// <summary>正在重启原生宿主（清掉泄漏的投屏会话），期间挡住所有打开动作。</summary>
    private bool _hostRestartInFlight;

    public ScreenViewModel()
    {
        Devices = [];
        RecentApps = [];
        _hc.DevicesChanged += OnDevicesChanged;
        _hc.SharedDesktopStatusChanged += OnSharedDesktopStatus;
        _hc.RecentAppsChanged += OnRecentAppsChanged;
        _hc.NativeErrorReceived += OnNativeError;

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
        _hc.NativeErrorReceived -= OnNativeError;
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
            RecentAppsStatus = _hc.LastError ?? _hc.StatusText;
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
            AppLog.Write($"HC 妙享桌面刷新（概览卡片）：可共享设备 {Devices.Count} 台，状态 {DesktopStatus}");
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

        // 上一次打开还在等手机（看门狗没走完）：重复点击只会无限顺延超时，直接挡掉。
        // 看门狗走完（无论成功还是超时）后 _openRequestPending 会复位，届时可以再点。
        if (_hostRestartInFlight)
        {
            StatusMessage = "互联服务正在重启（清理残留投屏会话），请稍候再点「打开共享桌面」";
            return;
        }

        if (_openRequestPending)
        {
            StatusMessage = $"正在与 {device.DisplayName} 打开共享桌面，请稍候…（若一直没反应，等提示出现后再点一次）";
            AppLog.Write($"HC 共享桌面：上一次打开仍在等待手机响应，忽略重复点击（{device.Id}）");
            return;
        }

        // in-flight 保护：同一时刻只放行一次打开请求，连点 / 重入不再打到原生。
        if (!_openPolicy.TryBegin(device.Id))
        {
            StatusMessage = $"正在与 {device.DisplayName} 打开共享桌面，请稍候…";
            AppLog.Write($"HC 共享桌面：已有打开请求在途，跳过重复调用（{device.Id}）");
            return;
        }

        IsBusy = true;
        try
        {
            // 僵死会话自愈：上一轮会话被强杀 / 异常终止后，原生可能一直回 in-progress，
            // 也可能照样回 accepted、但手机侧已经挂着旧会话，于是「毫无反应」。
            // 只要看门狗报过「没响应」，这次就先发一次断开把会话清掉再打开——
            // 这也是「再点一次打开就会自愈」背后真正要做的事（手机上不会有任何提示，
            // 所以只能由 PC 侧主动拆会话）。
            if (_openStalled && !_sessionResetInFlight)
            {
                _sessionResetInFlight = true;
                try
                {
                    var reset = await client.DisconnectSharedDesktopAsync("reset").ConfigureAwait(true);
                    _openStalled = false;
                    StatusMessage = $"已清理上一轮残留的共享桌面会话，正在重新连接 {device.DisplayName}…";
                    AppLog.Write(
                        $"HC 共享桌面：上一轮无响应，判定会话僵死，已重置" +
                        $"（accepted={reset.Accepted}，reason={reset.Reason ?? "-"}），重发打开请求");
                    await Task.Delay(300).ConfigureAwait(true);
                }
                finally
                {
                    _sessionResetInFlight = false;
                }
            }

            var receipt = await client.OpenSharedDesktopAsync(device.Id).ConfigureAwait(true);
            ApplyOpenReceipt(device, receipt, null);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            DesktopStatus = "failed";
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            _openPolicy.End(device.Id);
        }
    }

    /// <summary>
    /// 按回执语义落状态：<c>shared-desktop-open-in-progress</c> 是「已有任务在途」的幂等拒绝，
    /// 继续当作 opening 等待画面；只有真正未受理的原因才落 failed。
    /// </summary>
    private void ApplyOpenReceipt(InterconnectDevice device, NativeReceipt receipt, string? recentAppTitle)
    {
        var outcome = SharedDesktopOpenPolicy.Classify(receipt);
        if (recentAppTitle is not null && outcome == SharedDesktopOpenOutcome.Failed)
        {
            DesktopStatus = "failed";
            StatusMessage = $"{recentAppTitle} 已不可接续，打开共享桌面失败：{receipt.Reason ?? "原生未受理"}";
            AppLog.Write($"HC 打开共享桌面失败：{device.DisplayName}（{device.Id}），reason={receipt.Reason ?? "-"}");
            return;
        }

        switch (outcome)
        {
            case SharedDesktopOpenOutcome.Accepted:
                DesktopStatus = "opening";
                StatusMessage = recentAppTitle is null
                    ? $"已请求与 {device.DisplayName} 打开共享桌面，请在手机上确认（保持解锁、亮屏）"
                    : $"{recentAppTitle} 已不可接续，已改为打开共享桌面";
                AppLog.Write($"HC 打开共享桌面：{device.DisplayName}（{device.Id}），等待手机确认");
                StartOpenWatchdog(device);
                break;

            case SharedDesktopOpenOutcome.InProgress:
                // 原生已有 active task（重复打开 / 设备正在连接）：按进行中处理，不渲染成失败
                DesktopStatus = "opening";
                StatusMessage = recentAppTitle is null
                    ? $"正在与 {device.DisplayName} 打开共享桌面（原生已有进行中的任务），继续等待画面…"
                    : $"{recentAppTitle} 已不可接续，共享桌面正在打开，继续等待画面…";
                AppLog.Write($"HC 打开共享桌面：{device.DisplayName}（{device.Id}）返回 {receipt.Reason}，" +
                    "按进行中处理，继续等待画面");
                StartOpenWatchdog(device);
                break;

            case SharedDesktopOpenOutcome.AlreadyOpen:
                DesktopStatus = "open";
                StatusMessage = recentAppTitle is null
                    ? $"与 {device.DisplayName} 的共享桌面已打开，等待投屏画面…"
                    : $"{recentAppTitle} 已不可接续，共享桌面已经打开";
                AppLog.Write($"HC 打开共享桌面：{device.DisplayName}（{device.Id}）已打开（already-open）");
                break;

            default:
                DesktopStatus = "failed";
                StatusMessage = $"打开失败：{receipt.Reason ?? "原生未受理"}";
                AppLog.Write($"HC 打开共享桌面失败：{device.DisplayName}（{device.Id}），reason={receipt.Reason ?? "-"}");
                break;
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

        if (!client.IsHostImplemented(InterconnectMethods.ActivateSharedDesktop))
        {
            StatusMessage = $"{_hc.BackendDisplayName}不提供「激活」操作，请直接在共享桌面窗口里操作";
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
            StatusMessage = _hc.LastError ?? _hc.StatusText;
            return;
        }

        try
        {
            var receipt = await client.DisconnectSharedDesktopAsync("user").ConfigureAwait(true);
            CancelOpenWatchdog();
            _openStalled = false;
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
            StatusMessage = _hc.LastError ?? _hc.StatusText;
            return;
        }

        try
        {
            var sent = await client.SendBackNavigationAsync().ConfigureAwait(true);
            StatusMessage = sent
                ? "已发送返回键"
                : $"{_hc.BackendDisplayName}不提供返回键（sendNavigationCommand 不在 supportedMethods 里）";
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.MethodNotFound)
        {
            StatusMessage = $"{_hc.BackendDisplayName}不提供返回键";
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
            RecentAppsStatus = _hc.LastError ?? _hc.StatusText;
            return;
        }

        if (!client.IsHostImplemented(InterconnectMethods.GetRecentApps))
        {
            RecentAppsStatus = $"{_hc.BackendDisplayName}不提供最近应用";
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
                AppLog.Write($"HC 最近应用已失效：{item.Title}（{item.Id}），改为打开共享桌面");

                // 与「打开共享桌面」共用同一份 in-flight 保护，避免两条入口同时打到原生
                if (!_openPolicy.TryBegin(device.Id))
                {
                    StatusMessage = $"{item.Title} 已不可接续，共享桌面正在打开，请稍候…";
                    AppLog.Write($"HC 共享桌面：已有打开请求在途，跳过最近应用回退（{device.Id}）");
                    return;
                }

                try
                {
                    var fallback = await client.OpenSharedDesktopAsync(device.Id).ConfigureAwait(true);
                    ApplyOpenReceipt(device, fallback, item.Title);
                }
                finally
                {
                    _openPolicy.End(device.Id);
                }

                return;
            }

            var receipt = await client.OpenRecentAppAsync(device.Id, item.Id).ConfigureAwait(true);
            AppLog.Write($"HC 打开最近应用：{item.Title}（{item.Id}）accepted={receipt.Accepted}，reason={receipt.Reason ?? "-"}");
            StatusMessage = receipt.Accepted
                ? $"已在共享桌面打开 {item.Title}"
                : DescribeRecentAppOpenFailure(item.Title, receipt.Reason);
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

    private void OnNativeError(NativeError error)
        => AppServices.Post(() => ApplyNativeError(error));

    /// <summary>
    /// 原生业务失败（<c>nativeError</c>）：受理回执只说「本端收下了」，真正的失败几秒后才从这里回来。
    /// <para>
    /// 实测最重要的一种是 <c>Session preempt failed, concurrent business conflict</c>：
    /// 打开请求本端立刻回 <c>accepted:true</c>，10 秒后本端并发会话管理器抢占超时，
    /// 回这句「本端业务忙」。根因是**上一轮投屏会话（kSmartShare 资源）没有释放**，
    /// 而且 <c>disconnectSharedDesktop</c> 也清不掉它——只有重开宿主进程才会清空
    /// （会话表是宿主进程内的内存状态）。所以这里直接自动重启宿主，让用户能真正重试，
    /// 而不是每点一次都白等 10 秒。
    /// </para>
    /// </summary>
    private void ApplyNativeError(NativeError error)
    {
        AppLog.Warn(
            $"HC 原生错误：{error.Code} / {error.Message ?? "-"}" +
            $"（device={error.DeviceId ?? "-"}，operation={error.OperationId ?? "-"}，recoverable={error.Recoverable}）");

        // 别的设备报错不动当前页面状态
        if (!string.IsNullOrEmpty(error.DeviceId) &&
            SelectedDevice is { } selected &&
            !string.Equals(error.DeviceId, selected.Id, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // 画面已经连上（open）时的后续报错不该把状态打回失败，交给 sharedDesktopStatus 收敛
        if (DesktopStatus is not ("opening" or "failed"))
        {
            return;
        }

        CancelOpenWatchdog();
        _openRequestPending = false;
        DesktopStatus = "failed";

        if (error.IsSessionConflict)
        {
            StatusMessage = "打开失败：电脑侧上一轮投屏会话还没释放（原生返回「本端业务忙」），正在重启互联服务…";
            AppLog.Write("HC 共享桌面：判定为本端会话未释放（concurrent business conflict），自动重启原生宿主");
            _ = RestartHostForRetryAsync();
            return;
        }

        StatusMessage = error.IsAlreadyConnecting
            ? "打开失败：设备正在连接中，请等几秒再点一次「打开共享桌面」"
            : error.IsRemoteSwitchOff
                ? "打开失败：手机侧没有开启「妙享桌面」开关，请在手机「小米互联服务」里打开后重试"
                : $"打开失败：{error.Message ?? error.Code}";

        _openStalled = true;
    }

    /// <summary>重启原生宿主（会话表随进程一起清空），成功后提示可以再点一次打开。</summary>
    private async Task RestartHostForRetryAsync()
    {
        if (_hostRestartInFlight)
        {
            return;
        }

        _hostRestartInFlight = true;
        IsBusy = true;
        try
        {
            await _hc.ReconnectAsync().ConfigureAwait(true);
            _openStalled = false;
            _sessionResetInFlight = false;
            StatusMessage = _hc.IsConnected
                ? "互联服务已重启，残留会话已清空，请再点一次「打开共享桌面」"
                : $"互联服务重启失败：{_hc.LastError ?? "未知原因"}，可在设置页点「重新连接」";
            AppLog.Write($"HC 共享桌面：宿主重启完成（connected={_hc.IsConnected}）");
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = $"互联服务重启失败：{ex.Message}";
            AppLog.Warn($"HC 共享桌面：重启宿主失败：{ex.Message}");
        }
        finally
        {
            _hostRestartInFlight = false;
            IsBusy = false;
        }
    }

    private void ApplySharedDesktopStatus(SharedDesktopStatus status)
    {
        var code = status.Reason;

        // 「最近应用」子流程的 reason 不能改写共享桌面主状态：桌面已 active 后，
        // 打开最近应用失败原生仍会发 failed(failed to open recent app)，
        // 照搬会把已经连好的画面判成「打开失败」，返回键也随之禁用。
        if (SharedDesktopStatusPolicy.IsRecentAppReason(code))
        {
            if (DesktopStatus is "open" or "opening")
            {
                var hint = DescribeSharedDesktopStatus(DesktopStatus, code);
                if (!string.IsNullOrWhiteSpace(hint))
                {
                    StatusMessage = hint;
                }
            }

            AppLog.Write($"HC 共享桌面：最近应用子状态 {status.Status}（reason={code}），主状态保持 {DesktopStatus}");
            return;
        }

        // 状态查询抖动：画面已经连上后，原生查询偶尔还回一次 opening（reason 为空）。
        // 这不是会话真的退回去了，照搬会让界面从「共享中」闪回「正在连接」，也会让最近应用
        // 被误判成「桌面没连上」。带 reason 的 opening 才算真实的新一轮发起。
        if (DesktopStatus == "open" && SharedDesktopStatusPolicy.IsEmptyOpening(status.Status, code))
        {
            AppLog.Write($"HC 共享桌面：状态查询回 opening（reason=-），画面已连接，忽略该抖动");
            return;
        }

        DesktopStatus = SharedDesktopStatusPolicy.Normalize(status.Status);

        // 真正连上 / 已经关闭，就不再是「卡住的打开请求」
        if (DesktopStatus is "open" or "closed")
        {
            _openStalled = false;
        }

        // 状态一旦离开 opening，就不再需要超时看门狗
        if (DesktopStatus != "opening")
        {
            CancelOpenWatchdog();
        }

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
        // 「最近应用」子流程：共享桌面本身还连着，不能渲染成「打开失败」
        SharedDesktopStatusPolicy.OpenRecentAppAcceptedReason => "已请求在手机上打开最近应用，等待手机响应…",
        SharedDesktopStatusPolicy.OpenRecentAppFailedReason =>
            "最近应用未能在手机上打开（可能已退出或不允许接续）；共享桌面保持连接，请在手机上打开后再试",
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
    /// 最近应用打不开时给用户看的一句话。原生的 <c>failed to open recent app</c> 是**本地瞬时判定**
    /// （与受理回执同一毫秒返回，没有手机往返），通常是该应用在手机侧已经没有可接续的任务；
    /// 按界面约定原始码只进日志，界面说人话并给出下一步。
    /// </summary>
    private static string DescribeRecentAppOpenFailure(string title, string? reason)
    {
        // 会话还在打开 / 僵住时点最近应用，原生一律回 in-progress（幂等拒绝），不是「应用不可接续」
        if (string.Equals(reason, SharedDesktopOpenPolicy.OpenInProgressReason, StringComparison.OrdinalIgnoreCase))
        {
            return $"共享桌面正在连接，暂时打不开 {title}，等画面出来后再试";
        }

        if (string.Equals(reason, SharedDesktopStatusPolicy.OpenRecentAppFailedReason, StringComparison.OrdinalIgnoreCase))
        {
            return $"{title} 未能在手机上打开：该应用可能已退出或不允许接续，请在手机上重新打开后再试";
        }

        return $"打开 {title} 未受理：手机没有接受这次接续请求，可在手机上打开后再试";
    }

    /// <summary>
    /// 打开请求的超时看门狗：原生在手机未解锁时只回 <c>command-accepted</c>，
    /// 之后不再有任何事件，界面会一直停在「正在连接…」。15 秒还没有进展就如实提示。
    /// </summary>
    private void StartOpenWatchdog(InterconnectDevice device)
    {
        CancelOpenWatchdog();

        var cts = new CancellationTokenSource();
        _openWatchdog = cts;
        _openRequestPending = true;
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

        // 超时到点先补查一次真实状态：实测出现过看门狗报「没响应」后 0.3 秒就到 active 的误报，
        // 直接下结论会让用户以为失败（其实画面已经出来了）。
        SharedDesktopStatus? latest = null;
        try
        {
            if (_hc.Client is { } client)
            {
                latest = await client.GetSharedDesktopStatusAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            AppLog.Warn($"HC 共享桌面：超时后补查状态失败：{ex.Message}");
        }

        AppServices.Post(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            _openRequestPending = false;

            if (latest is not null)
            {
                ApplySharedDesktopStatus(latest);
            }

            if (DesktopStatus != "opening")
            {
                return;
            }

            StatusMessage =
                $"「{device.DisplayName}」没有响应共享桌面请求：请确认手机已解锁亮屏、与电脑在同一网络。" +
                "若手机上连弹窗都没有，说明请求没送到手机——请先在手机上强制停止「小米互联服务」再重新打开" +
                "（电脑侧的残留会话会在下次点「打开」时自动清理）。";
            _openStalled = true;
            AppLog.Write($"HC 共享桌面 15 秒仍在 opening（{device.DisplayName} / {device.Id}），提示用户重试");
        });
    }

    private void CancelOpenWatchdog()
    {
        var cts = _openWatchdog;
        _openWatchdog = null;
        _openRequestPending = false;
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
