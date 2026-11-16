using System.Collections.ObjectModel;
using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 设备页：设备列表、常用、移除、扫码添加。
/// <para>
/// 契约客户端是 <see cref="InterconnectClient"/>（后端为小米电脑管家）：
/// 列表 = <c>listDevices</c>、常用 = <c>switchDevice</c>、移除 = <c>removeDevice</c>、
/// 扫码 = <c>requestAddDeviceQr</c> / <c>cancelAddDeviceQr</c>。
/// 响铃（<c>ringDevice</c>）在该后端未实现，能力不提供。
/// </para>
/// </summary>
public sealed class DevicesViewModel : ObservableObject
{
    private readonly InterconnectSession _hc = AppServices.Interconnect;

    /// <summary>本机隐藏的设备（扫码重新添加后恢复）。</summary>
    private readonly HashSet<string> _hiddenDeviceIds = new(StringComparer.Ordinal);

    /// <summary>设备电量缓存（idhash → 电量）：设备列表与 <c>deviceBatteryChanged</c> 共用。</summary>
    private readonly Dictionary<string, DeviceBattery> _batteries = new(StringComparer.OrdinalIgnoreCase);

    private bool _isRinging;
    private InterconnectDevice? _selectedDevice;

    /// <summary>正在重建设备列表（<see cref="ApplyDevices"/>）；期间下拉列表回写的 null 选择要忽略。</summary>
    private bool _rebuildingDevices;
    private string _statusMessage = "正在加载设备…";
    private bool _isBusy;
    private bool _qrActive;
    private string _qrStatus = string.Empty;
    private string _qrValue = string.Empty;
    private string? _qrSessionId;

    /// <summary>扫码会话建立前到达的状态事件（事件可能早于 <c>requestAddDeviceQr</c> 的返回）。</summary>
    private AddDeviceQrStatus? _pendingQrStatus;

    private string _transferStatusText = string.Empty;
    private double _transferPercent;
    private bool _hasActiveTransfer;
    private bool _isSending;

    /// <summary>当前账号 uid：本地设备历史按 uid 分组，合并前要选对分组。</summary>
    private string _accountUserId = string.Empty;

    /// <summary>历史合并日志的去重键（账号 + 台数），只在变化时落一行。</summary>
    private string _historyLoggedKey = string.Empty;

    public DevicesViewModel()
    {
        Devices = [];
        Features = [];
        _hc.DevicesChanged += OnDevicesChanged;
        _hc.StateChanged += OnSessionStateChanged;
        _hc.AddDeviceQrStatusChanged += OnAddDeviceQrStatus;
        _hc.TransferProgressReceived += OnTransferProgress;
        _hc.RingStatusChanged += OnRingStatusChanged;
        _hc.DeviceBatteryChanged += OnDeviceBatteryChanged;

        RefreshCommand = TrackAsync(RefreshAsync, () => !IsBusy, ShowError);
        SwitchCommand = TrackAsync(PinAsync, () => HasSelectedDevice && !IsBusy, ShowError);
        RemoveCommand = TrackAsync(RemoveAsync, () => HasSelectedDevice && !IsBusy, ShowError);
        AddDeviceCommand = TrackAsync(AddDeviceAsync, () => !IsBusy, ShowError);
        CancelAddDeviceCommand = TrackAsync(CancelAddDeviceAsync, () => IsQrActive, ShowError);
        RingCommand = TrackAsync(ToggleRingAsync, () => CanRing && !IsBusy, ShowError);
    }

    public ObservableCollection<InterconnectDevice> Devices { get; }

    /// <summary>
    /// 妙享桌面 + 最近应用（概览页右侧卡片直接用它的命令与状态）。
    /// <para>
    /// 独立成一个 VM：它自带设备筛选（只留能力位 <c>sharedDesktop</c> 的设备）、
    /// 打开看门狗、<c>nativeError</c> 收敛等状态机，和本页的设备列表语义不同，
    /// 硬合并只会让两边状态互相污染。选中设备由本页统一驱动（见 <see cref="SelectedDevice"/>）。
    /// </para>
    /// </summary>
    public ScreenViewModel Screen { get; } = new();

    /// <summary>
    /// 小米互传的状态机（原「文件互传」独立页已并入概览卡片）。
    /// 它自己维护任务列表、待确认请求、取消/接收命令与轮询，卡片只取其中需要的几项。
    /// </summary>
    public TransfersViewModel Transfers { get; } = new();

    /// <summary>当前设备的功能项清单（能力位 + 宿主实现状态，三态如实展示）。</summary>
    public ObservableCollection<DeviceFeature> Features { get; }

