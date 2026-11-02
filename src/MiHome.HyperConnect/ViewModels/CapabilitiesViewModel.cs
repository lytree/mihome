using System.Collections.ObjectModel;
using System.Windows.Input;
using MiHome.HyperConnect.Mvvm;
using MiHome.HyperConnect.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.SmartShare;

namespace MiHome.HyperConnect.ViewModels;

/// <summary>
/// 「互联能力」页：把电脑管家独有的互联能力（平板协同 / 投屏接收 / 耳机 / 通话协作 /
/// 分布式相机 / NFC / 剪贴板同步 / 接续 / 远程文件管理）用 WinUI3 原生控件呈现。
/// <para>
/// 所有操作都走 <see cref="SmartShareGateway"/>（Thrift over 命名管道），未安装电脑管家时
/// 自动回退进程内 Mock；热点的「请求/断开」走小米互联服务的 JSON-RPC。
/// </para>
/// </summary>
public sealed class CapabilitiesViewModel : ObservableObject
{
    private readonly InterconnectSession _session = AppServices.Session;
    private readonly SmartShareSession _smart = AppServices.SmartShare;
    private readonly SettingsService _settings = AppServices.Settings;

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
    private bool _useSmartShareMock;

    private bool _clipboardSyncOn;
    private bool _handoffOn;
    private bool _remoteFileOn;
    private bool _showNotificationOn;
    private bool _earphoneAutoConnectOn;
    private bool _telephoneSilenceOn;

    private int _earphoneNoiseMode;
    private int _padSharePosition = 1;
    private int _padCooperationMode = 1;
    private int _miracastMode;
    private string _miracastVerifyCode = string.Empty;

    private string _section = "extension";
    private bool _keyboardMouseFeatureOn;
    private string _displaySettingsText = "未获取显示信息";
    private int _selectedResolutionIndex = -1;
    private int _selectedScaleIndex = -1;

    public CapabilitiesViewModel()
    {
        Devices = [];
        MiracastWindows = [];
        Cameras = [];
        ClipboardEvents = [];
        ClipboardItems = [];
        DisplayResolutions = [];
        DisplayScaleOptions = [];
        _useSmartShareMock = _settings.UseSmartShareMock;
        _smart.TypedEventReceived += OnSmartShareEvent;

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
        SavePadPositionCommand = TrackAsync(SavePadPositionAsync, () => IsSmartShareReady, ShowError);
        StartPadCooperationCommand = TrackAsync(StartPadCooperationAsync, () => CanUseDevice, ShowError);
        StopPadCooperationCommand = TrackAsync(StopPadCooperationAsync, () => CanUseDevice, ShowError);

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
        ApplyResolutionCommand = TrackAsync(ApplyResolutionAsync, () => SelectedResolutionIndex >= 0, ShowError);
        ApplyScaleCommand = TrackAsync(ApplyScaleAsync, () => SelectedScaleIndex >= 0, ShowError);
        RequestHotspotCommand = TrackAsync(RequestHotspotAsync, () => CanUseDevice, ShowError);
        DisconnectHotspotCommand = TrackAsync(DisconnectHotspotAsync, () => !IsBusy, ShowError);
        OpenDisplaySettingsCommand = TrackAsync(OpenDisplaySettingsAsync, null, ShowError);
    }

    public ObservableCollection<SmartShareDevice> Devices { get; }

    public ObservableCollection<MiracastWindowInfo> MiracastWindows { get; }

    public ObservableCollection<CameraCooperationCamera> Cameras { get; }

    /// <summary>跨设备剪贴板事件流（<c>smartshare.relayBox.event.clipboardSync.*</c>）。</summary>
    public ObservableCollection<ClipboardEventItem> ClipboardEvents { get; }

    /// <summary>跨设备剪贴板条目（<c>clipboardSync.thumbnailDataList</c> 推送的 <c>list[]</c>）。</summary>
    public ObservableCollection<ClipboardItemViewModel> ClipboardItems { get; }

