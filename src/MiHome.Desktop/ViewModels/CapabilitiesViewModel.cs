using System.Collections.ObjectModel;
using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.SmartShare;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 「互联能力」页：把电脑管家独有的互联能力（平板协同 / 投屏接收 / 耳机 / 通话协作 /
/// 分布式相机 / NFC / 剪贴板同步 / 接续 / 远程文件管理）用 WinUI3 原生控件呈现。
/// <para>
/// 主口径是 HyperConnect：剪贴板开关 = <c>setFeatureSetting{crossDeviceClipboardEnabled}</c>、
/// 热点 = <c>requestHotspot</c> / <c>disconnectHotspot</c>，并按 <c>listDevices</c> 的能力位
/// （<c>clipboard</c> / <c>keyboardMouseShare</c>）决定是否允许下发。
/// 电脑管家 Thrift 仅补充 HC 未覆盖的能力（padshare 键鼠共享 / 镜像、Miracast 驱动、耳机、相机等）——
/// 此处以 HC 协议为准，MiSmartShare 仅作补充。
/// </para>
/// </summary>
public sealed class CapabilitiesViewModel : ObservableObject
{
    private readonly InterconnectSession _hc = AppServices.Interconnect;
    private readonly SmartShareSession _smart = AppServices.SmartShare;
    private readonly SettingsService _settings = AppServices.Settings;

    private InterconnectDevice? _hcSelected;

    private SmartShareDevice? _selectedDevice;
    private MiracastWindowInfo? _selectedMiracastWindow;
    private CameraCooperationCamera? _selectedCamera;
    private ClipboardItemViewModel? _selectedClipboardItem;

    private string _statusMessage = "就绪";
    private string _smartShareStatus = "尚未连接电脑管家";
    private string _earphoneBatteryText = string.Empty;
    private string _padShareRunningText = "未在协同";
    private string _hotspotText = "尚未查询";
    private bool _isBusy;

    private bool _handoffOn;
    private bool _remoteFileOn;
    private bool _showNotificationOn;
    private bool _earphoneAutoConnectOn;
    private bool _telephoneSilenceOn;

    private int _earphoneNoiseMode;
    private int _miracastMode;
    private string _miracastVerifyCode = string.Empty;

    private string _section = "keyboard";
    private bool _keyboardMouseFeatureOn;
    private bool _smartShareRefreshRunning;

    public CapabilitiesViewModel()
    {
        Devices = [];
        MiracastWindows = [];
        Cameras = [];
        ClipboardEvents = [];
        ClipboardItems = [];
        _smart.TypedEventReceived += OnSmartShareEvent;
        AppServices.Clipboard.StateChanged += OnClipboardStateChanged;

        RefreshCommand = TrackAsync(RefreshAsync, () => !IsBusy, ShowError);
        ConnectSmartDeviceCommand = TrackAsync(() => RunOnSelectedAsync(g => g.ConnectDeviceAsync(SelectedDevice!.IdHash), "已请求连接设备"), () => CanUseDevice, ShowError);
        DisconnectSmartDeviceCommand = TrackAsync(() => RunOnSelectedAsync(g => g.DisconnectDeviceAsync(SelectedDevice!.IdHash), "已断开设备"), () => CanUseDevice, ShowError);
        SwitchSmartDeviceCommand = TrackAsync(() => RunOnSelectedAsync(g => g.SwitchDeviceAsync(SelectedDevice!.IdHash), "已切换当前设备"), () => CanUseDevice, ShowError);
        RingSmartDeviceCommand = TrackAsync(() => RunOnSelectedAsync(g => g.RingAsync(SelectedDevice!.IdHash), "已开始响铃"), () => CanUseDevice, ShowError);
        StopRingSmartDeviceCommand = TrackAsync(() => RunOnSelectedAsync(g => g.StopRingAsync(SelectedDevice!.IdHash), "已停止响铃"), () => CanUseDevice, ShowError);
        PinSmartDeviceCommand = TrackAsync(() => RunOnSelectedAsync(g => g.SetPinnedAsync(SelectedDevice!.IdHash, pinned: true), "已置顶设备"), () => CanUseDevice, ShowError);
        UnpinSmartDeviceCommand = TrackAsync(() => RunOnSelectedAsync(g => g.SetPinnedAsync(SelectedDevice!.IdHash, pinned: false), "已取消置顶"), () => CanUseDevice, ShowError);
        StartPadShareCommand = TrackAsync(StartPadShareAsync, () => CanUseDevice, ShowError);
        ExitPadShareCommand = TrackAsync(ExitPadShareAsync, () => CanUseDevice, ShowError);
        ConfirmPadMouseCommand = TrackAsync(ConfirmPadMouseAsync, () => CanUseDevice, ShowError);

        RefreshMiracastCommand = TrackAsync(RefreshMiracastAsync, () => IsSmartShareReady, ShowError);
        StartMiracastCommand = TrackAsync(StartMiracastAsync, () => CanUseDevice, ShowError);
        SwitchMiracastCommand = TrackAsync(SwitchMiracastAsync, () => IsSmartShareReady, ShowError);
        StopMiracastCommand = TrackAsync(() => RunAsync(g => g.StopMiracastAsync(), "已停止投屏"), () => IsSmartShareReady, ShowError);
        CancelMiracastCommand = TrackAsync(() => RunAsync(g => g.CancelMiracastAsync(), "已取消投屏"), () => IsSmartShareReady, ShowError);
        SubmitVerifyCodeCommand = TrackAsync(SubmitVerifyCodeAsync, () => IsSmartShareReady, ShowError);
        UpdateMiracastDriverCommand = TrackAsync(() => RunOnSelectedAsync(g => g.UpdateMiracastDriverAsync(SelectedDevice!.IdHash, cancel: false), "已开始更新投屏驱动"), () => CanUseDevice, ShowError);
        CancelMiracastDriverCommand = TrackAsync(() => RunOnSelectedAsync(g => g.UpdateMiracastDriverAsync(SelectedDevice!.IdHash, cancel: true), "已取消投屏驱动更新"), () => CanUseDevice, ShowError);

        ConnectEarphoneCommand = TrackAsync(() => RunEarphoneAsync(g => g.ConnectEarphoneAsync(SelectedLocalId), "已请求连接耳机"), () => HasEarphone, ShowError);
        DisconnectEarphoneCommand = TrackAsync(() => RunEarphoneAsync(g => g.DisconnectEarphoneAsync(SelectedLocalId), "已断开耳机"), () => HasEarphone, ShowError);
        UnpairEarphoneCommand = TrackAsync(() => RunEarphoneAsync(g => g.UnpairEarphoneAsync(SelectedLocalId), "已解除配对"), () => HasEarphone, ShowError);
        ReloadEarphonesCommand = TrackAsync(() => RunAsync(g => g.ReloadAllPodsAsync(), "已重新加载耳机列表"), () => IsSmartShareReady, ShowError);

        AnswerTelephoneCommand = TrackAsync(() => RunOnSelectedAsync(g => g.AnswerTelephoneAsync(SelectedDevice!.IdHash), "已接听"), () => CanUseDevice, ShowError);
        RejectTelephoneCommand = TrackAsync(() => RunOnSelectedAsync(g => g.RejectTelephoneAsync(SelectedDevice!.IdHash), "已拒接"), () => CanUseDevice, ShowError);
        HangupTelephoneCommand = TrackAsync(() => RunOnSelectedAsync(g => g.HangupTelephoneAsync(SelectedDevice!.IdHash), "已挂断"), () => CanUseDevice, ShowError);

        RefreshCamerasCommand = TrackAsync(RefreshCamerasAsync, () => IsSmartShareReady, ShowError);
        SelectCameraCommand = TrackAsync(SelectCameraAsync, () => SelectedCamera is not null, ShowError);
        ResetCameraCommand = TrackAsync(ResetCameraAsync, () => IsSmartShareReady, ShowError);

        ReceiveNfcFilesCommand = TrackAsync(() => RunAsync(g => g.ReceiveNfcTouchFilesAsync(), "已接收 NFC 触碰文件"), () => IsSmartShareReady, ShowError);
        RejectNfcFilesCommand = TrackAsync(() => RunAsync(g => g.RejectNfcTouchFilesAsync(), "已拒绝 NFC 传文件"), () => IsSmartShareReady, ShowError);
        OpenSmartClipboardCommand = TrackAsync(() => RunAsync(g => g.OpenSmartClipboardAsync(), "已打开跨设备剪贴板"), () => IsSmartShareReady, ShowError);
        ShowClipboardListCommand = TrackAsync(
            () => RunAsync(g => g.ShowClipboardListAsync(open: true), "已请求宿主打开剪贴板列表"),
            () => IsSmartShareReady,
            ShowError);
        CancelClipboardPasteCommand = TrackAsync(
            () => RunAsync(g => g.CancelClipboardPasteAsync(), "已取消粘贴"),
            () => IsSmartShareReady,
            ShowError);
        PasteClipboardItemCommand = TrackAsync(PasteClipboardItemAsync, () => CanPasteClipboardItem, ShowError);
        DeleteClipboardItemCommand = TrackAsync(DeleteClipboardItemAsync, () => CanUseClipboardItem, ShowError);
        OpenClipboardUrlCommand = TrackAsync(OpenClipboardUrlAsync, () => CanUseClipboardItem, ShowError);
        RequestHotspotCommand = TrackAsync(RequestHotspotAsync, () => CanUseDevice, ShowError);
        DisconnectHotspotCommand = TrackAsync(DisconnectHotspotAsync, () => !IsBusy, ShowError);
    }

