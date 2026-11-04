using System.Collections.ObjectModel;
using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.SmartShare;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 「屏幕镜像」页：把电脑画面镜像到平板。
/// <para>
/// 语义对齐电脑管家 <c>PadDevicePage</c> 的「镜像」（PadCastClone），走
/// <c>smartshare.padshare.coop.dropToPad</c>（<c>projectStatus = Clone</c>）与
/// <c>padshare.coop.castExit</c>；不是手机共享桌面（那是「妙享桌面」页）。
/// </para>
/// </summary>
public sealed class MirrorViewModel : ObservableObject
{
    private readonly SmartShareSession _smart = AppServices.SmartShare;
    private readonly SettingsService _settings = AppServices.Settings;

    private SmartShareDevice? _selectedDevice;
    private bool _isMirroring;
    private bool _isBusy;
    private bool _connecting;
    private string _statusMessage = "就绪";
    private string _sessionStatus = "未开始镜像";

    public MirrorViewModel()
    {
        Devices = [];
        _smart.TypedEventReceived += OnTypedEvent;
        _smart.StateChanged += OnSessionStateChanged;

        RefreshCommand = TrackAsync(RefreshAsync, () => !IsBusy, ShowError);
        StartCommand = TrackAsync(StartAsync, () => CanStart, ShowError);
        StopCommand = TrackAsync(StopAsync, () => CanStop, ShowError);

        // 进页面时先按当前补充通道状态定文案：没有 padshare 通道就明确显示「不可用」
        UpdateSessionStatus();
    }

    /// <summary>可镜像的平板（<c>padMirror</c> 能力位；宿主没给能力位时退回全部平板）。</summary>
    public ObservableCollection<SmartShareDevice> Devices { get; }

    public SmartShareDevice? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (!SetProperty(ref _selectedDevice, value))
            {
                return;
            }