    /// <summary>宿主下发的可选分辨率（<c>system.display.getSettings</c> 的 <c>resolutions[]</code>）。</summary>
    public ObservableCollection<DisplayResolution> DisplayResolutions { get; }

    /// <summary>宿主下发的缩放档位（<c>scaleOptions[]</code>，单位 %）。</summary>
    public ObservableCollection<int> DisplayScaleOptions { get; }

    public int SelectedResolutionIndex
    {
        get => _selectedResolutionIndex;
        set
        {
            if (SetProperty(ref _selectedResolutionIndex, value))
            {
                OnPropertyChanged(nameof(CanApplyResolution));
            }
        }
    }

    public int SelectedScaleIndex
    {
        get => _selectedScaleIndex;
        set
        {
            if (SetProperty(ref _selectedScaleIndex, value))
            {
                OnPropertyChanged(nameof(CanApplyScale));
            }
        }
    }

    public bool CanApplyResolution => SelectedResolutionIndex >= 0;

    public bool CanApplyScale => SelectedScaleIndex >= 0;

    public string DisplaySettingsText
    {
        get => _displaySettingsText;
        private set => SetProperty(ref _displaySettingsText, value);
    }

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

    /// <summary>当前功能分区：extension（屏幕扩展）/ keyboard（键鼠共享）/ clipboard（跨设备剪贴板）。</summary>
    public string Section => _section;

    public string SectionTitle => _section switch
    {
        "keyboard" => "键鼠共享",
        "clipboard" => "跨设备剪贴板",
        _ => "屏幕扩展",
    };

    public string SectionDescription => _section switch
    {
        "keyboard" => "用电脑的键盘和鼠标操作平板：平板协同开始后，在平板上确认接管即可。",
        "clipboard" => "在电脑与手机 / 平板之间同步剪贴板内容，开关与事件状态来自电脑管家。",
        _ => "把平板当作电脑的第二块屏幕，支持选择扩展位置与协同模式。",
    };

    public bool ShowDevicePicker => _section != "clipboard";

    public bool ShowExtensionSection => _section == "extension";

    public bool ShowKeyboardSection => _section == "keyboard";

    public bool ShowClipboardSection => _section == "clipboard";

