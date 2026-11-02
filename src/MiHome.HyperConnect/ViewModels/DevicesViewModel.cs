using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Input;
using MiHome.HyperConnect.Mvvm;
using MiHome.HyperConnect.Services;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;

namespace MiHome.HyperConnect.ViewModels;

/// <summary>设备页：设备列表、选中/移除、响铃、扫码添加。</summary>
public sealed class DevicesViewModel : ObservableObject
{
    private readonly InterconnectSession _session = AppServices.Session;

    private InterconnectDevice? _selectedDevice;
    private string _statusMessage = "正在加载设备…";
    private bool _isBusy;
    private AddDeviceQrSession? _qrSession;
    private string _qrStatus = string.Empty;
    private string _qrValue = string.Empty;

    public DevicesViewModel()
    {
        Devices = [];
        _session.EventReceived += OnEvent;

        // 页面先于会话初始化创建：连上之后（含回退 Mock）再拉一次设备列表，否则首屏永远是空的
        _session.StateChanged += OnSessionStateChanged;

        RefreshCommand = TrackAsync(RefreshAsync, () => !IsBusy, ShowError);
        SwitchCommand = TrackAsync(SwitchAsync, () => SelectedDevice is not null && !IsBusy, ShowError);
        RemoveCommand = TrackAsync(RemoveAsync, () => SelectedDevice is not null && !IsBusy, ShowError);
        RingCommand = TrackAsync(() => RingAsync(start: true), () => SelectedDevice is not null && !IsBusy, ShowError);
        StopRingCommand = TrackAsync(() => RingAsync(start: false), () => SelectedDevice is not null && !IsBusy, ShowError);
        AddDeviceCommand = TrackAsync(AddDeviceAsync, () => !IsBusy, ShowError);
        CancelAddDeviceCommand = TrackAsync(CancelAddDeviceAsync, () => QrSession is not null, ShowError);
    }

    public ObservableCollection<InterconnectDevice> Devices { get; }

    public string DeviceCountText => Devices.Count == 0 ? "暂无设备" : $"{Devices.Count} 台设备";

    public bool HasDevices => Devices.Count > 0;

    /// <summary>左侧设备卡片的标题（原版这里显示设备名 + 下拉箭头）。</summary>
    public string CurrentDeviceName => SelectedDevice?.DisplayName ?? "未连接设备";

    /// <summary>设备类型中文名（手机 / 平板；其余类型按原值展示）。</summary>
    public string DeviceKindText => SelectedDevice?.Type?.ToLowerInvariant() switch
    {
        "phone" => "手机",
        "pad" => "平板",
        "tv" => "电视",
        "car" => "车机",
        "earphone" => "耳机",
        null or "" => "设备",
        var type => type,
    };

    public bool IsPadDevice => string.Equals(SelectedDevice?.Type, "pad", StringComparison.OrdinalIgnoreCase);

    public bool IsPhoneDevice => !IsPadDevice && SelectedDevice is not null;

    public bool ShowPhoneHero => HasSelectedDevice && IsPhoneDevice;

    public bool ShowPadHero => HasSelectedDevice && IsPadDevice;

    public bool ShowEmptyState => !HasSelectedDevice;

    /// <summary>小米互传卡片里的提示：能力位关掉时按原版给出开启路径。</summary>
    public string FileTransferHint => SelectedDevice?.Capabilities.FileTransfer == true
        ? "小米互传已就绪，点击卡片即可发送文件"
        : "小米互传功能已关闭 请前往“手机设置-设备互联-小米互传”开启权限";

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
        : $"{SelectedDevice.DisplayName} · {DeviceKindText} · {(SelectedDevice.Online ? "在线" : "离线")}";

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

    public AddDeviceQrSession? QrSession
    {
        get => _qrSession;
        private set
        {
            if (SetProperty(ref _qrSession, value))
            {
                OnPropertyChanged(nameof(IsQrActive));
            }
        }
    }

    public bool IsQrActive => QrSession is not null;

    public string QrStatus
    {
        get => _qrStatus;
        private set => SetProperty(ref _qrStatus, value);
    }

    /// <summary>二维码内容（text 类型直接展示文本；image 类型展示提示）。</summary>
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

    /// <summary>页面卸载时解绑会话事件（页面每次导航都会新建，不解绑会重复收事件并泄漏）。</summary>
    public void Detach()
    {
        _session.EventReceived -= OnEvent;
        _session.StateChanged -= OnSessionStateChanged;
    }

    private void OnSessionStateChanged()
    {
        if (_session.Client is null)
        {
            return;
        }

        AppServices.Post(() =>
        {
            if (Devices.Count == 0)
            {
                _ = RefreshAsync();
            }
        });
    }