    public bool HasFeatures => Features.Count > 0;

    /// <summary>「对方开放了 N 项」；未选设备时给出提示。</summary>
    public string FeatureSummaryText => SelectedDevice is null
        ? "先选择一台设备"
        : DeviceFeatureCatalog.Summarize(Features);

    public string DeviceCountText => Devices.Count == 0 ? "暂无设备" : $"{Devices.Count} 台设备";

    public bool HasDevices => Devices.Count > 0;

    public string CurrentDeviceName => SelectedDevice?.DisplayName ?? "未连接设备";

    public string DeviceKindText => SelectedDevice?.Type.ToLowerInvariant() switch
    {
        "phone" => "手机",
        "pad" or "tablet" => "平板",
        "tv" => "电视",
        "car" => "车机",
        "earphone" or "earbuds" => "耳机",
        "camera" => "相机",
        null or "" => "设备",
        _ => "设备",
    };

    public bool IsPadDevice => SelectedDevice?.Type.ToLowerInvariant() is "pad" or "tablet";

    public bool IsPhoneDevice => SelectedDevice?.Type.ToLowerInvariant() == "phone";

    public bool ShowPhoneHero => HasSelectedDevice && IsPhoneDevice;

    public bool ShowPadHero => HasSelectedDevice && IsPadDevice;

    public bool ShowEmptyState => !HasSelectedDevice;

    public string FileTransferHint => SelectedDevice is null
        ? "先选择一台设备，再发送文件"
        : SelectedDevice.Capabilities.FileTransfer
            ? "把文件拖到这张卡片上，或点「选择文件」发送"
            : "当前设备不支持小米互传";

    public bool HasSelectedDevice => SelectedDevice is not null;

    // ---------------------------------------------------------------- 互传（能力卡片内）

    /// <summary>当前设备能否直接接收文件（在线 + 有 <c>fileTransfer</c> 能力位 + 宿主已连接）。</summary>
    public bool CanSendFiles => _hc.IsConnected &&
        SelectedDevice is { IsOnline: true } device &&
        device.Capabilities.FileTransfer;

    /// <summary>当前后端是否提供扫码添加（XPM 没有 <c>requestAddDeviceQr</c>）。</summary>
    public bool CanAddDeviceQr =>
        _hc.Client?.IsHostImplemented(InterconnectMethods.RequestAddDeviceQr) == true;

    /// <summary>当前后端是否提供移除设备（XPM 没有 <c>removeDevice</c>）。</summary>
    public bool CanRemoveDevice =>
        _hc.Client?.IsHostImplemented(InterconnectMethods.RemoveDevice) == true;

    /// <summary>当前设备能否响铃（在线 + 能力位 <c>ring</c> + 宿主实现了 <c>ringDevice</c>）。</summary>
    public bool CanRing => _hc.IsConnected &&
        SelectedDevice is { IsOnline: true } device &&
        device.Capabilities.Ring &&
        _hc.Client?.IsHostImplemented(InterconnectMethods.RingDevice) == true;

    /// <summary>是否正在响铃（由 <c>ringStatusChanged</c> 收敛，不用请求值猜测）。</summary>
    public bool IsRinging
    {
        get => _isRinging;
        private set
        {
            if (SetProperty(ref _isRinging, value))
            {
                OnPropertyChanged(nameof(RingActionText));
            }
        }
    }

    /// <summary>响铃按钮文案：响铃中变成「停止响铃」。</summary>
    public string RingActionText => IsRinging ? "停止响铃" : "响铃查找";

    /// <summary>当前设备的电量文案（未知时为空串）。</summary>
    public string BatteryStatusText => SelectedDevice is not null
        && _batteries.TryGetValue(SelectedDevice.Id, out var battery)
            ? battery.Text
            : string.Empty;

    public bool HasBattery => BatteryStatusText.Length > 0;

    /// <summary>最近一次发送的状态文案（卡片内联显示）。</summary>
    public string TransferStatusText
    {
        get => _transferStatusText;
        private set
        {
            if (SetProperty(ref _transferStatusText, value))
            {
                OnPropertyChanged(nameof(HasTransferStatus));
            }
        }
    }

    /// <summary>当前传输进度（0-100，HC 模型的 Percent 是 0-1）。</summary>
    public double TransferPercent
    {
        get => _transferPercent;
        private set => SetProperty(ref _transferPercent, value);
    }

    public bool HasActiveTransfer
    {
        get => _hasActiveTransfer;
        private set => SetProperty(ref _hasActiveTransfer, value);
    }

    public bool HasTransferStatus => !string.IsNullOrWhiteSpace(TransferStatusText);