    public ObservableCollection<SmartShareDevice> Devices { get; }

    public ObservableCollection<MiracastWindowInfo> MiracastWindows { get; }

    public ObservableCollection<CameraCooperationCamera> Cameras { get; }

    /// <summary>跨设备剪贴板事件流（<c>smartshare.relayBox.event.clipboardSync.*</c>）。</summary>
    public ObservableCollection<ClipboardEventItem> ClipboardEvents { get; }

    /// <summary>跨设备剪贴板条目（<c>clipboardSync.thumbnailDataList</c> 推送的 <c>list[]</c>）。</summary>
    public ObservableCollection<ClipboardItemViewModel> ClipboardItems { get; }

    public ClipboardItemViewModel? SelectedClipboardItem
    {
        get => _selectedClipboardItem;
        set
        {
            if (!SetProperty(ref _selectedClipboardItem, value))
            {
                return;
            }

            OnPropertyChanged(nameof(CanUseClipboardItem));
            OnPropertyChanged(nameof(CanPasteClipboardItem));
        }
    }

    /// <summary>选中条目存在即可删除 / 打开链接。</summary>
    public bool CanUseClipboardItem => IsSmartShareReady && SelectedClipboardItem is not null;

    /// <summary>只有远端条目才能"粘贴到本机"。</summary>
    public bool CanPasteClipboardItem
        => CanUseClipboardItem && SelectedClipboardItem!.Source == ClipboardItemSource.Remote;

    public string ClipboardItemSummary => ClipboardItems.Count == 0
        ? "暂无跨设备剪贴板条目"
        : $"{ClipboardItems.Count} 条条目（远端条目可粘贴到本机）";

    /// <summary>当前功能分区：keyboard（键鼠共享）/ clipboard（跨设备剪贴板）。</summary>
    public string Section => _section;

    public string SectionTitle => _section switch
    {
        "clipboard" => "跨设备剪贴板",
        _ => "键鼠共享",
    };

    public string SectionDescription => _section switch
    {
        "clipboard" => "在电脑与手机 / 平板之间同步剪贴板内容，开关与事件状态来自电脑管家。",
        _ => "用电脑的键盘和鼠标操作平板：平板协同开始后，在平板上确认接管即可。",
    };

    public bool ShowDevicePicker => _section != "clipboard";

    public bool ShowKeyboardSection => _section == "keyboard";

    public bool ShowClipboardSection => _section == "clipboard";

    /// <summary>页面导航参数切换功能分区（同一页面内切换时不需要重新走 Frame）。</summary>
    public void SetSection(string section)
    {
        var normalized = section switch
        {
            "clipboard" => "clipboard",
            _ => "keyboard",
        };

        if (normalized == _section)
        {
            return;
        }

        _section = normalized;
        OnPropertyChanged(nameof(Section));
        OnPropertyChanged(nameof(SectionTitle));
        OnPropertyChanged(nameof(SectionDescription));
        OnPropertyChanged(nameof(ShowDevicePicker));
        OnPropertyChanged(nameof(ShowKeyboardSection));
        OnPropertyChanged(nameof(ShowClipboardSection));
    }

