using System.Collections.ObjectModel;
using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.SmartShare;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 妙享桌面页：共享桌面（扩展屏 / 镜像）的打开、断开与状态。
/// <para>
/// 全部走小米电脑管家的 SmartShare Thrift 管道（<see cref="SmartShareGateway"/>）：
/// 打开 = <c>desktop.open</c>（电脑管家没有独立的「激活」概念，打开即激活）、
/// 断开 = <c>desktop.close</c>、状态 = <c>desktop.isDeviceScreenShare</c>、
/// 扩展屏位置 = <c>padshare.share.set/getMonitorPosition</c>。
/// </para>
/// </summary>
public sealed class ScreenViewModel : ObservableObject
{
    private readonly SmartShareSession _smart = AppServices.SmartShare;
    private readonly SettingsService _settings = AppServices.Settings;

    private SmartShareDevice? _selectedDevice;
    private string _statusMessage = "就绪";
    private string _desktopStatus = "closed";
    private bool _isPadShareRunning;
    private bool _isBusy;
    private int _sidebarPosition = 6;
    private bool _embedMirrorWindow;
    private string _mirrorStatusText = "未共享桌面（打开共享桌面后这里会显示投屏画面）";

    public ScreenViewModel()
    {
        Devices = [];
        _embedMirrorWindow = _settings.EmbedMirrorWindow;
        _smart.TypedEventReceived += OnTypedEvent;

        RefreshCommand = TrackAsync(RefreshAsync, () => !IsBusy, ShowError);
        OpenCommand = TrackAsync(OpenAsync, () => SelectedDevice is not null && !IsBusy, ShowError);
        DisconnectCommand = TrackAsync(DisconnectAsync, () => SelectedDevice is not null && !IsBusy, ShowError);
        SaveSidebarCommand = TrackAsync(SaveSidebarAsync, () => !IsBusy, ShowError);
        ResetShortcutsCommand = TrackAsync(ResetShortcutsAsync, null, ShowError);
    }

    /// <summary>可共享桌面的设备（判定见 <see cref="CanShareDesktop"/>）。</summary>
    public ObservableCollection<SmartShareDevice> Devices { get; }

