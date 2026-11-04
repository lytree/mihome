using System.Collections.ObjectModel;
using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.SmartShare;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 设备页：设备列表、常用、移除、响铃、扫码添加。
/// <para>
/// 主口径是 HyperConnect（<see cref="InterconnectClient"/>）：
/// 列表 = <c>listDevices</c>、常用 = <c>switchDevice</c>、移除 = <c>removeDevice</c>、
/// 扫码 = <c>requestAddDeviceQr</c> / <c>cancelAddDeviceQr</c>。
/// 响铃在本版本 HC 原生未实现（<c>ringDevice</c> 回 <c>-32601</c>），按能力回退到
/// MiSmartShare（电脑管家 <c>deviceRing.*</c>）——仅补充，不反向覆盖 HC 语义。
/// </para>
/// </summary>
public sealed class DevicesViewModel : ObservableObject
{
    private readonly InterconnectSession _hc = AppServices.Interconnect;
    private readonly SmartShareSession _smart = AppServices.SmartShare;

    /// <summary>本机隐藏的设备（扫码重新添加后恢复）。</summary>
    private readonly HashSet<string> _hiddenDeviceIds = new(StringComparer.Ordinal);

    private InterconnectDevice? _selectedDevice;
    private string _statusMessage = "正在加载设备…";
    private bool _isBusy;
    private bool _qrActive;
    private string _qrStatus = string.Empty;
    private string _qrValue = string.Empty;
    private string? _qrSessionId;

    public DevicesViewModel()
    {
        Devices = [];
        _hc.DevicesChanged += OnDevicesChanged;
        _hc.StateChanged += OnSessionStateChanged;

        RefreshCommand = TrackAsync(RefreshAsync, () => !IsBusy, ShowError);
        SwitchCommand = TrackAsync(PinAsync, () => HasSelectedDevice && !IsBusy, ShowError);
        RemoveCommand = TrackAsync(RemoveAsync, () => HasSelectedDevice && !IsBusy, ShowError);
        RingCommand = TrackAsync(() => RingAsync(start: true), () => HasSelectedDevice && !IsBusy, ShowError);
        StopRingCommand = TrackAsync(() => RingAsync(start: false), () => HasSelectedDevice && !IsBusy, ShowError);
        AddDeviceCommand = TrackAsync(AddDeviceAsync, () => !IsBusy, ShowError);
        CancelAddDeviceCommand = TrackAsync(CancelAddDeviceAsync, () => IsQrActive, ShowError);
    }

    public ObservableCollection<InterconnectDevice> Devices { get; }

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
            ? "小米互传已就绪，点击卡片即可发送文件"
            : "当前设备不支持小米互传";

    public bool HasSelectedDevice => SelectedDevice is not null;