    /// <summary>页面导航参数切换功能分区（同一页面内切换时不需要重新走 Frame）。</summary>
    public void SetSection(string section)
    {
        var normalized = section switch
        {
            "keyboard" => "keyboard",
            "clipboard" => "clipboard",
            _ => "extension",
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
        OnPropertyChanged(nameof(ShowExtensionSection));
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

    public string ScanSmartShareText => $"数据来源：{(_smart.Mode == SmartShareMode.Mock ? "电脑管家 Mock" : "小米电脑管家")}";

    public bool IsSmartShareReady => _smart.IsReady;

    public bool UseSmartShareMock
    {
        get => _useSmartShareMock;
        set
        {
            if (!SetProperty(ref _useSmartShareMock, value))
            {
                return;
            }

            _ = SwitchSourceAsync(value);
        }
    }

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

    /// <summary>
    /// 扩展屏位置，取值对齐电脑管家 <c>PadExtendPosition</c>（A 级）：
    /// 0 上方 / 1 下方 / 2 左上 / 3 左侧 / 4 左下 / 5 右上 / 6 右侧 / 7 右下。
    /// </summary>
    public int PadSharePosition
    {
        get => _padSharePosition;
        set => SetProperty(ref _padSharePosition, value);
    }

    /// <summary>平板协同模式：0 镜像 / 1 扩展 / 2 单屏（<see cref="PadCooperationMode"/>）。</summary>
    public int PadCooperationMode
    {
        get => _padCooperationMode;
        set => SetProperty(ref _padCooperationMode, value);
    }

    // ---------------------------------------------------------------- 屏幕扩展 / 键鼠 / 剪贴板设置（本地持久化）

    /// <summary>扩展屏控制栏位置：0 隐藏 / 1 平板上左侧 / 2 平板上右侧。</summary>
    public int ExtensionControlBarPosition
    {
        get => _settings.ExtensionControlBarPosition;
        set
        {
            if (value == _settings.ExtensionControlBarPosition)
            {
                return;
            }

            _settings.ExtensionControlBarPosition = value;
            OnPropertyChanged();
        }
    }

    /// <summary>扩展屏音频输出：0 平板 / 1 电脑。</summary>
    public int ExtensionAudioOutput
    {
        get => _settings.ExtensionAudioOutput;
        set
        {
            if (value == _settings.ExtensionAudioOutput)
            {
                return;
            }

            _settings.ExtensionAudioOutput = value;
            OnPropertyChanged();
        }
    }

    public bool ExtensionBarHidden
    {
        get => ExtensionControlBarPosition == 0;
        set
        {
            if (value)
            {
                SetExtensionBar(0);
            }
        }
    }

    public bool ExtensionBarLeft
    {
        get => ExtensionControlBarPosition == 1;
        set
        {
            if (value)
            {
                SetExtensionBar(1);
            }
        }
    }

    public bool ExtensionBarRight
    {
        get => ExtensionControlBarPosition == 2;
        set
        {
            if (value)
            {
                SetExtensionBar(2);
            }
        }
    }

    private void SetExtensionBar(int position)
    {
        _settings.ExtensionControlBarPosition = position;
        OnPropertyChanged(nameof(ExtensionControlBarPosition));
        OnPropertyChanged(nameof(ExtensionBarHidden));
        OnPropertyChanged(nameof(ExtensionBarLeft));
        OnPropertyChanged(nameof(ExtensionBarRight));
    }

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

    public ICommand OpenDisplaySettingsCommand { get; }

    /// <summary>
    /// 打开显示设置：优先让电脑管家宿主打开（<c>system.openDisplaySettings</c>，A 级），
    /// 宿主不可用/未实现时回退到系统 <c>ms-settings:display</code>。
    /// </summary>
    private async Task OpenDisplaySettingsAsync()
    {
        var gateway = _smart.Gateway;
        if (gateway is not null)
        {
            try
            {
                await gateway.OpenDisplaySettingsAsync().ConfigureAwait(true);
                StatusMessage = "已请求电脑管家打开显示设置";
                return;
            }
            catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
            {
                // 宿主未实现（-32601）或管道不可用：回退系统设置
            }
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:display")
            {
                UseShellExecute = true,
            });
            StatusMessage = "已打开 Windows 显示设置";
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            StatusMessage = ex.Message;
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

    /// <summary>键鼠共享总开关（<c>interconnect.setFeatureSetting</c> 的 <c>keyboardMouseShareEnabled</c>）。</summary>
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
        get => _clipboardSyncOn;
        set
        {
            if (!SetProperty(ref _clipboardSyncOn, value) || !IsSmartShareReady)
            {
                return;
            }

            _ = RunAsync(g => g.SetClipboardSyncSwitchAsync(value), value ? "已开启跨设备剪贴板" : "已关闭跨设备剪贴板");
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

    public ICommand SavePadPositionCommand { get; }

    public ICommand StartPadCooperationCommand { get; }

    public ICommand StopPadCooperationCommand { get; }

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

    public ICommand ApplyResolutionCommand { get; }

    public ICommand ApplyScaleCommand { get; }

    public ICommand RequestHotspotCommand { get; }

    public ICommand DisconnectHotspotCommand { get; }

    /// <summary>页面卸载时解绑电脑管家事件回调，避免页面重建后重复订阅。</summary>
    public void Detach() => _smart.TypedEventReceived -= OnSmartShareEvent;

    private async Task SetKeyboardMouseFeatureAsync(bool enabled)
    {
        var client = _session.Client;
        if (client is null)
        {
            StatusMessage = "尚未连接互联服务";
            return;
        }

        try
        {
            await client.SetFeatureSettingAsync("keyboardMouseShareEnabled", enabled).ConfigureAwait(true);
            StatusMessage = enabled ? "已开启键鼠共享" : "已关闭键鼠共享";
        }
        catch (InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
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

            // 宿主侧开关变化回写界面：直接改字段，避免 setter 里再次下发 setSwitch
            if (clipboard.Is(SmartShareEventFamily.RelayBox, SmartShareEventNames.ClipboardSwitchChanged)
                && clipboard.Enabled is { } enabled
                && _clipboardSyncOn != enabled)
            {
                _clipboardSyncOn = enabled;
                OnPropertyChanged(nameof(ClipboardSyncOn));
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

    /// <summary>读取宿主显示规格（B 级：宿主未实现时静默跳过）。</summary>
    private async Task RefreshDisplayAsync(SmartShareGateway gateway)
    {
        try
        {
            var settings = await gateway.GetDisplaySettingsAsync().ConfigureAwait(true);

            DisplayResolutions.Clear();
            foreach (var resolution in settings.Resolutions)
            {
                DisplayResolutions.Add(resolution);
            }

            DisplayScaleOptions.Clear();
            foreach (var option in settings.ScaleOptions)
            {
                DisplayScaleOptions.Add(option);
            }

            SelectedResolutionIndex = settings.Current is { } current
                ? DisplayResolutions.ToList().FindIndex(r => r.Width == current.Width && r.Height == current.Height)
                : DisplayResolutions.Count > 0 ? 0 : -1;

            SelectedScaleIndex = settings.ScalePercent is { } scale
                ? DisplayScaleOptions.ToList().IndexOf(scale)
                : DisplayScaleOptions.Count > 0 ? 0 : -1;

            DisplaySettingsText = currentText(settings);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            DisplaySettingsText = "宿主未提供显示信息";
        }

        static string currentText(DisplaySettings settings)
        {
            if (settings.Current is null && !settings.HasResolutions)
            {
                return "宿主未返回显示信息";
            }

            var resolution = settings.Current?.DisplayText ?? "未知分辨率";
            var scale = settings.ScalePercent is { } percent ? $"{percent}%" : "未知缩放";
            return $"当前 {resolution} · 缩放 {scale}";
        }
    }

    /// <summary>应用选中的分辨率（<c>system.display.setResolution</code>）。</summary>
    private async Task ApplyResolutionAsync()
    {
        if (SelectedResolutionIndex < 0 || SelectedResolutionIndex >= DisplayResolutions.Count)
        {
            StatusMessage = "先选择一档分辨率";
            return;
        }

        var target = DisplayResolutions[SelectedResolutionIndex];
        await RunAsync(
            g => g.SetDisplayResolutionAsync(target.Width, target.Height, target.Frequency),
            $"已切换分辨率 {target.DisplayText}").ConfigureAwait(true);
    }

    /// <summary>应用选中的缩放档位（<c>system.display.setScale</code>）。</summary>
    private async Task ApplyScaleAsync()
    {
        if (SelectedScaleIndex < 0 || SelectedScaleIndex >= DisplayScaleOptions.Count)
        {
            StatusMessage = "先选择一档缩放";
            return;
        }

        var target = DisplayScaleOptions[SelectedScaleIndex];
        await RunAsync(g => g.SetDisplayScaleAsync(target), $"已切换缩放 {target}%").ConfigureAwait(true);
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
        await _smart.InitializeAsync().ConfigureAwait(true);

        SmartShareStatusText = _smart.StatusText;
        OnPropertyChanged(nameof(IsSmartShareReady));
        OnPropertyChanged(nameof(ScanSmartShareText));
        OnPropertyChanged(nameof(CanUseDevice));

        var gateway = _smart.Gateway;
        if (gateway is null)
        {
            StatusMessage = _smart.LastError ?? "电脑管家互联后端不可用";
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

            _padSharePosition = await gateway.GetPadShareMonitorPositionAsync().ConfigureAwait(true);
            OnPropertyChanged(nameof(PadSharePosition));
            await RefreshPadShareStateAsync(gateway).ConfigureAwait(true);

            _clipboardSyncOn = await gateway.GetClipboardSyncSwitchAsync().ConfigureAwait(true);
            _handoffOn = await gateway.GetHandoffSwitchAsync().ConfigureAwait(true);
            _remoteFileOn = await gateway.GetRemoteFileManagementAsync().ConfigureAwait(true);
            _showNotificationOn = await gateway.GetShowNotificationAsync().ConfigureAwait(true);
            OnPropertyChanged(nameof(ClipboardSyncOn));
            OnPropertyChanged(nameof(HandoffOn));
            OnPropertyChanged(nameof(RemoteFileOn));
            OnPropertyChanged(nameof(ShowNotificationOn));

            await RefreshClipboardSettingsAsync(gateway).ConfigureAwait(true);
            await RefreshDisplayAsync(gateway).ConfigureAwait(true);

            var client = _session.Client;
            if (client is not null)
            {
                var features = await client.GetFeatureSettingsAsync().ConfigureAwait(true);
                if (features is not null)
                {
                    _keyboardMouseFeatureOn = features.KeyboardMouseShareEnabled;
                    OnPropertyChanged(nameof(KeyboardMouseFeatureOn));
                }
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

    private async Task RefreshHotspotAsync()
    {
        var client = _session.Client;
        if (client is null)
        {
            HotspotText = "互联服务未连接";
            return;
        }

        try
        {
            var eligibility = await client.GetHotspotAutoConnectEligibilityAsync().ConfigureAwait(true);
            var network = await client.GetNetworkStatusAsync().ConfigureAwait(true);
            HotspotText = $"热点自动共享：{(eligibility?.AutoShareEnabled == true ? "可用" : "不可用")} · "
                + $"手机蜂窝：{(eligibility?.PhoneOnCellular == true ? "是" : "否")} · "
                + $"当前网络：{network?.NetworkType ?? "未知"}";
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
            "已请求平板协同（扩展屏）");

    private Task ExitPadShareAsync()
        => RunOnSelectedAsync(
            g => g.ExitPadShareAsync(SelectedDevice!.IdHash),
            "已退出平板协同");

    private Task ConfirmPadMouseAsync()
        => RunOnSelectedAsync(
            g => g.ConfirmPadShareMouseAsync(SelectedDevice!.IdHash),
            "已确认键鼠共享");

    private Task SavePadPositionAsync()
        => RunAsync(g => g.SetPadShareMonitorPositionAsync(PadSharePosition), "扩展屏位置已保存");

    private Task StartPadCooperationAsync()
        => RunOnSelectedAsync(
            g => g.StartPadCooperationAsync(SelectedDevice!.IdHash, (PadCooperationMode)PadCooperationMode),
            "已请求投屏到平板");

    private Task StopPadCooperationAsync()
        => RunOnSelectedAsync(
            g => g.StopPadCooperationAsync(SelectedDevice!.IdHash),
            "已停止平板投屏");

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

    private async Task RequestHotspotAsync()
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
            var result = await client.RequestHotspotAsync(device.IdHash).ConfigureAwait(true);
            StatusMessage = result is { Accepted: true } ? "已请求热点共享" : $"请求失败：{result?.Reason}";
        }
        catch (InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DisconnectHotspotAsync()
    {
        var client = _session.Client;
        if (client is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await client.DisconnectHotspotAsync().ConfigureAwait(true);
            StatusMessage = result is { Accepted: true } ? "已断开热点" : $"断开失败：{result?.Reason}";
        }
        catch (InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SwitchSourceAsync(bool useMock)
    {
        IsBusy = true;
        try
        {
            await _smart.SwitchSourceAsync(useMock).ConfigureAwait(true);
            await RefreshAsync().ConfigureAwait(true);
            StatusMessage = useMock ? "已切换到电脑管家 Mock" : "已切换到真实电脑管家";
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