            OnPropertyChanged(nameof(SelectedDeviceSummary));
            OnPropertyChanged(nameof(HasSelectedDevice));
            OnPropertyChanged(nameof(CanStart));
            OnPropertyChanged(nameof(CanStop));
            _connecting = false;
            UpdateSessionStatus();
            _ = RefreshSelectedModeAsync();
        }
    }

    public bool HasSelectedDevice => SelectedDevice is not null;

    public string SelectedDeviceSummary => SelectedDevice is null
        ? "暂无可镜像的平板，请先在「设备互联」中连接"
        : $"{SelectedDevice.DisplayName} · {(SelectedDevice.IsOnline ? "在线" : "离线")}"
            + (SelectedDevice.HasBatterySnapshot ? $" · 电量 {SelectedDevice.BatteryPercent}%" : string.Empty);

    public bool IsMirroring
    {
        get => _isMirroring;
        private set
        {
            if (!SetProperty(ref _isMirroring, value))
            {
                return;
            }

            OnPropertyChanged(nameof(CanStart));
            OnPropertyChanged(nameof(CanStop));
            UpdateSessionStatus();
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value))
            {
                return;
            }

            OnPropertyChanged(nameof(CanStart));
            OnPropertyChanged(nameof(CanStop));
            UpdateSessionStatus();
        }
    }

    public bool CanStart => !IsBusy && !IsMirroring && SelectedDevice is not null;

    public bool CanStop => !IsBusy && IsMirroring;

    /// <summary>页面顶部的会话状态（未镜像 / 连接中 / 镜像中 / 失败原因）。</summary>
    public string SessionStatus
    {
        get => _sessionStatus;
        private set => SetProperty(ref _sessionStatus, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public ICommand RefreshCommand { get; }

    public ICommand StartCommand { get; }

    public ICommand StopCommand { get; }

    // ---------------------------------------------------------------- 页面内本地设置

    /// <summary>控制栏位置：0 隐藏 / 1 平板左侧 / 2 平板右侧。</summary>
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
            OnPropertyChanged(nameof(ControlBarHidden));
            OnPropertyChanged(nameof(ControlBarLeft));
            OnPropertyChanged(nameof(ControlBarRight));
            _ = ApplyDisplayPreferencesAsync();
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
            }
        }
    }

    /// <summary>屏幕比例：0 与笔记本一致 / 1 填充平板。</summary>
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
            _ = ApplyDisplayPreferencesAsync();
        }
    }

    /// <summary>音频输出：0 平板 / 1 电脑。</summary>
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
            _ = ApplyDisplayPreferencesAsync();
        }
    }

    public void Detach()
    {
        _smart.TypedEventReceived -= OnTypedEvent;
        _smart.StateChanged -= OnSessionStateChanged;
    }

    public async Task RefreshAsync()
    {
        await _smart.InitializeAsync().ConfigureAwait(true);

        var gateway = _smart.Gateway;
        if (gateway is null)
        {
            // 屏幕镜像只有 padshare 一条实现：补充通道不在时明确说「不可用」，不留空白也不静默失败
            StatusMessage = UnavailableMessage;
            UpdateSessionStatus();
            return;
        }

        IsBusy = true;
        try
        {
            var previousId = SelectedDevice?.IdHash;
            var devices = await gateway.GetDevicesAsync().ConfigureAwait(true);
            var pads = devices.Where(d => d.Kind == SmartShareDeviceKind.Pad).ToList();
            var supported = pads
                .Where(d => d.HasFeature(SmartShareFeatures.PadMirror) || !d.HasExplicitFeatures)
                .ToList();

            if (supported.Count == 0)
            {
                supported = pads;
            }

            Devices.Clear();
            foreach (var pad in supported)
            {
                Devices.Add(pad);
            }

            SelectedDevice = (previousId is null ? null : Devices.FirstOrDefault(d => d.IdHash == previousId))
                ?? Devices.FirstOrDefault(d => d.IsOnline)
                ?? Devices.FirstOrDefault();

            if (SelectedDevice is not null)
            {
                var mode = await gateway.GetPadCooperationModeAsync(SelectedDevice.IdHash).ConfigureAwait(true);
                IsMirroring = mode == PadCooperationMode.Clone;
            }

            _connecting = false;
            StatusMessage = Devices.Count == 0
                ? "未发现可镜像的平板"
                : $"已发现 {Devices.Count} 台可镜像平板";
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            UpdateSessionStatus();
        }
    }

    private async Task StartAsync()
    {
        if (SelectedDevice is not { } device)
        {
            StatusMessage = "先选择一台平板";
            return;
        }

        IsBusy = true;
        _connecting = true;
        UpdateSessionStatus();
        try
        {
            await ApplyDisplayPreferencesAsync().ConfigureAwait(true);
            var ok = await _smart.Gateway!
                .StartPadCooperationAsync(device.IdHash, PadCooperationMode.Clone)
                .ConfigureAwait(true);

            if (!ok)
            {
                StatusMessage = $"启动镜像失败，请确认平板「{device.DisplayName}」可协同";
                _connecting = false;
                IsMirroring = false;
                return;
            }

            IsMirroring = true;
            StatusMessage = $"已请求镜像到「{device.DisplayName}」";
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = ex.Message;
            _connecting = false;
            IsMirroring = false;
        }
        finally
        {
            IsBusy = false;
            UpdateSessionStatus();
        }
    }

    private async Task StopAsync()
    {
        if (SelectedDevice is not { } device)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var ok = await _smart.Gateway!
                .StopPadCooperationAsync(device.IdHash)
                .ConfigureAwait(true);

            IsMirroring = false;
            StatusMessage = ok
                ? $"已停止镜像到「{device.DisplayName}」"
                : "已请求停止镜像，宿主未确认";
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            UpdateSessionStatus();
        }
    }

    private async Task RefreshSelectedModeAsync()
    {
        var gateway = _smart.Gateway;
        if (gateway is null || SelectedDevice is null || IsBusy)
        {
            return;
        }

        try
        {
            var mode = await gateway.GetPadCooperationModeAsync(SelectedDevice.IdHash).ConfigureAwait(true);
            IsMirroring = mode == PadCooperationMode.Clone;
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            // 查询失败不影响界面：保留现有状态
        }
    }

    /// <summary>把控制栏 / 比例 / 音频三项本地偏好同步给宿主。</summary>
    private async Task ApplyDisplayPreferencesAsync()
    {
        var gateway = _smart.Gateway;
        if (gateway is null)
        {
            return;
        }

        var projectStatus = (int)PadCooperationMode.Clone;
        try
        {
            await gateway
                .SetPadCoopDockPositionAsync(projectStatus, (PadDockPosition)ControlBarPosition)
                .ConfigureAwait(true);
            await gateway
                .SetPadCoopUsesPcAudioAsync(projectStatus, AudioOutput == 1)
                .ConfigureAwait(true);
            await gateway
                .SetPadResolutionFollowPcAsync(AspectMode == 0)
                .ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = ex.Message;
        }
    }

    private void OnTypedEvent(SmartShareEvent evt)
    {
        if (evt is not PadShareEvent pad)
        {
            return;
        }

        AppServices.Post(() => ApplyPadEvent(pad));
    }

    private void ApplyPadEvent(PadShareEvent pad)
    {
        if (SelectedDevice is { } selected
            && !string.IsNullOrWhiteSpace(pad.DeviceId)
            && pad.DeviceId != selected.IdHash)
        {
            return;
        }

        switch (pad.EventName)
        {
            case "coop.startDrop":
                _connecting = true;
                IsMirroring = false;
                StatusMessage = "正在建立镜像连接…";
                break;

            case "coop.cloneModeOn":
                _connecting = false;
                IsMirroring = true;
                StatusMessage = "镜像已开始";
                break;

            case "coop.extendModeOn":
                _connecting = false;
                IsMirroring = false;
                StatusMessage = "平板已切换到其它协同模式";
                break;

            case "coop.castExit":
                _connecting = false;
                IsMirroring = false;
                StatusMessage = "镜像已结束";
                break;

            case "coop.exceptionToast":
                _connecting = false;
                IsMirroring = false;
                StatusMessage = "镜像失败：平板拒绝了本次协同";
                break;

            case "coop.dropModeChanged":
                _connecting = false;
                var mode = ReadProjectStatus(pad);
                IsMirroring = mode == PadCooperationMode.Clone;
                StatusMessage = mode switch
                {
                    PadCooperationMode.Clone => "镜像已开始",
                    PadCooperationMode.Extend => "平板已切换到其它协同模式",
                    _ => "镜像已结束",
                };
                break;
        }

        UpdateSessionStatus();
    }

    private static PadCooperationMode ReadProjectStatus(PadShareEvent pad)
    {
        var mode = SmartShareJson.ReadInt(pad.Payload["projectStatus"], -1);
        return Enum.IsDefined(typeof(PadCooperationMode), mode)
            ? (PadCooperationMode)mode
            : PadCooperationMode.OneMonitor;
    }

    private void OnSessionStateChanged() => AppServices.Post(() =>
    {
        OnPropertyChanged(nameof(HasSelectedDevice));
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(CanStop));
        UpdateSessionStatus();
    });

    private void UpdateSessionStatus()
    {
        if (_connecting)
        {
            SessionStatus = "正在连接平板…";
            return;
        }

        if (IsMirroring)
        {
            SessionStatus = SelectedDevice is null
                ? "正在镜像"
                : $"正在镜像到 {SelectedDevice.DisplayName}";
            return;
        }

        SessionStatus = _smart.IsReady ? "未开始镜像" : UnavailableMessage;
    }

    /// <summary>
    /// 补充通道（MiSmartShareHost / padshare）不在时的提示：屏幕镜像只走这一条实现，
    /// 发布包默认不再随包宿主，这里给出明确的「不可用」而不是空白。
    /// </summary>
    private static string UnavailableMessage
        => "屏幕镜像当前不可用：需要小米互传补充通道（MiSmartShareHost，默认发布包不随包；"
            + "装了小米电脑管家或手动打开 MiHomeBundleSmartShare 后可用）";

    private void ShowError(Exception ex) => StatusMessage = ex.Message;
}