    public InterconnectDevice? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (SetProperty(ref _selectedDevice, value))
            {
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
            }
        }
    }

    public string SelectedDeviceSummary => SelectedDevice is null
        ? "未选择设备"
        : $"{SelectedDevice.DisplayName} · {DeviceKindText} · {(SelectedDevice.IsOnline ? "在线" : "离线")}";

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

    public ICommand RingCommand { get; }

    public ICommand StopRingCommand { get; }

    public ICommand AddDeviceCommand { get; }

    public ICommand CancelAddDeviceCommand { get; }

    /// <summary>页面卸载时解绑事件（页面每次导航都会新建）。</summary>
    public void Detach()
    {
        _hc.DevicesChanged -= OnDevicesChanged;
        _hc.StateChanged -= OnSessionStateChanged;
    }

    private void OnSessionStateChanged()
    {
        AppServices.Post(() =>
        {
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
        => AppServices.Post(() => ApplyDevices(devices));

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
            ApplyDevices(devices);

            var remembered = AppServices.Settings.RememberedDeviceId;
            SelectedDevice = (previousId is null ? null : Devices.FirstOrDefault(d => d.Id == previousId))
                ?? (remembered is null ? null : Devices.FirstOrDefault(d => d.Id == remembered))
                ?? Devices.FirstOrDefault(d => d.Selected)
                ?? Devices.FirstOrDefault(d => d.IsOnline)
                ?? Devices.FirstOrDefault();

            StatusMessage = Devices.Count == 0 ? "暂无设备，可扫码添加" : $"已发现 {Devices.Count} 台设备";
            AppLog.Write($"HC 设备列表刷新完成：{Devices.Count} 台（选中={SelectedDevice?.DisplayName ?? "无"}）");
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
            var receipt = await client.SwitchDeviceAsync(device.Id).ConfigureAwait(true);
            if (!receipt.Accepted)
            {
                StatusMessage = $"设置常用失败：{receipt.Reason ?? "原生未受理"}";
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

    /// <summary>
    /// 响铃：先走 HC <c>ringDevice</c>；本版本原生未实现时（返回 null）再走电脑管家
    /// <c>deviceRing.*</c> 补充。冲突时以 HC 为准，MiSmartShare 仅作补充。
    /// </summary>
    private async Task RingAsync(bool start)
    {
        var device = SelectedDevice;
        if (device is null)
        {
            return;
        }

        try
        {
            var client = _hc.Client;
            NativeReceipt? receipt = null;
            if (client is not null)
            {
                receipt = start
                    ? await client.RingDeviceAsync(device.Id).ConfigureAwait(true)
                    : await client.StopRingAsync(device.Id).ConfigureAwait(true);
            }

            if (receipt is not null)
            {
                StatusMessage = receipt.Accepted
                    ? (start ? $"正在响铃：{device.DisplayName}" : "已停止响铃")
                    : $"响铃失败：{receipt.Reason ?? "原生未受理"}";
                return;
            }

            await RingThroughSmartShareAsync(device, start).ConfigureAwait(true);
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.FeatureNotSupported)
        {
            StatusMessage = "当前设备/宿主不支持响铃";
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = ex.Message;
        }
    }

    /// <summary>补充实现：电脑管家 <c>deviceRing.start/stopRingingDevice</c>，按设备名匹配。</summary>
    private async Task RingThroughSmartShareAsync(InterconnectDevice device, bool start)
    {
        await _smart.InitializeAsync().ConfigureAwait(true);
        var gateway = _smart.Gateway;
        if (gateway is null)
        {
            StatusMessage = "响铃需要 HyperConnect 原生宿主或小米电脑管家，当前都不可用";
            return;
        }

        var target = (await gateway.GetDevicesAsync().ConfigureAwait(true))
            .FirstOrDefault(d => string.Equals(d.DisplayName, device.DisplayName, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            StatusMessage = $"响铃失败：电脑管家未找到「{device.DisplayName}」";
            return;
        }

        if (start)
        {
            await gateway.RingAsync(target.IdHash).ConfigureAwait(true);
            AppLog.Write($"响铃查找（SmartShare 补充）：{device.DisplayName}（{target.IdHash}）");
            StatusMessage = $"正在响铃：{device.DisplayName}";
        }
        else
        {
            await gateway.StopRingAsync(target.IdHash).ConfigureAwait(true);
            AppLog.Write($"停止响铃（SmartShare 补充）：{device.DisplayName}（{target.IdHash}）");
            StatusMessage = "已停止响铃";
        }
    }

    /// <summary>扫码添加：HC <c>requestAddDeviceQr</c> 返回二维码内容与会话 id。</summary>
    private async Task AddDeviceAsync()
    {
        var client = _hc.Client;
        if (client is null || !_hc.IsConnected)
        {
            StatusMessage = _hc.LastError ?? "尚未连接 HyperConnect 原生宿主，无法扫码添加";
            return;
        }

        IsBusy = true;
        try
        {
            var session = await client.RequestAddDeviceQrAsync().ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(session.QrValue))
            {
                IsQrActive = false;
                StatusMessage = "原生未返回二维码内容，请稍后重试";
                return;
            }

            _qrSessionId = session.SessionId;
            _hiddenDeviceIds.Clear();
            QrValue = session.QrValue;
            QrStatus = session.ExpiresAt is { } expiresAt
                ? $"有效期至 {DateTimeOffset.FromUnixTimeMilliseconds(expiresAt):HH:mm:ss}"
                : "请用小米手机相机扫描";
            IsQrActive = true;
            StatusMessage = "请在手机上确认添加设备";
            AppLog.Write($"HC 扫码会话已创建：{session.SessionId}");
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
        IsQrActive = false;
        QrStatus = "cancelled";
        QrValue = string.Empty;
        StatusMessage = "已取消扫码添加";
    }

    private void ApplyDevices(IReadOnlyList<InterconnectDevice> devices)
    {
        Devices.Clear();
        foreach (var device in devices)
        {
            if (!_hiddenDeviceIds.Contains(device.Id))
            {
                Devices.Add(device);
            }
        }

        OnPropertyChanged(nameof(DeviceCountText));
        OnPropertyChanged(nameof(HasDevices));
        if (SelectedDevice is not null)
        {
            SelectedDevice = Devices.FirstOrDefault(d => d.Id == SelectedDevice.Id);
        }
    }

    private void ShowError(Exception ex) => StatusMessage = ex.Message;
}