    public string ClipboardEventText => ClipboardEvents.Count == 0
        ? "暂无剪贴板同步事件"
        : $"最近 {ClipboardEvents.Count} 条事件";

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
            OnPropertyChanged(nameof(HasEarphone));
            OnPropertyChanged(nameof(EarphoneBatteryText));
            _ = LoadSelectedEarphoneAsync();
        }
    }

    public string SelectedDeviceSummary
    {
        get
        {
            if (SelectedDevice is null)
            {
                return "未选择设备";
            }

            var battery = SelectedDevice.HasBatterySnapshot ? $" · 电量 {SelectedDevice.BatteryPercent}%" : string.Empty;
            return $"{SelectedDevice.DisplayName} · {KindText(SelectedDevice.Kind)} · {(SelectedDevice.IsOnline ? "在线" : "离线")}{battery}";
        }
    }

    public bool HasEarphone => SelectedDevice?.Kind == SmartShareDeviceKind.Earphone && SelectedDevice.LocalId > 0;

    public int SelectedLocalId => SelectedDevice?.LocalId ?? 0;

    public string SmartShareStatusText
    {
        get => _smartShareStatus;
        private set
        {
            if (SetProperty(ref _smartShareStatus, value))
            {
                OnPropertyChanged(nameof(ScanSmartShareText));
            }
        }
    }

    public string ScanSmartShareText => _smart.IsReady
        ? "数据来源：小米电脑管家"
        : $"未连接：{_smart.LastError ?? _smart.StatusText}";

    public bool IsSmartShareReady => _smart.IsReady;

    /// <summary>键鼠共享（padshare）不可用：补充通道不在时整块功能不可用，界面给出明确提示。</summary>
    public bool IsPadShareUnavailable => !IsSmartShareReady;

    public string PadShareUnavailableText => IsSmartShareReady
        ? string.Empty
        : "键鼠共享当前不可用：需要小米互传补充通道（MiSmartShareHost，默认发布包不随包；"
            + "装了小米电脑管家后可用）。";

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanUseDevice));
            }
        }
    }

    public bool CanUseDevice => IsSmartShareReady && SelectedDevice is not null && !IsBusy;

    public string EarphoneBatteryText
    {
        get => _earphoneBatteryText;
        private set => SetProperty(ref _earphoneBatteryText, value);
    }

    public int EarphoneNoiseMode
    {
        get => _earphoneNoiseMode;
        set
        {
            if (!SetProperty(ref _earphoneNoiseMode, value) || !HasEarphone)
            {
                return;
            }

            _ = SetNoiseModeAsync((EarphoneNoiseMode)value);
        }
    }

    public bool EarphoneAutoConnectOn
    {
        get => _earphoneAutoConnectOn;
        set
        {
            if (!SetProperty(ref _earphoneAutoConnectOn, value) || !HasEarphone)
            {
                return;
            }

            _ = SetEarphoneAutoConnectAsync(value);
        }
    }

    public string PadShareRunningText
    {
        get => _padShareRunningText;
        private set => SetProperty(ref _padShareRunningText, value);
    }

    // ---------------------------------------------------------------- 键鼠 / 剪贴板设置（本地持久化）

    /// <summary>键鼠共享：屏幕边缘快捷连接。</summary>
    public bool KeyboardEdgeQuickConnect
    {
        get => _settings.KeyboardEdgeQuickConnect;
        set
        {
            if (value == _settings.KeyboardEdgeQuickConnect)
            {
                return;
            }

            _settings.KeyboardEdgeQuickConnect = value;
            OnPropertyChanged();
        }
    }

    /// <summary>键鼠共享：跨屏布局（0 左 / 1 右 / 2 上 / 3 下）。</summary>
    public int KeyboardPadLayout
    {
        get => _settings.KeyboardPadLayout;
        set
        {
            if (value == _settings.KeyboardPadLayout)
            {
                return;
            }

            _settings.KeyboardPadLayout = value;
            OnPropertyChanged();
        }
    }

    public bool LayoutLeft
    {
        get => KeyboardPadLayout == 0;
        set
        {
            if (value)
            {
                SetLayout(0);
            }
        }
    }

    public bool LayoutRight
    {
        get => KeyboardPadLayout == 1;
        set
        {
            if (value)
            {
                SetLayout(1);
            }
        }
    }

    public bool LayoutAbove
    {
        get => KeyboardPadLayout == 2;
        set
        {
            if (value)
            {
                SetLayout(2);
            }
        }
    }

    public bool LayoutBelow
    {
        get => KeyboardPadLayout == 3;
        set
        {
            if (value)
            {
                SetLayout(3);
            }
        }
    }

    private void SetLayout(int layout)
    {
        _settings.KeyboardPadLayout = layout;
        OnPropertyChanged(nameof(KeyboardPadLayout));
        OnPropertyChanged(nameof(LayoutLeft));
        OnPropertyChanged(nameof(LayoutRight));
        OnPropertyChanged(nameof(LayoutAbove));
        OnPropertyChanged(nameof(LayoutBelow));
    }

    /// <summary>跨设备剪贴板：显示托盘图标（本地设置 + 宿主 <c>setTrayIconVisible</c>）。</summary>
    public bool ClipboardTrayIcon
    {
        get => _settings.ClipboardTrayIcon;
        set
        {
            if (value == _settings.ClipboardTrayIcon)
            {
                return;
            }

            _settings.ClipboardTrayIcon = value;
            OnPropertyChanged();

            if (IsSmartShareReady)
            {
                _ = RunAsync(
                    g => g.SetClipboardTrayIconVisibleAsync(value),
                    value ? "已显示剪贴板托盘图标" : "已隐藏剪贴板托盘图标");
            }
        }
    }

    /// <summary>跨设备剪贴板：打开剪贴板快捷键（本地设置 + 宿主 <c>updateShortcutKey</c>）。</summary>
    public string ClipboardShortcut
    {
        get => _settings.ClipboardShortcut;
        set
        {
            if (value == _settings.ClipboardShortcut)
            {
                return;
            }

            _settings.ClipboardShortcut = value;
            OnPropertyChanged();

            if (IsSmartShareReady && !string.IsNullOrWhiteSpace(value))
            {
                _ = RunAsync(g => g.UpdateClipboardShortcutAsync(value), $"已保存剪贴板快捷键 {value}");
            }
        }
    }

    public int MiracastMode
    {
        get => _miracastMode;
        set => SetProperty(ref _miracastMode, value);
    }

    public MiracastWindowInfo? SelectedMiracastWindow
    {
        get => _selectedMiracastWindow;
        set => SetProperty(ref _selectedMiracastWindow, value);
    }

    public string MiracastVerifyCode
    {
        get => _miracastVerifyCode;
        set => SetProperty(ref _miracastVerifyCode, value);
    }

    public CameraCooperationCamera? SelectedCamera
    {
        get => _selectedCamera;
        set => SetProperty(ref _selectedCamera, value);
    }

    /// <summary>键鼠共享总开关（<c>padshare.mouseTrigger.setSettings</c> 的 <c>on</c>）。</summary>
    public bool KeyboardMouseFeatureOn
    {
        get => _keyboardMouseFeatureOn;
        set
        {
            if (!SetProperty(ref _keyboardMouseFeatureOn, value))
            {
                return;
            }

            _ = SetKeyboardMouseFeatureAsync(value);
        }
    }
    public bool ClipboardSyncOn
    {
        get => AppServices.Clipboard.IsEnabled;
        set
        {
            if (value == AppServices.Clipboard.IsEnabled)
            {
                return;
            }

            _ = SetClipboardSyncAsync(value);
        }
    }

    /// <summary>剪贴板开关的实际状态说明（含目标设备与未生效原因）。</summary>
    public string ClipboardSyncStatusText => AppServices.Clipboard.StatusText;

    /// <summary>剪贴板同步开关全局热键的注册状态。</summary>
    public string ClipboardHotkeyStatusText => AppServices.ClipboardHotkeys.StatusText;

    /// <summary>剪贴板同步开关的全局热键（本机注册，与「打开剪贴板」的原生快捷键分开）。</summary>
    public string ClipboardToggleShortcut
    {
        get => _settings.ClipboardToggleShortcut;
        set
        {
            if (value == _settings.ClipboardToggleShortcut)
            {
                return;
            }

            _settings.ClipboardToggleShortcut = value;
            OnPropertyChanged();
            App.Current.ApplyClipboardHotkey();
            OnPropertyChanged(nameof(ClipboardHotkeyStatusText));
        }
    }

    public bool HandoffOn
    {
        get => _handoffOn;
        set
        {
            if (!SetProperty(ref _handoffOn, value) || !IsSmartShareReady)
            {
                return;
            }

            _ = RunAsync(g => g.SetHandoffSwitchAsync(value), value ? "已开启应用接续" : "已关闭应用接续");
        }
    }

    public bool RemoteFileOn
    {
        get => _remoteFileOn;
        set
        {
            if (!SetProperty(ref _remoteFileOn, value) || !IsSmartShareReady)
            {
                return;
            }

            _ = RunAsync(g => g.SetRemoteFileManagementAsync(value), value ? "已开启远程文件管理" : "已关闭远程文件管理");
        }
    }

    public bool ShowNotificationOn
    {
        get => _showNotificationOn;
        set
        {
            if (!SetProperty(ref _showNotificationOn, value) || !IsSmartShareReady)
            {
                return;
            }

            _ = RunAsync(g => g.SetShowNotificationAsync(value), value ? "已开启通知展示" : "已关闭通知展示");
        }
    }

    public bool TelephoneSilenceOn
    {
        get => _telephoneSilenceOn;
        set
        {
            if (!SetProperty(ref _telephoneSilenceOn, value) || !CanUseDevice)
            {
                return;
            }

            _ = RunOnSelectedAsync(g => g.SetTelephoneSilenceAsync(SelectedDevice!.IdHash, value), value ? "已静音" : "已取消静音");
        }
    }

    public string HotspotText
    {
        get => _hotspotText;
        private set => SetProperty(ref _hotspotText, value);
    }

    public ICommand RefreshCommand { get; }

    public ICommand ConnectSmartDeviceCommand { get; }

    public ICommand DisconnectSmartDeviceCommand { get; }

    public ICommand SwitchSmartDeviceCommand { get; }

    public ICommand RingSmartDeviceCommand { get; }

    public ICommand StopRingSmartDeviceCommand { get; }

    public ICommand PinSmartDeviceCommand { get; }

    public ICommand UnpinSmartDeviceCommand { get; }

    public ICommand StartPadShareCommand { get; }

    public ICommand ExitPadShareCommand { get; }

    public ICommand ConfirmPadMouseCommand { get; }

    public ICommand RefreshMiracastCommand { get; }

    public ICommand StartMiracastCommand { get; }

    public ICommand SwitchMiracastCommand { get; }

    public ICommand StopMiracastCommand { get; }

    public ICommand CancelMiracastCommand { get; }

    public ICommand SubmitVerifyCodeCommand { get; }

    public ICommand UpdateMiracastDriverCommand { get; }

    public ICommand CancelMiracastDriverCommand { get; }

    public ICommand ConnectEarphoneCommand { get; }

    public ICommand DisconnectEarphoneCommand { get; }

    public ICommand UnpairEarphoneCommand { get; }

    public ICommand ReloadEarphonesCommand { get; }

    public ICommand AnswerTelephoneCommand { get; }

    public ICommand RejectTelephoneCommand { get; }

    public ICommand HangupTelephoneCommand { get; }

    public ICommand RefreshCamerasCommand { get; }

    public ICommand SelectCameraCommand { get; }

    public ICommand ResetCameraCommand { get; }

    public ICommand ReceiveNfcFilesCommand { get; }

    public ICommand RejectNfcFilesCommand { get; }

    public ICommand OpenSmartClipboardCommand { get; }

    public ICommand ShowClipboardListCommand { get; }

    public ICommand CancelClipboardPasteCommand { get; }

    public ICommand PasteClipboardItemCommand { get; }

    public ICommand DeleteClipboardItemCommand { get; }

    public ICommand OpenClipboardUrlCommand { get; }

    public ICommand RequestHotspotCommand { get; }

    public ICommand DisconnectHotspotCommand { get; }

    /// <summary>页面卸载时解绑电脑管家事件回调，避免页面重建后重复订阅。</summary>
    public void Detach()
    {
        _smart.TypedEventReceived -= OnSmartShareEvent;
        AppServices.Clipboard.StateChanged -= OnClipboardStateChanged;
    }

    /// <summary>读取 HC 设备与能力位（剪贴板 / 键鼠共享），用于开关下发前的能力校验。</summary>
    private async Task RefreshHcCapabilitiesAsync()
    {
        await _hc.InitializeAsync().ConfigureAwait(true);
        var client = _hc.Client;
        if (client is null)
        {
            _hcSelected = null;
            return;
        }

        try
        {
            var devices = await client.ListDevicesAsync().ConfigureAwait(true);
            _hcSelected = devices.FirstOrDefault(d =>
                    SelectedDevice is not null &&
                    string.Equals(d.DisplayName, SelectedDevice.DisplayName, StringComparison.OrdinalIgnoreCase))
                ?? devices.FirstOrDefault(d => d.Selected)
                ?? devices.FirstOrDefault(d => d.IsOnline)
                ?? devices.FirstOrDefault();
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            _hcSelected = null;
            AppLog.Warn($"读取 HC 能力位失败（剪贴板 / 键鼠开关按补充通道处理）：{ex.Message}");
        }
    }

    private async Task SetKeyboardMouseFeatureAsync(bool enabled)
    {
        // 此处以 HC 协议为准，MiSmartShare 仅作补充：键鼠共享是否可用取决于 HC 能力位；
        // HC 没有独立开关方法，宿主在共享桌面打开后按能力位接管，开关只做能力位校验。
        if (enabled && _hcSelected is { } hcDevice && !hcDevice.Capabilities.KeyboardMouseShare)
        {
            _keyboardMouseFeatureOn = false;
            OnPropertyChanged(nameof(KeyboardMouseFeatureOn));
            StatusMessage = $"{hcDevice.DisplayName} 未声明键鼠共享能力位";
            return;
        }

        await RunAsync(
            g => g.SetPadShareMouseTriggerSettingsAsync(enabled),
            enabled ? "已开启键鼠共享" : "已关闭键鼠共享").ConfigureAwait(true);
    }

    /// <summary>
    /// 跨设备剪贴板开关：全部交给 <see cref="ClipboardSyncService"/>（HC <c>setFeatureSetting</c> → 回读 → 落盘）。
    /// 开关本身不再回退电脑管家通道：回读不一致或原生拒绝时必须显示「未生效」，不能双后端互相遮盖。
    /// </summary>
    private async Task SetClipboardSyncAsync(bool enabled)
    {
        await AppServices.Clipboard.SetEnabledAsync(enabled).ConfigureAwait(true);
        StatusMessage = AppServices.Clipboard.StatusText;
        RaiseClipboardState();
    }

    private void OnClipboardStateChanged() => RaiseClipboardState();

    private void RaiseClipboardState()
    {
        OnPropertyChanged(nameof(ClipboardSyncOn));
        OnPropertyChanged(nameof(ClipboardSyncStatusText));
        OnPropertyChanged(nameof(ClipboardHotkeyStatusText));
    }

    /// <summary>
    /// 电脑管家事件回调：只保留 <c>clipboardSync</c> 相关事件用于剪贴板页展示
    /// （原生订阅面见 docs/xiaomipcmanager/09 §9.3.6）。
    /// <para>
    /// 事件已由 <see cref="SmartShareEventParser"/> 强类型化（字段表
    /// <c>_re/XiaomiPCManager/08-static/event-fields.csv</c>），这里直接读字段，
    /// 不再对原始 JSON 二次解析；未建模字段仍可从 <see cref="SmartShareEvent.Payload"/> 取。
    /// </para>
    /// </summary>
    private void OnSmartShareEvent(SmartShareEvent evt)
    {
        if (evt is not ClipboardSyncEvent clipboard)
        {
            return;
        }

        var detail = DescribeClipboardEvent(clipboard);
        AppServices.Post(() =>
        {
            ClipboardEvents.Insert(0, new ClipboardEventItem(DateTime.Now, clipboard.Method, detail));
            while (ClipboardEvents.Count > 30)
            {
                ClipboardEvents.RemoveAt(ClipboardEvents.Count - 1);
            }

            // 电脑管家报告开关变化时只当作通知：以 HC getFeatureSettings 回读为准重新判定，
            // 不再用电脑管家的值直接改界面状态（两套后端互相覆盖会让「生效」含义漂移）
            if (clipboard.Is(SmartShareEventFamily.RelayBox, SmartShareEventNames.ClipboardSwitchChanged))
            {
                AppLog.Write($"电脑管家报告剪贴板开关变化（Enabled={clipboard.Enabled}），按 HC 回读复核");
                _ = AppServices.Clipboard.RefreshAsync();
            }

            // 条目列表（thumbnailDataList）：清空重填，默认选第一条远端条目（可粘贴）
            if (clipboard.Items.Count > 0)
            {
                ClipboardItems.Clear();
                foreach (var item in clipboard.Items)
                {
                    ClipboardItems.Add(new ClipboardItemViewModel(item));
                }

                SelectedClipboardItem = ClipboardItems.FirstOrDefault(static i => i.Source == ClipboardItemSource.Remote)
                    ?? ClipboardItems.FirstOrDefault();
                OnPropertyChanged(nameof(ClipboardItemSummary));
                OnPropertyChanged(nameof(CanUseClipboardItem));
                OnPropertyChanged(nameof(CanPasteClipboardItem));
            }

            OnPropertyChanged(nameof(ClipboardEventText));
        });
    }

    /// <summary>把强类型剪贴板事件拼成一行可读文本（界面上每条事件只占一行）。</summary>
    private static string DescribeClipboardEvent(ClipboardSyncEvent evt)
    {
        var parts = new List<string>(5);
        if (evt.Enabled is { } enabled)
        {
            parts.Add(enabled ? "同步已开启" : "同步已关闭");
        }

        if (!string.IsNullOrWhiteSpace(evt.DeviceName))
        {
            parts.Add($"设备 {evt.DeviceName}");
        }

        if (!string.IsNullOrWhiteSpace(evt.TextShow))
        {
            parts.Add(evt.TextShow);
        }

        if (!string.IsNullOrWhiteSpace(evt.Message))
        {
            parts.Add(evt.Message);
        }

        if (!string.IsNullOrWhiteSpace(evt.ErrorType))
        {
            parts.Add($"错误 {evt.ErrorType}");
        }

        if (evt.Progress is { } progress)
        {
            var total = evt.TotalLength ?? evt.TotalSize ?? 0;
            var current = evt.TransferredLength ?? evt.CurrentSize ?? 0;
            parts.Add($"进度 {progress:P0}（{current}/{total}）");
        }

        return parts.Count == 0 ? evt.Payload.ToJsonString() : string.Join(" · ", parts);
    }

    /// <summary>
    /// 读取宿主的托盘图标 / 快捷键设置（B 级方法：宿主未实现时静默跳过，不打断整页刷新）。
    /// 只写本地设置与字段，不经过 setter（避免回写触发一次多余 RPC）。
    /// </summary>
    private async Task RefreshClipboardSettingsAsync(SmartShareGateway gateway)
    {
        try
        {
            var visible = await gateway.GetClipboardTrayIconVisibleAsync().ConfigureAwait(true);
            if (visible is { } tray && _settings.ClipboardTrayIcon != tray)
            {
                _settings.ClipboardTrayIcon = tray;
                OnPropertyChanged(nameof(ClipboardTrayIcon));
            }
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            // 宿主未实现（-32601）时忽略
        }

        try
        {
            var shortcut = await gateway.GetClipboardShortcutAsync().ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(shortcut) && !string.Equals(_settings.ClipboardShortcut, shortcut, StringComparison.Ordinal))
            {
                _settings.ClipboardShortcut = shortcut;
                OnPropertyChanged(nameof(ClipboardShortcut));
            }
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            // 同上
        }
    }

    /// <summary>把远端条目粘贴到本机剪贴板（<c>clipboardSync.startPaste</code>）。</summary>
    private async Task PasteClipboardItemAsync()
    {
        var item = SelectedClipboardItem;
        if (item is null)
        {
            StatusMessage = "先选择一条剪贴板条目";
            return;
        }

        if (item.Source != ClipboardItemSource.Remote)
        {
            StatusMessage = "只能粘贴远端设备的条目";
            return;
        }

        await RunAsync(
            g => g.StartClipboardPasteAsync(item.SeqId, item.DeviceId),
            $"已请求粘贴「{item.Title}」").ConfigureAwait(true);
    }

    /// <summary>删除条目（<c>clipboardSync.deleteListItem</code>）。</summary>
    private async Task DeleteClipboardItemAsync()
    {
        var item = SelectedClipboardItem;
        if (item is null)
        {
            StatusMessage = "先选择一条剪贴板条目";
            return;
        }

        await RunAsync(
            g => g.DeleteClipboardItemAsync(item.SeqId, item.DeviceId),
            $"已删除「{item.Title}」").ConfigureAwait(true);
    }

    /// <summary>在远端打开条目里的链接（<c>clipboardSync.openRemoteUrl</code>）。</summary>
    private async Task OpenClipboardUrlAsync()
    {
        var item = SelectedClipboardItem;
        if (item is null)
        {
            StatusMessage = "先选择一条剪贴板条目";
            return;
        }

        await RunAsync(
            g => g.OpenClipboardRemoteUrlAsync(item.SeqId, item.DeviceId),
            "已在远端打开链接").ConfigureAwait(true);
    }

    public async Task RefreshAsync()
    {
        var startedAt = Environment.TickCount64;

        // HC 是主路径：先拿 HC 数据并立即渲染，不等电脑管家 / 随包宿主。
        await RefreshHcCapabilitiesAsync().ConfigureAwait(true);
        await AppServices.Clipboard.RefreshAsync().ConfigureAwait(true);
        RaiseClipboardState();
        RaiseSmartShareState();
        AppLog.Write($"能力页 HC 区块已渲染：耗时 {Environment.TickCount64 - startedAt} ms"
            + $"（HC 已连接={_hc.IsConnected}，补充通道就绪={_smart.IsReady}）");

        // 补充通道后到再补：初始化失败只影响 padshare / 条目类区块，不影响 HC 区块。
        _ = RefreshSmartShareAsync();
    }

    /// <summary>把补充通道的当前状态同步到界面文案（不触发任何网络调用）。</summary>
    private void RaiseSmartShareState()
    {
        SmartShareStatusText = _smart.StatusText;
        OnPropertyChanged(nameof(IsSmartShareReady));
        OnPropertyChanged(nameof(IsPadShareUnavailable));
        OnPropertyChanged(nameof(PadShareUnavailableText));
        OnPropertyChanged(nameof(ScanSmartShareText));
        OnPropertyChanged(nameof(CanUseDevice));
    }

    /// <summary>后台补数据：初始化补充通道并刷新 padshare / 条目类区块，不阻塞 HC 渲染。</summary>
    private async Task RefreshSmartShareAsync()
    {
        if (_smartShareRefreshRunning)
        {
            return;
        }

        _smartShareRefreshRunning = true;
        var startedAt = Environment.TickCount64;
        try
        {
            await _smart.InitializeAsync().ConfigureAwait(true);
            RaiseSmartShareState();

            var gateway = _smart.Gateway;
            if (gateway is null)
            {
                StatusMessage = _smart.LastError
                    ?? (_hc.IsConnected
                        ? "电脑管家补充通道不可用（HC 剪贴板 / 热点仍可用）"
                        : "互联后端不可用");
                return;
            }

            IsBusy = true;
            try
            {
                var previousId = SelectedDevice?.IdHash;
                var devices = await gateway.GetDevicesAsync().ConfigureAwait(true);
                Devices.Clear();
                foreach (var device in devices)
                {
                    Devices.Add(device);
                }

                SelectedDevice = (previousId is null ? null : Devices.FirstOrDefault(d => d.IdHash == previousId))
                    ?? Devices.FirstOrDefault(d => d.Kind == SmartShareDeviceKind.Phone)
                    ?? Devices.FirstOrDefault();

                await RefreshPadShareStateAsync(gateway).ConfigureAwait(true);

                _handoffOn = await gateway.GetHandoffSwitchAsync().ConfigureAwait(true);
                _remoteFileOn = await gateway.GetRemoteFileManagementAsync().ConfigureAwait(true);
                _showNotificationOn = await gateway.GetShowNotificationAsync().ConfigureAwait(true);
                OnPropertyChanged(nameof(HandoffOn));
                OnPropertyChanged(nameof(RemoteFileOn));
                OnPropertyChanged(nameof(ShowNotificationOn));

                await RefreshClipboardSettingsAsync(gateway).ConfigureAwait(true);

                var mouseTrigger = await gateway.GetPadShareMouseTriggerSettingsAsync().ConfigureAwait(true);
                if (mouseTrigger is not null)
                {
                    _keyboardMouseFeatureOn = mouseTrigger.Value;
                    OnPropertyChanged(nameof(KeyboardMouseFeatureOn));
                }

                await RefreshMiracastInternalAsync(gateway).ConfigureAwait(true);
                await RefreshCamerasInternalAsync(gateway).ConfigureAwait(true);
                await RefreshHotspotAsync().ConfigureAwait(true);

                StatusMessage = Devices.Count == 0 ? "电脑管家未发现互联设备" : $"已加载 {Devices.Count} 台互联设备";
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
        finally
        {
            _smartShareRefreshRunning = false;
            RaiseSmartShareState();
            AppLog.Write($"能力页补充通道刷新结束：耗时 {Environment.TickCount64 - startedAt} ms"
                + $"（就绪={_smart.IsReady}，设备数={Devices.Count}）");
        }
    }

    private async Task RefreshPadShareStateAsync(SmartShareGateway gateway)
    {
        var running = await gateway.IsPadShareRunningAsync().ConfigureAwait(true);
        PadShareRunningText = running ? "协同中" : "未在协同";
    }

    private async Task RefreshMiracastInternalAsync(SmartShareGateway gateway)
    {
        var windows = await gateway.GetMiracastWindowsAsync().ConfigureAwait(true);
        MiracastWindows.Clear();
        foreach (var window in windows)
        {
            MiracastWindows.Add(window);
        }

        SelectedMiracastWindow ??= MiracastWindows.FirstOrDefault();
    }

    private async Task RefreshCamerasInternalAsync(SmartShareGateway gateway)
    {
        var cameras = await gateway.GetCamerasAsync().ConfigureAwait(true);
        Cameras.Clear();
        foreach (var camera in cameras)
        {
            Cameras.Add(camera);
        }

        SelectedCamera ??= Cameras.FirstOrDefault();
    }

    /// <summary>
    /// 热点 / 网络协同状态：电脑管家侧对应「自动连接汽车网络」与 Wi-Fi 开关，
    /// 没有「网络类型 / 热点状态 / SSID」那套查询。
    /// </summary>
    private async Task RefreshHotspotAsync()
    {
        var gateway = _smart.Gateway;
        if (gateway is null)
        {
            HotspotText = "电脑管家未连接";
            return;
        }

        try
        {
            var autoConnectCar = await gateway.GetAutoConnectCarAsync().ConfigureAwait(true);
            var wifiEnabled = await gateway.GetRadioStateAsync(HwRadioType.Wifi).ConfigureAwait(true);
            HotspotText = $"自动连接汽车网络：{(autoConnectCar ? "已开启" : "已关闭")} · "
                + $"Wi-Fi：{(wifiEnabled ? "开" : "关")}";
        }
        catch (InterconnectException ex)
        {
            HotspotText = ex.Message;
        }
    }

    private async Task OpenSmartShareAsync()
    {
        await _smart.InitializeAsync().ConfigureAwait(true);
        if (_smart.Gateway is null)
        {
            throw new InterconnectException(
                SmartShareErrors.HostNotFound,
                _smart.LastError ?? "电脑管家互联后端不可用");
        }
    }

    private async Task RunAsync(Func<SmartShareGateway, Task> action, string success)
    {
        IsBusy = true;
        try
        {
            await OpenSmartShareAsync().ConfigureAwait(true);
            await action(_smart.Gateway!).ConfigureAwait(true);
            StatusMessage = success;
            OnPropertyChanged(nameof(IsSmartShareReady));
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException or ArgumentException)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RunOnSelectedAsync(Func<SmartShareGateway, Task> action, string success)
    {
        if (SelectedDevice is null)
        {
            StatusMessage = "先选择一台设备";
            return;
        }

        await RunAsync(action, success).ConfigureAwait(true);
    }

    private async Task RunEarphoneAsync(Func<SmartShareGateway, Task> action, string success)
    {
        if (!HasEarphone)
        {
            StatusMessage = "先选择一只耳机";
            return;
        }

        await RunAsync(action, success).ConfigureAwait(true);
        await RefreshAsync().ConfigureAwait(true);
    }

    private Task StartPadShareAsync()
        => RunOnSelectedAsync(
            g => g.StartPadShareAsync(SelectedDevice!.IdHash),
            "已请求键鼠共享");

    private Task ExitPadShareAsync()
        => RunOnSelectedAsync(
            g => g.ExitPadShareAsync(SelectedDevice!.IdHash),
            "已退出键鼠共享");

    private Task ConfirmPadMouseAsync()
        => RunOnSelectedAsync(
            g => g.ConfirmPadShareMouseAsync(SelectedDevice!.IdHash),
            "已确认键鼠共享");

    private async Task RefreshMiracastAsync()
    {
        await OpenSmartShareAsync().ConfigureAwait(true);
        await RefreshMiracastInternalAsync(_smart.Gateway!).ConfigureAwait(true);
        StatusMessage = MiracastWindows.Count == 0 ? "没有可投屏窗口" : $"已加载 {MiracastWindows.Count} 个窗口";
    }

    private Task StartMiracastAsync()
        => RunOnSelectedAsync(
            g => g.StartMiracastAsync(
                SelectedDevice!.IdHash,
                (MiracastProjectionMode)MiracastMode,
                SelectedMiracastWindow?.Hwnd),
            "已开始投屏");

    private Task SwitchMiracastAsync()
        => RunAsync(
            g => g.SwitchMiracastModeAsync((MiracastProjectionMode)MiracastMode, SelectedMiracastWindow?.Hwnd),
            "投屏模式已切换");

    private Task SubmitVerifyCodeAsync()
    {
        if (string.IsNullOrWhiteSpace(MiracastVerifyCode))
        {
            StatusMessage = "先输入验证码";
            return Task.CompletedTask;
        }

        return RunAsync(g => g.InputMiracastVerifyCodeAsync(MiracastVerifyCode), "验证码已提交");
    }

    private Task SelectCameraAsync()
    {
        var camera = SelectedCamera;
        if (camera is null)
        {
            return Task.CompletedTask;
        }

        return RunAsync(
            g => g.SelectCombinedCameraAsync(camera.CameraId, camera.Facing, selected: true, reset: false),
            $"已选择相机：{camera.DisplayName}");
    }

    private Task ResetCameraAsync()
        => RunAsync(g => ResetAllCamerasAsync(_smart.Gateway!), "已重置相机选择");

    private static async Task ResetAllCamerasAsync(SmartShareGateway gateway)
    {
        var cameras = await gateway.GetCamerasAsync().ConfigureAwait(false);
        foreach (var camera in cameras)
        {
            await gateway.SelectCombinedCameraAsync(camera.CameraId, camera.Facing, selected: false, reset: true).ConfigureAwait(false);
        }
    }

    private Task RefreshCamerasAsync()
        => RunAsync(async g =>
        {
            await RefreshCamerasInternalAsync(g).ConfigureAwait(true);
        }, "相机列表已刷新");

    private Task SetNoiseModeAsync(EarphoneNoiseMode mode)
        => RunAsync(g => g.SetEarphoneNoiseModeAsync(SelectedLocalId, mode), "耳机模式已切换");

    private async Task SetEarphoneAutoConnectAsync(bool enabled)
    {
        if (SelectedLocalId <= 0)
        {
            return;
        }

        await RunAsync(g => g.SetEarphoneAutoConnectEnabledAsync(SelectedLocalId, enabled), enabled ? "已开启耳机自动连接" : "已关闭耳机自动连接")
            .ConfigureAwait(true);
    }

    private async Task LoadSelectedEarphoneAsync()
    {
        var device = SelectedDevice;
        if (device?.Kind != SmartShareDeviceKind.Earphone || device.LocalId <= 0)
        {
            EarphoneBatteryText = string.Empty;
            return;
        }

        EarphoneBatteryText = $"左 {device.LeftBatteryPercent}% · 右 {device.RightBatteryPercent}% · 仓 {device.BoxBatteryPercent}%";
        _earphoneNoiseMode = (int)device.NoiseMode;
        OnPropertyChanged(nameof(EarphoneNoiseMode));

        var gateway = _smart.Gateway;
        if (gateway is null)
        {
            return;
        }

        try
        {
            _earphoneAutoConnectOn = await gateway.GetEarphoneAutoConnectEnabledAsync(device.LocalId).ConfigureAwait(true);
            OnPropertyChanged(nameof(EarphoneAutoConnectOn));
        }
        catch (InterconnectException)
        {
            // 设备不支持自动连接：保持关闭
        }
    }

    /// <summary>
    /// 请求热点共享：HC 优先（<c>requestHotspot{deviceId}</c>）；
    /// 电脑管家 <c>netcollab.connect</c> 仅作补充。
    /// </summary>
    private async Task RequestHotspotAsync()
    {
        var hcDevice = _hcSelected;
        var client = _hc.Client;
        if (client is not null && hcDevice is not null)
        {
            try
            {
                var receipt = await client.RequestHotspotAsync(hcDevice.Id).ConfigureAwait(true);
                if (receipt is null)
                {
                    AppLog.Warn("HC requestHotspot 未实现，改用电脑管家补充");
                }
                else if (receipt.Accepted)
                {
                    StatusMessage = "已请求热点共享（HC）";
                    return;
                }
            }
            catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
            {
                AppLog.Warn($"HC 热点请求失败，改用电脑管家补充：{ex.Message}");
            }
        }

        var device = SelectedDevice;
        if (device is null)
        {
            StatusMessage = "先选择一台设备";
            return;
        }

        await RunAsync(
            g => g.ConnectNetCollabAsync(device.IdHash, phoneAutoConn: 0, mode: null),
            "已请求热点共享").ConfigureAwait(true);
    }

    /// <summary>
    /// 断开热点共享：HC 优先（<c>disconnectHotspot{deviceId}</c>）；
    /// 电脑管家 <c>netcollab.disconnect</c> 仅作补充。
    /// </summary>
    private async Task DisconnectHotspotAsync()
    {
        var hcDevice = _hcSelected;
        var client = _hc.Client;
        if (client is not null && hcDevice is not null)
        {
            try
            {
                var receipt = await client.DisconnectHotspotAsync(hcDevice.Id).ConfigureAwait(true);
                if (receipt is { Accepted: true })
                {
                    StatusMessage = "已断开热点共享（HC）";
                    return;
                }
            }
            catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
            {
                AppLog.Warn($"HC 热点断开失败，改用电脑管家补充：{ex.Message}");
            }
        }

        var device = SelectedDevice;
        if (device is null)
        {
            StatusMessage = "先选择一台设备";
            return;
        }

        await RunAsync(
            g => g.DisconnectNetCollabAsync(device.IdHash),
            "已断开热点").ConfigureAwait(true);
    }

    private static string KindText(SmartShareDeviceKind kind) => kind switch
    {
        SmartShareDeviceKind.Phone => "手机",
        SmartShareDeviceKind.Pad => "平板",
        SmartShareDeviceKind.Car => "车机",
        SmartShareDeviceKind.Tv => "电视",
        SmartShareDeviceKind.Earphone => "耳机",
        SmartShareDeviceKind.Camera => "相机",
        _ => "设备",
    };

    private void ShowError(Exception ex) => StatusMessage = ex.Message;
}

/// <summary>跨设备剪贴板事件条目（只用于界面回显，不参与业务）。</summary>
public sealed record ClipboardEventItem(DateTime Time, string Method, string Detail)
{
    public string TimeText => Time.ToString("HH:mm:ss");

    public string DisplayText => Method.Replace("smartshare.relayBox.event.", string.Empty, StringComparison.Ordinal);

    public string DetailText => Detail.Length > 300 ? Detail[..300] + "…" : Detail;
}

/// <summary>
/// 跨设备剪贴板条目（界面用）。只是 <see cref="ClipboardItem"/> 的展示包装，
/// 文案规则统一在契约层（<see cref="ClipboardItem.PreviewText"/>/<see cref="ClipboardItem.MetaText"/>）。
/// </summary>
public sealed record ClipboardItemViewModel(ClipboardItem Item)
{
    public int SeqId => Item.SeqId;

    public string DeviceId => Item.DeviceId;

    public ClipboardItemSource Source => Item.Source;

    public string Title => Item.PreviewText;

    public string MetaText => Item.MetaText;
}