    public async Task RefreshAsync()
    {
        var client = _session.Client;
        if (client is null)
        {
            StatusMessage = "尚未连接互联服务";
            return;
        }

        IsBusy = true;
        try
        {
            var devices = await client.ListDevicesAsync().ConfigureAwait(true);
            ApplyDevices(devices);

            var remembered = AppServices.Settings.RememberedDeviceId;
            SelectedDevice = Devices.FirstOrDefault(d => d.Selected)
                ?? Devices.FirstOrDefault(d => d.Id == remembered)
                ?? Devices.FirstOrDefault(d => d.Online);

            StatusMessage = Devices.Count == 0 ? "暂无设备，可扫码添加" : $"已发现 {Devices.Count} 台设备";
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SwitchAsync()
    {
        var client = _session.Client;
        var device = SelectedDevice;
        if (client is null || device is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await client.SwitchDeviceAsync(device.Id).ConfigureAwait(true);
            var message = result is { Accepted: true }
                ? $"已切换到 {device.DisplayName}"
                : $"切换失败：{result?.Reason ?? "未知原因"}";

            if (result is { Accepted: true })
            {
                AppServices.Settings.RememberedDeviceId = device.Id;
                await RefreshAsync().ConfigureAwait(true);
            }

            // RefreshAsync 会写入「已发现 N 台设备」，这里补回切换结果，避免用户看不到反馈
            StatusMessage = message;
        }
        catch (MiHome.Interconnect.InterconnectException ex)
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
        var client = _session.Client;
        var device = SelectedDevice;
        if (client is null || device is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await client.RemoveDeviceAsync(device.Id).ConfigureAwait(true);
            StatusMessage = result is { Accepted: true } ? $"已移除 {device.DisplayName}" : $"移除失败：{result?.Reason}";

            if (result is { Accepted: true })
            {
                _session.History.Remove("default", device.Id);
                await RefreshAsync().ConfigureAwait(true);
            }
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RingAsync(bool start)
    {
        var client = _session.Client;
        var device = SelectedDevice;
        if (client is null || device is null)
        {
            return;
        }

        try
        {
            var result = start
                ? await client.RingDeviceAsync(device.Id).ConfigureAwait(true)
                : await client.StopRingAsync(device.Id).ConfigureAwait(true);

            StatusMessage = result is { Accepted: true }
                ? (start ? $"正在响铃：{device.DisplayName}" : "已停止响铃")
                : $"操作失败：{result?.Reason}";
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private async Task AddDeviceAsync()
    {
        var client = _session.Client;
        if (client is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var session = await client.RequestAddDeviceQrAsync().ConfigureAwait(true);
            QrSession = session;
            QrStatus = "waiting";
            QrValue = session?.Qr.Kind == "text" ? session.Qr.Value : "（二维码图片）";
            StatusMessage = "请用手机相机扫描二维码";
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CancelAddDeviceAsync()
    {
        var client = _session.Client;
        var session = QrSession;
        if (client is null || session is null)
        {
            return;
        }

        try
        {
            await client.CancelAddDeviceQrAsync(session.SessionId).ConfigureAwait(true);
            QrSession = null;
            QrStatus = "cancelled";
            StatusMessage = "已取消扫码添加";
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private void OnEvent(string topic, JsonNode? payload)
    {
        if (topic == InterconnectEvents.DeviceListChanged)
        {
            AppServices.Post(() =>
            {
                var devices = payload?["devices"]?.Deserialize<List<InterconnectDevice>>(InterconnectJson.Options);
                if (devices is not null)
                {
                    ApplyDevices(devices);
                }
            });

            return;
        }

        if (topic == InterconnectEvents.AddDeviceQrStatusChanged)
        {
            AppServices.Post(() =>
            {
                var status = payload?.Deserialize<AddDeviceQrStatusEvent>(InterconnectJson.Options);
                if (status is null)
                {
                    return;
                }

                QrStatus = status.Status;
                if (status.Status == "success")
                {
                    StatusMessage = status.Device is null
                        ? "设备已添加"
                        : $"已添加 {status.Device.DisplayName}";
                    QrSession = null;
                    _ = RefreshAsync();
                }
                else if (status.Status is "cancelled" or "expired")
                {
                    QrSession = null;
                    StatusMessage = status.Status == "expired" ? "二维码已过期" : "已取消扫码添加";
                }
            });
        }
    }

    private void ApplyDevices(IReadOnlyList<InterconnectDevice> devices)
    {
        Devices.Clear();
        foreach (var device in devices)
        {
            Devices.Add(device);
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