    public bool IsSending
    {
        get => _isSending;
        private set => SetProperty(ref _isSending, value);
    }

    public InterconnectDevice? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            // Devices.Clear() 会让下拉列表把 SelectedItem 回写成 null；重建期间挡掉这个回写，
            // 否则设备列表每次刷新（宿主 event 很频繁）都会把用户刚选中的设备清空，
            // 表现为「点平板 → 又跳回未连接 / 手机」。重建完成后由 ApplyDevices 按 id 还原。
            if (_rebuildingDevices && value is null)
            {
                return;
            }

            var previousId = _selectedDevice?.Id;
            if (SetProperty(ref _selectedDevice, value))
            {
                // 只在真的换了一台设备时记一行：列表刷新会换新实例，不能按引用判断。
                if (value is not null && !DeviceIdCodec.AreEquivalent(previousId, value.Id))
                {
                    AppLog.Write($"切换当前设备：{value.DisplayName}（{value.Id}）");
                }

                OnPropertyChanged(nameof(SelectedDeviceSummary));
                OnPropertyChanged(nameof(CurrentDeviceName));
                OnPropertyChanged(nameof(FileTransferHint));
                OnPropertyChanged(nameof(HasSelectedDevice));
                OnPropertyChanged(nameof(DeviceKindText));
                OnPropertyChanged(nameof(IsPadDevice));
                OnPropertyChanged(nameof(IsPhoneDevice));
                OnPropertyChanged(nameof(ShowPhoneHero));
                OnPropertyChanged(nameof(ShowPadHero));
                OnPropertyChanged(nameof(ShowEmptyState));
                OnPropertyChanged(nameof(CanSendFiles));
                OnPropertyChanged(nameof(CanRing));
                OnPropertyChanged(nameof(BatteryStatusText));
                OnPropertyChanged(nameof(HasBattery));
                IsRinging = false;
                RefreshFeatures();
                // 传输状态是「按设备」的，换设备后不沿用上一台的结果
                TransferStatusText = string.Empty;
                TransferPercent = 0;
                HasActiveTransfer = false;

                // 概览上的「妙享桌面 / 最近应用 / 互传」跟着左侧选中的设备走，避免两边各选一台。
                // 明确交给子 VM「跟随」而不是只在列表里找一下：目标不支持对应能力时子 VM 会清空选中并说明，
                // 不会继续停留在上一台设备上（否则界面显示已切换，右侧操作仍打到旧设备）。
                Screen.FollowPageDevice(value);
                Transfers.FollowPageDevice(value);

                if (value is not null)
                {
                    _ = RefreshBatteryAsync(value);
                }
            }
        }
    }

    public string SelectedDeviceSummary => SelectedDevice is null
        ? "未选择设备"
        : $"{SelectedDevice.DisplayName} · {DeviceKindText} · {(SelectedDevice.IsOnline ? "在线" : "离线")}"
            + (HasBattery ? $" · {BatteryStatusText}" : string.Empty);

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

    public bool IsQrActive
    {
        get => _qrActive;
        private set => SetProperty(ref _qrActive, value);
    }

    public string QrStatus
    {
        get => _qrStatus;
        private set => SetProperty(ref _qrStatus, value);
    }

    public string QrValue
    {
        get => _qrValue;
        private set => SetProperty(ref _qrValue, value);
    }

    public ICommand RefreshCommand { get; }

    public ICommand SwitchCommand { get; }

    public ICommand RemoveCommand { get; }

    public ICommand AddDeviceCommand { get; }

    public ICommand CancelAddDeviceCommand { get; }

    /// <summary>响铃 / 停止响铃（XPM <c>deviceRing.*</c>）。</summary>
    public ICommand RingCommand { get; }

    /// <summary>页面卸载时解绑事件（页面每次导航都会新建）。</summary>
    public void Detach()
    {
        _hc.DevicesChanged -= OnDevicesChanged;
        _hc.StateChanged -= OnSessionStateChanged;
        _hc.AddDeviceQrStatusChanged -= OnAddDeviceQrStatus;
        _hc.TransferProgressReceived -= OnTransferProgress;
        _hc.RingStatusChanged -= OnRingStatusChanged;
        _hc.DeviceBatteryChanged -= OnDeviceBatteryChanged;
    }

    private void OnSessionStateChanged()
    {
        AppServices.Post(() =>
        {
            OnPropertyChanged(nameof(CanSendFiles));
            OnPropertyChanged(nameof(CanAddDeviceQr));
            OnPropertyChanged(nameof(CanRemoveDevice));
            OnPropertyChanged(nameof(CanRing));

            if (!_hc.IsConnected)
            {
                StatusMessage = _hc.LastError ?? _hc.StatusText;
                return;
            }

            if (Devices.Count == 0 && !IsBusy)
            {
                _ = RefreshAsync();
            }
        });
    }

    private void OnDevicesChanged(IReadOnlyList<InterconnectDevice> devices)
        => AppServices.Post(() =>
        {
            // 事件载荷只有原生列表：同样把历史补回来，否则设备掉线时列表会突然「少一台」
            ApplyDevices(MergeHistory(devices));
        });

    private void OnAddDeviceQrStatus(AddDeviceQrStatus status)
        => AppServices.Post(() => ApplyQrStatus(status));

    /// <summary>
    /// 扫码状态机：HC 事件 <c>addDeviceQrStatusChanged</c>（waiting → scanned → confirming → success）。
    /// <para>
    /// 只认当前会话：事件带 <c>sessionId</c> 且与本次不一致时丢弃（HC 前端同样按 sessionId 过滤）；
    /// 对话框已关闭后到达的事件也丢弃，避免把界面重新打开。
    /// </para>
    /// </summary>
    private void ApplyQrStatus(AddDeviceQrStatus status)
    {
        if (!IsQrActive)
        {
            // 事件可能先于扫码会话返回到达：先缓存，对话框打开时再消费。
            _pendingQrStatus = status;
            return;
        }

        // 会话 id 还没落地时以事件为准（同一个时序问题）
        if (_qrSessionId is null && !string.IsNullOrWhiteSpace(status.SessionId))
        {
            _qrSessionId = status.SessionId;
        }

        if (!string.IsNullOrWhiteSpace(status.SessionId) &&
            _qrSessionId is not null &&
            !string.Equals(status.SessionId, _qrSessionId, StringComparison.Ordinal))
        {
            return;
        }

        var expiry = status.ExpiresAt is { } expiresAt
            ? DateTimeOffset.FromUnixTimeMilliseconds(expiresAt).ToLocalTime()
            : (DateTimeOffset?)null;

        // 过期自动换码 / 首次下发二维码：事件里带新 qr 时一并更新
        if (!string.IsNullOrWhiteSpace(status.QrValue))
        {
            QrValue = status.QrValue;
            if (string.IsNullOrWhiteSpace(status.Status) ||
                status.Status.Equals("waiting", StringComparison.OrdinalIgnoreCase))
            {
                QrStatus = expiry is { } at
                    ? $"请用小米手机相机扫描（有效至 {at:HH:mm:ss}）"
                    : "请用小米手机相机扫描";
            }
        }

        switch (status.Status.ToLowerInvariant())
        {
            case "waiting":
                QrStatus = "请用小米手机相机扫描";
                return;

            case "scanned":
                QrStatus = "已扫码，请在手机端确认";
                StatusMessage = "手机已扫码，请在手机上确认添加";
                return;

            case "confirming":
                QrStatus = "正在确认设备绑定";
                return;

            case "success":
                _qrSessionId = null;
                IsQrActive = false;
                QrStatus = "添加成功";
                _ = CompleteAddDeviceAsync(status);
                return;

            case "expired":
                _qrSessionId = null;
                IsQrActive = false;
                QrStatus = "二维码已过期，请重新生成";
                StatusMessage = "二维码已过期";
                return;

            case "cancelled":
                _qrSessionId = null;
                IsQrActive = false;
                QrStatus = "已取消添加";
                StatusMessage = "已取消扫码添加";
                return;

            case "failed":
                _qrSessionId = null;
                IsQrActive = false;
                QrStatus = "添加失败";
                StatusMessage = status.ErrorMessage is { Length: > 0 } message
                    ? $"添加失败：{message}"
                    : "添加失败，请重试";
                return;

            default:
                QrStatus = string.IsNullOrWhiteSpace(status.Status) ? QrStatus : status.Status;
                return;
        }
    }

    /// <summary>添加成功后刷新列表并选中新设备（<paramref name="status"/> 里的 id 可能是 8 位 hex）。</summary>
    private async Task CompleteAddDeviceAsync(AddDeviceQrStatus status)
    {
        await RefreshAsync().ConfigureAwait(true);

        if (status.DeviceId is { Length: > 0 } id)
        {
            var added = Devices.FirstOrDefault(d => DeviceIdCodec.AreEquivalent(d.Id, id));
            if (added is not null)
            {
                SelectedDevice = added;
            }
        }

        StatusMessage = string.IsNullOrWhiteSpace(status.DeviceName)
            ? "设备已添加"
            : $"已添加 {status.DeviceName}";
        AppLog.Write($"HC 扫码添加成功：{status.DeviceName ?? status.DeviceId ?? "未知设备"}（session={status.SessionId}）");
    }

    public async Task RefreshAsync()
    {
        await _hc.InitializeAsync().ConfigureAwait(true);

        var client = _hc.Client;
        if (client is null || !_hc.IsConnected)
        {
            StatusMessage = _hc.LastError ?? _hc.StatusText;
            return;
        }

        IsBusy = true;
        try
        {
            var previousId = SelectedDevice?.Id;
            var devices = await client.ListDevicesAsync().ConfigureAwait(true);

            // 原生只回「此刻发现的设备」：对端离线时是空数组。HC 官方界面会把本地
            // device-history.json 里的设备补成离线项，这里照同样口径合并，否则同一台手机
            // 在官方客户端看得见、在我们这里「一台都没有」。
            _accountUserId = await TryGetAccountUserIdAsync(client).ConfigureAwait(true);
            ApplyDevices(MergeHistory(devices));

            var remembered = AppServices.Settings.RememberedDeviceId;
            SelectedDevice = (previousId is null ? null : Devices.FirstOrDefault(d => d.Id == previousId))
                ?? (remembered is null ? null : Devices.FirstOrDefault(d => d.Id == remembered))
                ?? Devices.FirstOrDefault(d => d.Selected)
                ?? Devices.FirstOrDefault(d => d.IsOnline)
                ?? Devices.FirstOrDefault();

            StatusMessage = Devices.Count == 0
                ? client.IsHostImplemented(InterconnectMethods.RequestAddDeviceQr)
                    ? "暂无设备，可扫码添加"
                    : $"暂无设备，请在{_hc.BackendDisplayName}中登录并开启设备互联"
                : $"已发现 {Devices.Count} 台设备";
            AppLog.Write(
                $"设备列表刷新完成：{Devices.Count} 台（后端={_hc.BackendDisplayName}，" +
                $"选中={SelectedDevice?.DisplayName ?? "无"}）");
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            AppLog.Error("刷新 HC 设备列表失败", ex);
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>设为常用 = HC <c>switchDevice</c>（切换当前互联设备）。</summary>
    private async Task PinAsync()
    {
        var client = _hc.Client;
        var device = SelectedDevice;
        if (client is null || !_hc.IsConnected || device is null)
        {
            StatusMessage = _hc.LastError ?? _hc.StatusText;
            return;
        }

        IsBusy = true;
        try
        {
            AppLog.Write($"设为常用（switchDevice）请求：{device.DisplayName}（{device.Id}）");
            var receipt = await client.SwitchDeviceAsync(device.Id).ConfigureAwait(true);
            if (!receipt.Accepted)
            {
                StatusMessage = string.Equals(receipt.Reason, "AccountNotReady", StringComparison.OrdinalIgnoreCase)
                    ? $"请先在{_hc.BackendDisplayName}里登录小米账号，再设置常用设备"
                    : $"设置常用失败：{receipt.Reason ?? "原生未受理"}";
                AppLog.Warn(
                    $"设为常用被拒绝：device={device.Id} reason={receipt.Reason ?? "原生未受理"}");
                return;
            }

            AppServices.Settings.RememberedDeviceId = device.Id;
            AppLog.Write($"设为常用（switchDevice）：{device.DisplayName}（{device.Id}）");
            await RefreshAsync().ConfigureAwait(true);
            StatusMessage = $"已设为常用：{device.DisplayName}";
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = ex.Message;
            AppLog.Error("设为常用（switchDevice）失败", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RemoveAsync()
    {
        var client = _hc.Client;
        var device = SelectedDevice;
        if (client is null || !_hc.IsConnected || device is null)
        {
            StatusMessage = _hc.LastError ?? _hc.StatusText;
            return;
        }

        if (!client.IsHostImplemented(InterconnectMethods.RemoveDevice))
        {
            StatusMessage = $"{_hc.BackendDisplayName}不提供移除设备，请在{_hc.BackendDisplayName}里管理";
            return;
        }

        IsBusy = true;
        try
        {
            var receipt = await client.RemoveDeviceAsync(device.Id).ConfigureAwait(true);
            if (!receipt.Accepted)
            {
                StatusMessage = $"移除失败：{receipt.Reason ?? "原生未受理"}";
                return;
            }

            if (string.Equals(AppServices.Settings.RememberedDeviceId, device.Id, StringComparison.Ordinal))
            {
                AppServices.Settings.RememberedDeviceId = null;
            }

            _hiddenDeviceIds.Add(device.Id);
            SelectedDevice = null;
            await RefreshAsync().ConfigureAwait(true);
            AppLog.Write($"移除设备（removeDevice）：{device.DisplayName}（{device.Id}）");
            StatusMessage = $"已移除 {device.DisplayName}";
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

    /// <summary>扫码添加：HC <c>requestAddDeviceQr</c> 只返回会话 id 与过期时间，
    /// **二维码内容由随后的 <c>addDeviceQrStatusChanged{status:"waiting",qr:{kind,value}}</c> 下发**。</summary>
    private async Task AddDeviceAsync()
    {
        var client = _hc.Client;
        if (client is null || !_hc.IsConnected)
        {
            StatusMessage = _hc.LastError ?? "尚未连接互联服务，无法扫码添加";
            return;
        }

        if (!client.IsHostImplemented(InterconnectMethods.RequestAddDeviceQr))
        {
            StatusMessage = $"{_hc.BackendDisplayName}不提供扫码添加设备，请在{_hc.BackendDisplayName}里添加";
            return;
        }

        IsBusy = true;
        try
        {
            var session = await client.RequestAddDeviceQrAsync().ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(session.SessionId))
            {
                IsQrActive = false;
                StatusMessage = "原生未返回扫码会话，请稍后重试";
                return;
            }

            _qrSessionId = session.SessionId;
            _hiddenDeviceIds.Clear();
            // 少数宿主会在响应里直接带 qr；没有就先占位，等事件补齐
            QrValue = session.QrValue;
            QrStatus = string.IsNullOrWhiteSpace(session.QrValue) ? "正在生成二维码…" : "请用小米手机相机扫描";
            IsQrActive = true;
            StatusMessage = "请在手机上确认添加设备";
            AppLog.Write($"HC 扫码会话已创建：{session.SessionId}");

            // 事件可能先于本方法返回到达，缓存里有待消费的状态就先应用
            if (_pendingQrStatus is { } pending &&
                (string.IsNullOrEmpty(pending.SessionId) ||
                 string.Equals(pending.SessionId, _qrSessionId, StringComparison.Ordinal)))
            {
                _pendingQrStatus = null;
                ApplyQrStatus(pending);
            }
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            IsQrActive = false;
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CancelAddDeviceAsync()
    {
        var client = _hc.Client;
        if (client is not null && _qrSessionId is not null)
        {
            try
            {
                await client.CancelAddDeviceQrAsync(_qrSessionId).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
            {
                AppLog.Warn($"取消扫码会话失败：{ex.Message}");
            }
        }

        _qrSessionId = null;
        _pendingQrStatus = null;
        IsQrActive = false;
        QrStatus = "cancelled";
        QrValue = string.Empty;
        StatusMessage = "已取消扫码添加";
    }

    private void ApplyDevices(IReadOnlyList<InterconnectDevice> devices)
    {
        // 必须在清空前记下当前设备 id：Devices.Clear() 会让下拉列表回写 null 选择，
        // 清空之后再读 SelectedDevice 就拿不到用户选的那台了。
        var previousId = SelectedDevice?.Id;

        _rebuildingDevices = true;
        try
        {
            Devices.Clear();
            foreach (var device in devices)
            {
                if (device.BatteryLevel is not null)
                {
                    _batteries[device.Id] = new DeviceBattery
                    {
                        DeviceId = device.Id,
                        Level = device.BatteryLevel,
                        Charging = device.Charging,
                    };
                }

                if (!_hiddenDeviceIds.Contains(device.Id))
                {
                    Devices.Add(device);
                }
            }
        }
        finally
        {
            _rebuildingDevices = false;
        }

        OnPropertyChanged(nameof(DeviceCountText));
        OnPropertyChanged(nameof(HasDevices));

        if (previousId is not null)
        {
            // 列表刷新会换一批新实例：按 id 还原，大小写差异也要认（宿主 idhash 有时大小写不一致）；
            // 设备真的不在了（被移除 / 掉线剔除）就清空。
            SelectedDevice = Devices.FirstOrDefault(d => DeviceIdCodec.AreEquivalent(d.Id, previousId));
        }

        RefreshFeatures();
    }

    /// <summary>
    /// 原生列表 + HC 本地设备历史。原生是权威（同一 id 保原生那条），历史只补「配对过但此刻没发现」的设备。
    /// </summary>
    private IReadOnlyList<InterconnectDevice> MergeHistory(IReadOnlyList<InterconnectDevice> devices)
        => DeviceListMerge.Merge(devices, LoadHistoryDevices());

    private IReadOnlyList<InterconnectDevice> LoadHistoryDevices()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var history = DeviceHistoryArchive.Load(DeviceHistoryArchive.PathFor(localAppData), _accountUserId);

        // 同一账号、同一台数只记一行，别每次刷新刷屏
        var key = $"{_accountUserId}|{history.Count}";
        if (history.Count > 0 && key != _historyLoggedKey)
        {
            _historyLoggedKey = key;
            AppLog.Write(
                $"HC 本地设备历史：补 {history.Count} 台离线设备" +
                $"（账号={(_accountUserId.Length > 0 ? _accountUserId : "未取到 uid")}）");
        }

        return history;
    }

    private static async Task<string> TryGetAccountUserIdAsync(InterconnectClient client)
    {
        try
        {
            return (await client.GetAccountStatusAsync().ConfigureAwait(true)).UserId;
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            // 拿不到 uid 时不按账号过滤：历史文件只有一个账号时仍能合并（见 DeviceHistoryArchive.Parse）
            return string.Empty;
        }
    }

    /// <summary>
    /// 重建功能项清单：能力位决定"可用 / 对方未开放"，宿主有没有对应方法决定"原生未实现"。
    /// 换设备、设备列表刷新后都要重算（能力位会随对方开关变化）。
    /// </summary>
    private void RefreshFeatures()
    {
        Features.Clear();
        var client = _hc.Client;
        Func<string, bool>? implemented =
            client is null ? null : method => client.IsHostImplemented(method);
        foreach (var feature in DeviceFeatureCatalog.Describe(SelectedDevice, implemented))
        {
            Features.Add(feature);
        }

        OnPropertyChanged(nameof(HasFeatures));
        OnPropertyChanged(nameof(FeatureSummaryText));
    }

    /// <summary>
    /// 能力卡片内的发送入口（文件选择器 / 拖放共用）：目标固定为当前选中设备。
    /// 校验统一走 <see cref="TransferDropPolicy"/>，与「文件互传」页同一条规则。
    /// </summary>
    public async Task SendFilesAsync(IReadOnlyList<string> filePaths)
    {
        var client = _hc.Client;
        var device = SelectedDevice;

        var plan = TransferDropPolicy.Evaluate(filePaths, new TransferDropContext
        {
            IsConnected = _hc.IsConnected,
            IsSending = IsSending,
            HasTargetDevice = device is not null,
            TargetExists = device is not null,
            TargetOnline = device?.IsOnline ?? false,
            SupportsFileTransfer = device?.Capabilities.FileTransfer ?? false,
            TargetName = device?.DisplayName,
        });

        if (!plan.Accepted)
        {
            TransferStatusText = plan.Message;
            return;
        }

        if (client is null || device is null)
        {
            TransferStatusText = _hc.LastError ?? _hc.StatusText;
            return;
        }

        IsSending = true;
        try
        {
            var receipt = await client.SendFileTransferAsync(device.Id, plan.Paths).ConfigureAwait(true);
            if (!receipt.Accepted)
            {
                TransferStatusText = $"未发送：{DescribeTransferReject(receipt.Reason)}";
                return;
            }

            HasActiveTransfer = true;
            TransferPercent = 0;
            TransferStatusText = $"已开始发送 {plan.Paths.Count} 个文件到 {device.DisplayName}";

            // 失败记录要能「重发」就得有本地路径：发送入口在卡片，记录表在 TransfersViewModel，
            // 不在这里交接的话，失败行永远只有一个点不到的按钮位。
            Transfers.RememberSendRequest(receipt.OperationId, device.Id, plan.Paths);
            AppLog.Write(
                $"HC 能力卡片发送文件：device={device.Id}，{plan.Paths.Count} 个，operation={receipt.OperationId ?? "无"}");
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            TransferStatusText = $"发送失败：{ex.Message}";
            AppLog.Error("HC 能力卡片发送文件失败", ex);
        }
        finally
        {
            IsSending = false;
        }
    }

    private void OnTransferProgress(TransferProgress progress)
        => AppServices.Post(() =>
        {
            var device = SelectedDevice;
            if (device is null || !DeviceIdCodec.AreEquivalent(progress.DeviceId, device.Id))
            {
                return;
            }

            TransferPercent = Math.Clamp(progress.Percent * 100d, 0d, 100d);
            HasActiveTransfer = progress.IsActive;

            // 卡片只展示「正在传输」和「传输失败」：已完成 / 已取消 / 已拒绝之外的终态直接收起。
            if (progress.IsActive)
            {
                TransferStatusText = string.IsNullOrWhiteSpace(progress.SizeText)
                    ? progress.TitleText
                    : $"{progress.TitleText} · {progress.SizeText}";
                return;
            }

            var resilient = progress.Error ?? progress.Message;
            if (progress.Status?.ToLowerInvariant() is not ("failed" or "rejected" or "timeout"))
            {
                TransferStatusText = string.Empty;
                return;
            }

            // 原生只给错误码（LYRA_CHANNEL_RELEASE 这类），翻译与「是否已发完」的判定都在
            // TransferFailureText：直接贴码用户既看不懂，也分不清是传到一半断了还是只差对方确认。
            var reason = string.IsNullOrWhiteSpace(resilient)
                && progress.Status?.ToLowerInvariant() != "failed"
                ? null
                : TransferFailureText.Describe(
                    resilient,
                    progress.CurrentSize ?? 0,
                    progress.TotalSize ?? 0);

            TransferStatusText = reason is null
                ? $"{progress.TitleText}（{TransferStatusWord(progress.Status)}）"
                : $"{progress.TitleText}（{TransferStatusWord(progress.Status)}：{reason}）";
        });

    /// <summary>响铃查找：首次点击让设备响铃，响铃中再点击停止。</summary>
    private async Task ToggleRingAsync()
    {
        var client = _hc.Client;
        var device = SelectedDevice;
        if (client is null || device is null)
        {
            return;
        }

        var stop = IsRinging;
        try
        {
            var receipt = stop
                ? await client.StopRingAsync(device.Id).ConfigureAwait(true)
                : await client.RingDeviceAsync(device.Id).ConfigureAwait(true);
            if (!receipt.Accepted)
            {
                StatusMessage = $"响铃未受理：{DescribeTransferReject(receipt.Reason)}";
                return;
            }

            IsRinging = !stop;
            StatusMessage = stop
                ? $"已停止响铃：{device.DisplayName}"
                : $"正在让 {device.DisplayName} 响铃";
        }
        catch (Exception ex) when (ex is InterconnectException or TimeoutException)
        {
            StatusMessage = $"响铃失败：{ex.Message}";
            AppLog.Error("响铃请求失败", ex);
        }
    }

    private void OnRingStatusChanged(RingStatus status) => AppServices.Post(() =>
    {
        var device = SelectedDevice;
        if (device is null || !DeviceIdCodec.AreEquivalent(status.DeviceId, device.Id))
        {
            return;
        }

        IsRinging = status.IsRinging;
        if (status.Status == "failed")
        {
            StatusMessage = string.IsNullOrWhiteSpace(status.Error)
                ? $"响铃失败：{device.DisplayName}"
                : $"响铃失败：{status.Error}";
        }
    });

    /// <summary>向宿主要一次电量；宿主没实现该方法时静默跳过（列表里的电量仍然可用）。</summary>
    private async Task RefreshBatteryAsync(InterconnectDevice device)
    {
        var client = _hc.Client;
        if (client is null || !device.IsOnline)
        {
            return;
        }

        try
        {
            var battery = await client.GetDeviceBatteryAsync(device.Id).ConfigureAwait(true);
            if (battery?.Level is not null)
            {
                ApplyBattery(battery);
            }
        }
        catch (Exception ex) when (ex is InterconnectException or TimeoutException)
        {
        }
    }

    private void OnDeviceBatteryChanged(DeviceBattery battery)
        => AppServices.Post(() => ApplyBattery(battery));

    private void ApplyBattery(DeviceBattery battery)
    {
        _batteries[battery.DeviceId] = battery;
        var device = SelectedDevice;
        if (device is null || !DeviceIdCodec.AreEquivalent(battery.DeviceId, device.Id))
        {
            return;
        }

        OnPropertyChanged(nameof(BatteryStatusText));
        OnPropertyChanged(nameof(HasBattery));
        OnPropertyChanged(nameof(SelectedDeviceSummary));
    }

    private static string TransferStatusWord(string? status) => status?.ToLowerInvariant() switch
    {
        "completed" or "done" or "success" => "已完成",
        "failed" => "失败",
        "rejected" => "已拒绝",
        "cancelled" or "canceled" => "已取消",
        "timeout" => "超时",
        "waiting" or "pending" => "等待确认",
        _ => "已结束",
    };

    private static string DescribeTransferReject(string? reason) => reason switch
    {
        "FILE_TRANSFER_DEVICE_BUSY" => "对方正在传输，稍后再试",
        "INVALID_PARAMS" => "文件或参数不合法",
        null or "" => "原生未受理",
        _ => reason,
    };

    /// <summary>给页面 code-behind 用的错误上报（文件选择器 / 拖放异常）。</summary>
    public void ReportError(Exception ex) => StatusMessage = ex.Message;

    private void ShowError(Exception ex) => StatusMessage = ex.Message;
}