    public SmartShareDevice? SelectedDevice
    {
        get => _selectedDevice;
        set => SetProperty(ref _selectedDevice, value);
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
            }
        }
    }

    public string DesktopStatusText => DesktopStatus switch
    {
        "closed" => "未共享",
        "opening" => "正在连接…",
        "open" => "共享中",
        "interrupted" => "已中断",
        "failed" => "打开失败",
        _ => DesktopStatus,
    };

    /// <summary>扩展屏协同是否正在运行（<c>padshare.share.isRunning</c>）。</summary>
    public bool IsPadShareRunning
    {
        get => _isPadShareRunning;
        private set
        {
            if (SetProperty(ref _isPadShareRunning, value))
            {
                OnPropertyChanged(nameof(PadShareRunningText));
            }
        }
    }

    public string PadShareRunningText => IsPadShareRunning ? "扩展屏协同运行中" : "扩展屏协同未运行";

    /// <summary>
    /// 扩展屏位置：0 上方 / 1 下方 / 2 左上 / 3 左侧 / 4 左下 / 5 右上 / 6 右侧 / 7 右下
    /// （对齐电脑管家 <c>PadExtendPosition</c>）。
    /// </summary>
    public int SidebarPosition
    {
        get => _sidebarPosition;
        set => SetProperty(ref _sidebarPosition, value);
    }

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

    /// <summary>投屏画面宿主状态文案（等待窗口 / 已嵌入 / 已分离 / 失败）。</summary>
    public string MirrorStatusText
    {
        get => _mirrorStatusText;
        private set => SetProperty(ref _mirrorStatusText, value);
    }

    /// <summary>由页面上的 <c>MirrorWindowHost</c> 状态变化回调更新文案。</summary>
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

    /// <summary>刷新设备列表与共享状态。</summary>
    public ICommand RefreshCommand { get; }

    /// <summary>打开共享桌面（电脑管家侧 <c>desktop.open</c> 即等价于激活，界面不再单列「激活」）。</summary>
    public ICommand OpenCommand { get; }

    /// <summary>断开共享桌面。</summary>
    public ICommand DisconnectCommand { get; }

    /// <summary>保存扩展屏位置。</summary>
    public ICommand SaveSidebarCommand { get; }

    public ICommand ResetShortcutsCommand { get; }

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

    /// <summary>控制栏位置：0 隐藏 / 1 平板上左侧显示 / 2 平板上右侧显示。</summary>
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

    /// <summary>屏幕比例：0 与笔记本长宽比一致 / 1 填充平板。</summary>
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

    /// <summary>页面卸载时解绑会话事件，避免重复订阅。</summary>
    public void Detach() => _smart.TypedEventReceived -= OnTypedEvent;

    public async Task RefreshAsync()
    {
        // 妙享桌面首次进入时互联会话可能还在启动（宿主探测有超时），先等会话就绪再读设备，
        // 否则页面会停在「尚未连接电脑管家」且不自动恢复。
        await _smart.InitializeAsync().ConfigureAwait(true);

        if (_smart.Gateway is null)
        {
            StatusMessage = _smart.LastError ?? _smart.StatusText;
            return;
        }

        IsBusy = true;
        try
        {
            await RefreshDevicesAsync().ConfigureAwait(true);
            await RefreshStateAsync().ConfigureAwait(true);

            StatusMessage = Devices.Count == 0
                ? "未发现可共享桌面的设备"
                : $"已加载 {Devices.Count} 台可共享桌面的设备";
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

    /// <summary>重新拉取设备列表（保留当前选中项）。</summary>
    private async Task RefreshDevicesAsync()
    {
        var gateway = _smart.Gateway;
        if (gateway is null)
        {
            return;
        }

        var devices = await gateway.GetDevicesAsync().ConfigureAwait(true);
        ApplyDevices(devices);
    }

    /// <summary>刷新共享桌面状态、扩展屏协同状态与扩展屏位置。</summary>
    private async Task RefreshStateAsync()
    {
        var gateway = _smart.Gateway;
        if (gateway is null)
        {
            return;
        }

        IsPadShareRunning = await gateway.IsPadShareRunningAsync().ConfigureAwait(true);
        SidebarPosition = await gateway.GetPadShareMonitorPositionAsync().ConfigureAwait(true);

        // 共享桌面状态按设备查询（desktop.isDeviceScreenShare）：列表里任意一台在共享即算共享中
        DesktopStatus = await IsAnyDeviceSharingAsync(gateway).ConfigureAwait(true) ? "open" : "closed";
    }

    /// <summary>列表里是否有设备正在共享桌面。</summary>
    private async Task<bool> IsAnyDeviceSharingAsync(SmartShareGateway gateway)
    {
        foreach (var device in Devices)
        {
            if (await gateway.IsDesktopScreenShareAsync(device.IdHash).ConfigureAwait(true))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 可共享桌面的设备判定：电脑管家侧没有 HyperConnect 那种统一的 <c>capabilities</c> 对象，
    /// 按能力位与设备类型推导——平板（<see cref="SmartShareDeviceKind.Pad"/>）且带
    /// <see cref="SmartShareFeatures.PadShare"/> / <see cref="SmartShareFeatures.PadMirror"/> 能力位。
    /// </summary>
    private static bool CanShareDesktop(SmartShareDevice device)
    {
        if (device.Kind != SmartShareDeviceKind.Pad)
        {
            return false;
        }

        // 宿主没有下发能力位时按设备类型兜底，避免列表空掉
        return !device.HasExplicitFeatures
            || device.HasFeature(SmartShareFeatures.PadShare)
            || device.HasFeature(SmartShareFeatures.PadMirror);
    }

    /// <summary>打开共享桌面（电脑管家侧 <c>desktop.open</c> 即等价于激活）。</summary>
    private async Task OpenAsync()
    {
        var gateway = _smart.Gateway;
        var device = SelectedDevice;
        if (gateway is null || device is null)
        {
            StatusMessage = "先选择一台设备";
            return;
        }

        IsBusy = true;
        try
        {
            var accepted = await gateway.OpenDesktopAsync(device.IdHash).ConfigureAwait(true);
            if (!accepted)
            {
                DesktopStatus = "failed";
                StatusMessage = $"打开失败：电脑管家未受理「{device.DisplayName}」的共享桌面请求";
                return;
            }

            // 回包只表示宿主已受理，实际是否建立以 isDeviceScreenShare 为准
            DesktopStatus = "opening";
            StatusMessage = $"已请求与 {device.DisplayName} 打开共享桌面";

            if (await gateway.IsDesktopScreenShareAsync(device.IdHash).ConfigureAwait(true))
            {
                DesktopStatus = "open";
            }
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

    /// <summary>断开共享桌面（电脑管家侧 <c>desktop.close</c>）。</summary>
    private async Task DisconnectAsync()
    {
        var gateway = _smart.Gateway;
        var device = SelectedDevice;
        if (gateway is null || device is null)
        {
            StatusMessage = "先选择一台设备";
            return;
        }

        IsBusy = true;
        try
        {
            var accepted = await gateway.CloseDesktopAsync(device.IdHash).ConfigureAwait(true);
            if (!accepted)
            {
                StatusMessage = $"断开失败：电脑管家未受理「{device.DisplayName}」的断开请求";
                return;
            }

            DesktopStatus = "closed";
            StatusMessage = "已断开共享桌面";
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

    /// <summary>保存扩展屏位置（<c>padshare.share.setMonitorPosition</c>）。</summary>
    private async Task SaveSidebarAsync()
    {
        var gateway = _smart.Gateway;
        if (gateway is null)
        {
            StatusMessage = _smart.LastError ?? _smart.StatusText;
            return;
        }

        IsBusy = true;
        try
        {
            var accepted = await gateway.SetPadShareMonitorPositionAsync(SidebarPosition).ConfigureAwait(true);
            StatusMessage = accepted
                ? $"扩展屏位置已保存：{DescribePosition(SidebarPosition)}"
                : "扩展屏位置未保存";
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

    /// <summary>扩展屏位置的中文描述。</summary>
    private static string DescribePosition(int position) => position switch
    {
        0 => "上方",
        1 => "下方",
        2 => "左上",
        3 => "左侧",
        4 => "左下",
        5 => "右上",
        6 => "右侧",
        7 => "右下",
        _ => $"位置 {position}",
    };

    private void OnTypedEvent(SmartShareEvent evt)
    {
        switch (evt)
        {
            case DesktopEvent desktop:
                AppServices.Post(() => ApplyDesktopEvent(desktop));
                break;

            case PadShareEvent padShare:
                AppServices.Post(() => ApplyPadShareEvent(padShare));
                break;

            case DeviceListEvent deviceList:
                AppServices.Post(() => ApplyDeviceListEvent(deviceList));
                break;
        }
    }

    /// <summary>
    /// 设备列表变化：事件带整份列表时直接用（<c>deviceListGetResult</c> / <c>devicesChanged</c>），
    /// 只带单台设备时（<c>deviceAdded</c> / <c>deviceRemoved</c>）回查一次宿主。
    /// </summary>
    private void ApplyDeviceListEvent(DeviceListEvent evt)
    {
        if (evt.Devices.Count > 0)
        {
            ApplyDevices(evt.Devices);
            return;
        }

        _ = RefreshDevicesQuietlyAsync();
    }

    /// <summary>事件触发的设备列表刷新：失败只提示，不打断界面。</summary>
    private async Task RefreshDevicesQuietlyAsync()
    {
        try
        {
            await RefreshDevicesAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = ex.Message;
        }
    }

    /// <summary>用给定列表刷新设备集合（保留当前选中项）。</summary>
    private void ApplyDevices(IReadOnlyList<SmartShareDevice> devices)
    {
        var previousId = SelectedDevice?.IdHash;
        var supported = devices.Where(CanShareDesktop).ToList();

        Devices.Clear();
        foreach (var device in supported)
        {
            Devices.Add(device);
        }

        SelectedDevice = (previousId is null ? null : Devices.FirstOrDefault(d => d.IdHash == previousId))
            ?? Devices.FirstOrDefault(d => d.IsOnline)
            ?? Devices.FirstOrDefault();
    }

    /// <summary>
    /// 桌面族事件：<c>deviceScreenShareOpened</c> 的状态码 0 已关闭 / 1 已打开 / 2 连接中
    /// （对齐电脑管家 <c>DesktopShareRuntimeState</c>），以及冲突、不支持、授权三类提示。
    /// </summary>
    private void ApplyDesktopEvent(DesktopEvent evt)
    {
        // 共享桌面状态按设备聚合，带设备 id 的事件只在本页设备范围内的设备上生效
        if (!string.IsNullOrWhiteSpace(evt.DeviceId)
            && !Devices.Any(d => d.IdHash == evt.DeviceId))
        {
            return;
        }

        switch (evt.EventName)
        {
            case "deviceScreenShareOpened":
                DesktopStatus = evt.State switch
                {
                    1 => "open",
                    2 => "opening",
                    0 => "closed",
                    _ => DesktopStatus,
                };

                StatusMessage = evt.State switch
                {
                    1 => "共享桌面已打开",
                    2 => "正在建立共享桌面连接…",
                    0 => "共享桌面已关闭",
                    _ => StatusMessage,
                };
                break;

            case "screenShareConflict":
                DesktopStatus = "interrupted";
                StatusMessage = "其它设备正在共享桌面，本次请求被拒绝";
                break;

            case "unSupportScreenShare":
                DesktopStatus = "failed";
                StatusMessage = "对端设备不支持共享桌面";
                break;

            case "screenSharePermission":
                StatusMessage = string.IsNullOrWhiteSpace(evt.DeviceName)
                    ? "对端设备需要授权后才能共享桌面"
                    : $"「{evt.DeviceName}」需要授权后才能共享桌面";
                break;
        }
    }

    /// <summary>扩展屏族事件：协同启停、能力可用性与位置变化。</summary>
    private void ApplyPadShareEvent(PadShareEvent evt)
    {
        switch (evt.EventName)
        {
            case "share.shareModeOn":
                IsPadShareRunning = true;
                StatusMessage = "扩展屏协同已开始";
                break;

            case "share.shareModeExit":
                IsPadShareRunning = false;
                StatusMessage = "扩展屏协同已结束";
                break;

            case "share.shareModeStatus":
                if (evt.IsEnable is { } enabled)
                {
                    IsPadShareRunning = enabled;
                }

                break;

            case "coop.monitorPositionChange":
                if (evt.Position is { } position)
                {
                    SidebarPosition = position;
                }

                break;

            case "share.exceptionToast":
                IsPadShareRunning = false;
                StatusMessage = $"扩展屏协同异常：{evt.Exception ?? "未知原因"}";
                break;
        }
    }

    private void ShowError(Exception ex) => StatusMessage = ex.Message;
}
