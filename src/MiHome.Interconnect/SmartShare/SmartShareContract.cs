using System.Text.Json;
using System.Text.Json.Nodes;

namespace MiHome.Interconnect.SmartShare;

/// <summary>
/// Thrift 层常量（<c>Mi.Pc.Thrift</c> IDL 还原）。证据：
/// <c>docs/xiaomipcmanager/03-smartshare-rpc.md</c> §3.2（A 级反编译）。
/// </summary>
public static class ThriftContract
{
    /// <summary>业务投递方法：<c>InvokeJson(method: string, requestJson: string) -&gt; string</c>。</summary>
    public const string InvokeJson = "InvokeJson";

    /// <summary><c>UiBusiness</c> 的第二个方法；参数 <c>(clientId, endpoint, subscriptionsJson)</c>。</summary>
    public const string RegisterClientCallback = "RegisterClientCallback";

    public const string UnregisterClientCallback = "UnregisterClientCallback";

    /// <summary>调用 <c>MiSmartShareHost.exe</c> 时 <c>InvokeJson</c> 的第一个参数固定为字面量 <c>"Invoke"</c>。</summary>
    public const string BusinessInvokeMethod = "Invoke";

    /// <summary>反向回调服务的唯一方法（双向管道上由宿主调用）。</summary>
    public const string OnJsonEvent = "OnJsonEvent";

    /// <summary><c>UiService</c>（<c>mi_pc_ui_service_thrift</c>）的唯一方法，无参无返回。</summary>
    public const string LaunchHosts = "LaunchHosts";

    /// <summary>CLI 命令服务的 Thrift 方法（M5/CLI 阶段使用，这里只登记名字）。</summary>
    public const string ClientCommandExecute = "Execute";
}

/// <summary>
/// 电脑管家互联协议常量。证据：
/// <c>docs/xiaomipcmanager/03-smartshare-rpc.md</c> §3.1/§3.4/§3.9（A 级）；
/// 管道存在性经 2026-11-01 P-1 探针实测（<c>_re/XiaomiPCManager/07-data/p1-thrift-probe.md</c>）。
/// </summary>
public static class SmartShareProtocol
{
    /// <summary>互联业务宿主管道（硬编码常量，无用户名隔离）。</summary>
    public const string HostPipeName = "xpm2_mi_smart_share_host_thrift_v1";

    /// <summary>账号等业务宿主管道（<c>XiaomiHost.exe</c>，同一套 Thrift IDL）。</summary>
    public const string BusinessPipeName = "mi_pc_business_thrift";

    /// <summary>宿主拉起服务管道（<c>XiaomiService.exe</c>）。</summary>
    public const string UiServicePipeName = "mi_pc_ui_service_thrift";

    /// <summary>CLI 命令管道（主程序当服务端，<c>xpmcli.exe</c> 连入）。</summary>
    public const string ClientCommandPipeName = "xpm2_client_command_thrift_v1";

    /// <summary>互联事件回调管道名前缀：<c>xpm2_mi_smart_share_callback_thrift_pcm2_{pid}_{nonce}</c>。</summary>
    public const string CallbackPipePrefix = "xpm2_mi_smart_share_callback_thrift_pcm2";

    /// <summary>业务事件回调管道名前缀（带 <c>callbackToken</c> 校验）：<c>mi_pc_ui_business_callback_thrift_{pid}_{nonce}</c>。</summary>
    public const string BusinessCallbackPipePrefix = "mi_pc_ui_business_callback_thrift";

    /// <summary>回调管道实例数（原生侧 16）。</summary>
    public const int CallbackServerInstances = 16;

    /// <summary>单条 Thrift 消息上限 4 MiB。</summary>
    public const int MaxMessageSize = 4 * 1024 * 1024;

    /// <summary>Thrift 结构体递归上限。</summary>
    public const int RecursionLimit = 64;

    /// <summary>管道传输缓冲 16 KB（<c>TBufferedTransport</c>）。</summary>
    public const int TransportBufferSize = 16 * 1024;

    /// <summary>客户端标识前缀：<c>XiaomiPCManager2-{pid}</c>。</summary>
    public const string ClientIdPrefix = "XiaomiPCManager2";

    /// <summary>超时与重试参数（<c>SmartShareService</code> 的常量）。</summary>
    public static class Timeouts
    {
        /// <summary>单次 RPC 超时 10 s（<c>DefaultRpcTimeout</c>）。</summary>
        public const int DefaultRpc = 10_000;

        /// <summary><c>smartshare.system.disableMiContRuntime</c> 专用 35 s。</summary>
        public const int DisableMiContRuntime = 35_000;

        /// <summary>管道连接超时 30 s（传输层）。</summary>
        public const int Connect = 30_000;

        /// <summary>
        /// 探活用的管道连接超时 3 s：宿主没运行时 <see cref="Connect"/> 会把「连接未就绪」的诊断
        /// 拖成 30 s，探活阶段用这个更短的上限，保证降级提示在数秒内出现。
        /// </summary>
        public const int ProbeConnect = 3_000;

        /// <summary>UiService 超时 3 s（帧上限 64 KB）。</summary>
        public const int UiService = 3_000;

        /// <summary>连接失败后退避 30 s。</summary>
        public const int ConnectionFailureBackoff = 30_000;

        /// <summary>连接就绪探测间隔 500 ms（<c>smartshare.debug.ping</c> 轮询）。</summary>
        public const int ProbeInterval = 500;

        /// <summary>回调注册重试间隔（原生侧为秒级）。</summary>
        public const int CallbackRegistrationRetryDelay = 1_000;
    }

    /// <summary>连接池参数（<c>RpcConnectionPool</c>）。</summary>
    public const int DefaultPoolSize = 4;

    public const int MaxPoolSize = 16;

    /// <summary>回调注册最多尝试次数（原生侧 3 次后抛 <c>SmartShare callback registration failed after retrying.</c>）。</summary>
    public const int CallbackRegistrationAttempts = 3;

    /// <summary>方法级超时：只有 <c>disableMiContRuntime</c> 例外。</summary>
    public static int TimeoutOf(string rpcMethod)
        => rpcMethod == SmartShareMethods.DisableMiContRuntime
            ? Timeouts.DisableMiContRuntime
            : Timeouts.DefaultRpc;

    public static string GetCallbackPipeName(int processId, string nonce)
        => $"{CallbackPipePrefix}_{processId}_{nonce}";

    public static string GetBusinessCallbackPipeName(int processId, string nonce)
        => $"{BusinessCallbackPipePrefix}_{processId}_{nonce}";

    /// <summary>客户端标识：<c>XiaomiPCManager2-{pid}</c>。</summary>
    public static string GetClientId(int processId) => $"{ClientIdPrefix}-{processId}";

    /// <summary>
    /// 生成回调管道 nonce：对齐原生的 <c>RandomNumberGenerator.GetHexString(16)</c>。
    /// 注意该 API 的参数是**字符数**，因此实际得到 16 位十六进制（8 字节熵）；
    /// 03 文档里写的「32 hex」是反编译时的推测，实现以 API 语义为准。
    /// </summary>
    public static string CreateNonce()
        => System.Security.Cryptography.RandomNumberGenerator.GetHexString(16);
}

/// <summary>
/// <c>smartshare.*</c> 方法名（按域分组，只收录本客户端实际会调用的核心域）。
/// 完整 273 个宿主侧方法清单见 <c>_re/XiaomiPCManager/07-data/pcmanager-smartshare-methods-clean.txt</code>；
/// 未登记的方法可直接用字符串调用（<c>InvokeRawAsync</c>）。
/// </summary>
public static class SmartShareMethods
{
    // deviceCenter / connection / devicepin
    public const string GetDeviceList = "smartshare.deviceCenter.getDeviceList";
    public const string ConnectionGetDeviceList = "smartshare.connection.getDeviceList";
    public const string SwitchDeviceList = "smartshare.connection.switchDeviceList";
    public const string SwitchDeviceInfo = "smartshare.connection.switchDeviceInfo";
    public const string ConnectDevice = "smartshare.connection.connectDevice";
    public const string DisconnectDevice = "smartshare.connection.disconnectDevice";
    public const string CancelConnect = "smartshare.connection.cancelConnect";
    public const string SetDevicePinned = "smartshare.devicepin.setDevicePinned";
    public const string GetPinnedDevices = "smartshare.devicepin.getPinnedDevices";
    public const string ClearLocalPinnedDevices = "smartshare.devicepin.clearLocalPinnedDevices";
    public const string GetDeviceBatteryLevel = "smartshare.deviceInfo.getDeviceBatteryLevel";

    /// <summary>响铃：宿主侧该名与两条其它方法在字符串表里粘连（见 03 文档 §3.5.1），客户端调用点用的是此名。</summary>
    public const string StartRingingDevice = "smartshare.deviceRing.startRingingDevice";

    public const string StopRingingDevice = "smartshare.deviceRing.stopRingingDevice";

    // midrop（文件互传）
    public const string CreateSendTask = "smartshare.midrop.createSendTask";
    public const string CreateSendTaskFromMenu = "smartshare.midrop.createSendTaskFromMenu";
    public const string ReceiveTask = "smartshare.midrop.receiveTask";
    public const string RejectTask = "smartshare.midrop.rejectTask";
    public const string CancelTask = "smartshare.midrop.cancelTask";
    public const string CancelAllTasks = "smartshare.midrop.cancelAllTaskOfAllDevice";
    public const string TaskStatusGet = "smartshare.midrop.task.status.get";
    public const string TaskProgressGet = "smartshare.midrop.task.progress.get";
    public const string GetCachedDeviceList = "smartshare.midrop.getCachedDeviceList";
    public const string SwitchDeviceDiscoveryStatus = "smartshare.midrop.switchDeviceDiscoveryStatus";
    public const string GetDeviceDiscoveryStatus = "smartshare.midrop.getDeviceDiscoveryStatus";
    public const string IsDeviceSameAccount = "smartshare.midrop.isDeviceSameAccount";
    public const string GetDeviceName = "smartshare.midrop.getDeviceName";
    public const string SetDeviceName = "smartshare.midrop.setDeviceName";
    public const string GetDownloadFolder = "smartshare.midrop.getDownloadFolder";
    public const string SetDownloadFolder = "smartshare.midrop.setDownloadFolder";
    public const string OpenDownloadFolder = "smartshare.midrop.downloadFileExplorer";
    public const string OpenMiracastSettings = "smartshare.midrop.openMiracastExplorer";
    public const string ExecuteLastReceivedFile = "smartshare.midrop.executeFile";

    // desktop（屏幕协同）
    public const string DesktopOpen = "smartshare.desktop.open";
    public const string DesktopClose = "smartshare.desktop.close";
    public const string DesktopIsOpen = "smartshare.desktop.isDeviceScreenShare";
    public const string DesktopSetTrackParameter = "smartshare.desktop.setTrackParameter";
    public const string DesktopGetShortcutKey = "smartshare.desktop.getShortcutKey";
    public const string DesktopClearTaskbar = "smartshare.desktop.clearTaskbar";
    public const string DesktopIsLyraDevice = "smartshare.desktop.isLyraDevice";
    public const string DesktopGetTaskbarSwitch = "smartshare.desktop.getTaskbarSwitch";
    public const string DesktopSetTaskbarSwitch = "smartshare.desktop.setTaskbarSwitch";

    // padshare（平板协同 / 键鼠共享，电脑管家独有）
    public const string PadShareStart = "smartshare.padshare.share.start";
    public const string PadShareExit = "smartshare.padshare.share.exit";
    public const string PadShareIsRunning = "smartshare.padshare.share.isRunning";
    public const string PadShareConfirmMouse = "smartshare.padshare.mouseTrigger.confirmShare";
    public const string PadShareMouseTriggerGetSettings = "smartshare.padshare.mouseTrigger.getSettings";
    public const string PadShareMouseTriggerSetSettings = "smartshare.padshare.mouseTrigger.setSettings";
    public const string PadCoopDropToPad = "smartshare.padshare.coop.dropToPad";
    public const string PadCoopCastExit = "smartshare.padshare.coop.castExit";
    public const string PadCoopGetCurMode = "smartshare.padshare.coop.getCurMode";
    public const string PadCoopSetMonitorPosition = "smartshare.padshare.coop.setMonitorPosition";

    // miracast（投屏接收，电脑管家独有）
    public const string MiracastStart = "smartshare.miracast.start";
    public const string MiracastStop = "smartshare.miracast.stop";
    public const string MiracastCancel = "smartshare.miracast.cancel";
    public const string MiracastSwitchMode = "smartshare.miracast.switchMode";
    public const string MiracastGetWindowList = "smartshare.miracast.getWindowList";
    public const string MiracastInputVerifyCode = "smartshare.miracast.inputVerifyCode";
    public const string MiracastVerifyCodeTimeout = "smartshare.miracast.verifyCodeTimeout";
    public const string MiracastUpdateDriver = "smartshare.miracast.updateDriver";
    public const string MiracastWindowVisibilityChange = "smartshare.miracast.windowVisibilityChange";

    // handoff（应用接续）
    public const string HandoffDownloadApp = "smartshare.handoff.downloadApp";
    public const string HandoffOpenSubMirror = "smartshare.handoff.openSubMirror";
    public const string HandoffGetSwitch = "smartshare.handoff.getSwitch";
    public const string HandoffSetSwitch = "smartshare.handoff.setSwitch";

    // relayBox（剪贴板；开关是 getSwitch/setSwitch，不是 enable）
    public const string ClipboardGetSwitch = "smartshare.relayBox.clipboardSync.getSwitch";
    public const string ClipboardSetSwitch = "smartshare.relayBox.clipboardSync.setSwitch";
    public const string ClipboardStartCopy = "smartshare.relayBox.clipboardSync.startCopy";
    public const string ClipboardStartPaste = "smartshare.relayBox.clipboardSync.startPaste";
    public const string ClipboardCancelPaste = "smartshare.relayBox.clipboardSync.cancelPaste";
    public const string ClipboardShowList = "smartshare.relayBox.clipboardSync.showClipboardList";
    public const string ClipboardDeleteItem = "smartshare.relayBox.clipboardSync.deleteListItem";
    public const string ClipboardOpenRemoteUrl = "smartshare.relayBox.clipboardSync.openRemoteUrl";
    public const string ClipboardSetData = "smartshare.relayBox.clipboardSync.setClipboardData";
    public const string ClipboardStopReceiveFile = "smartshare.relayBox.clipboardSync.stopReceiveFile";
    public const string ClipboardDisableTip = "smartshare.relayBox.clipboardSync.disableTip";
    public const string ClipboardChannelError = "smartshare.relayBox.clipboardSync.channelError";
    public const string ClipboardDataSyncNotify = "smartshare.relayBox.clipboardSync.dataSyncNotify";
    public const string ClipboardConflictToastTip = "smartshare.relayBox.clipboardSync.conflictToastTip";
    public const string ClipboardGetShortcutKey = "smartshare.relayBox.clipboardSync.getShortcutKey";
    public const string ClipboardUpdateShortcutKey = "smartshare.relayBox.clipboardSync.updateShortcutKey";
    public const string ClipboardCheckShortcut = "smartshare.relayBox.clipboardSync.checkShortcut";
    public const string ClipboardGetTrayIconVisible = "smartshare.relayBox.clipboardSync.getTrayIconVisible";
    public const string ClipboardSetTrayIconVisible = "smartshare.relayBox.clipboardSync.setTrayIconVisible";
    public const string ClipboardSyncProgress = "smartshare.relayBox.clipboardSync.syncProgress";
    public const string ClipboardUpdateTransferProgress = "smartshare.relayBox.clipboardSync.updateTransferProgress";
    public const string DisableClipboardMessage = "smartshare.relayBox.disableClipBoardMsg";
    public const string OpenUrl = "smartshare.relayBox.openUrl";
    public const string OpenSmartClipboard = "smartshare.relayBox.openSmartClipBoard";

    // appSetting（远程文件管理 / 通知展示）
    public const string GetRemoteFileManagement = "smartshare.appSetting.getRemoteFileManagement";
    public const string SetRemoteFileManagement = "smartshare.appSetting.setRemoteFileManagement";
    public const string GetShowNotification = "smartshare.appSetting.getShowNotification";
    public const string SetShowNotification = "smartshare.appSetting.setShowNotification";

    // netcollab（网络协同/热点）
    public const string NetCollabConnect = "smartshare.netcollab.connect";
    public const string NetCollabConnectWithMode = "smartshare.netcollab.connectWithMode";
    public const string NetCollabDisconnect = "smartshare.netcollab.disconnect";
    public const string NetCollabGetAutoConnectCar = "smartshare.netcollab.getAutoConnectCar";
    public const string NetCollabSetAutoConnectCar = "smartshare.netcollab.setAutoConnectCar";

    // system / debug / callback / settings
    public const string Ping = "smartshare.debug.ping";
    public const string DisableMiContRuntime = "smartshare.system.disableMiContRuntime";
    public const string SystemDisplayGetSettings = "smartshare.system.display.getSettings";
    public const string SystemDisplaySetResolution = "smartshare.system.display.setResolution";
    public const string SystemDisplaySetScale = "smartshare.system.display.setScale";
    public const string SystemOpenDisplaySettings = "smartshare.system.openDisplaySettings";
    public const string PowerSetBatteryPowerSaveMode = "smartshare.power.setBatteryPowerSaveMode";
    public const string PowerSetPowerSaveMode = "smartshare.power.setPowerSaveMode";
    public const string CallbackRegister = "smartshare.callback.register";
    public const string CallbackUnregister = "smartshare.callback.unregister";
    public const string GetAllFeatureSettings = "smartshare.featureSettings.getAll";
    public const string GetFeatureSetting = "smartshare.featureSettings.getFeature";
    public const string SetFeatureSetting = "smartshare.featureSettings.setFeature";
    public const string CheckUpdateInfo = "smartshare.update.checkUpdateInfo";
    public const string RepairService = "smartshare.serviceChecker.repairService";

    // earphone（耳机，电脑管家独有）
    public const string EarphoneConnect = "smartshare.earphone.devices.connect";
    public const string EarphoneDisconnect = "smartshare.earphone.devices.disconnect";
    public const string EarphoneUnpair = "smartshare.earphone.devices.unpair";
    public const string EarphoneRetry = "smartshare.earphone.devices.retry";
    public const string EarphoneReloadAllPods = "smartshare.earphone.devices.reloadAllPods";
    public const string EarphoneGetSupport = "smartshare.earphone.devices.getSupport";
    public const string EarphoneSetTransparencyMode = "smartshare.earphone.info.setTransMode";
    public const string EarphoneSetNoiseCancellationMode = "smartshare.earphone.info.setReduceNoiseMode";
    public const string EarphoneSetCloseMode = "smartshare.earphone.info.setCloseMode";
    public const string EarphoneIsAutoFlowSupported = "smartshare.earphone.devices.isSupportAutoFlowPod";
    public const string EarphoneIsAutoFlowEnabled = "smartshare.earphone.devices.isEnableAutoFlow";
    public const string EarphoneEnableAutoFlow = "smartshare.earphone.devices.enableAutoFlow";

    // telephoneCooperation（通话协作，电脑管家独有）
    public const string TelephoneInit = "smartshare.telephoneCooperation.init";
    public const string TelephoneUninit = "smartshare.telephoneCooperation.uninit";
    public const string TelephoneAnswer = "smartshare.telephoneCooperation.answer";
    public const string TelephoneReject = "smartshare.telephoneCooperation.reject";
    public const string TelephoneHangup = "smartshare.telephoneCooperation.hangup";
    public const string TelephoneSilence = "smartshare.telephoneCooperation.silence";
    public const string TelephoneReleaseReply = "smartshare.telephoneCooperation.releaseReply";
    public const string TelephoneCallState = "smartshare.telephoneCooperation.callState";
    public const string TelephoneCallInfo = "smartshare.telephoneCooperation.callInfo";

    // nfcShare / cameraCooperation（电脑管家独有）
    public const string NfcReceiveTouchFiles = "smartshare.nfcShare.receiveTouchFiles";
    public const string NfcRejectTouchFiles = "smartshare.nfcShare.rejectTouchFiles";
    public const string CameraGetList = "smartshare.cameraCooperation.getCameraList";
    public const string CameraSelectCombined = "smartshare.cameraCooperation.selectCombinedCamera";

    // shareSearch（扫码添加设备）
    public const string ShareSearchOpen = "smartshare.shareSearch.open";
    public const string ShareSearchInit = "smartshare.shareSearch.init";

    // ------------------------------------------------------------------
    // 2026-11-02 补全：§5.2 缺口清单中属于「互联」的 108 个方法。
    // 证据分级：A 级 = 反编译客户端 / WebView 打包脚本里有调用点；B 级 = 仅有宿主字符串表。
    // 「明确不做」的 update(5) / system(3) / onetrack(3) 与两条上游粘连串不在本段。
    // ------------------------------------------------------------------

    // desktop（屏幕协同增强）
    public const string DesktopCheckConcurrent = "smartshare.desktop.checkConcurrent";
    public const string DesktopCheckShortcut = "smartshare.desktop.checkShortcut";
    public const string DesktopCloseEnterTaskbar = "smartshare.desktop.closeEnterTaskbar";
    public const string DesktopGetCanSupportWlan = "smartshare.desktop.getCanSupportWlan";
    public const string DesktopGetCloseWindowForConnecting = "smartshare.desktop.getCloseWindowForConnecting";
    public const string DesktopGetPeerDeviceModel = "smartshare.desktop.getPeerDeviceModel";
    public const string DesktopGetTitleState = "smartshare.desktop.getTitleState";
    public const string DesktopInit = "smartshare.desktop.init";
    public const string DesktopIsSupportWlan = "smartshare.desktop.isSupportWlan";
    public const string DesktopResetClipboardShortcuts = "smartshare.desktop.resetClipboardShortcuts";
    public const string DesktopResetShortcuts = "smartshare.desktop.resetShortcuts";
    public const string DesktopSetActivelyClose = "smartshare.desktop.setActivelyClose";
    public const string DesktopSetCanSupportSettingPageStatus = "smartshare.desktop.setCanSupportsettingPageStatus";
    public const string DesktopSetCanSupportWlan = "smartshare.desktop.setCanSupportWlan";
    public const string DesktopSetCloseWindowForConnecting = "smartshare.desktop.setCloseWindowForConnecting";
    public const string DesktopSetTitleState = "smartshare.desktop.setTitleState";
    public const string DesktopShowEnterTaskbar = "smartshare.desktop.showEnterTaskbar";
    public const string DesktopUpdateShortcutKey = "smartshare.desktop.updateShortcutKey";

    // padshare（键鼠协同 / 镜像细节）
    public const string PadCoopDeviceChange = "smartshare.padshare.coop.deviceChange";
    public const string PadCoopDisplayChange = "smartshare.padshare.coop.displayChange";
    public const string PadCoopGetAudioSource = "smartshare.padshare.coop.getAudioSource";
    public const string PadCoopGetDockerStatus = "smartshare.padshare.coop.getDockerStatus";
    public const string PadCoopGetPadResolution = "smartshare.padshare.coop.getPadResolution";
    public const string PadCoopScreenLocked = "smartshare.padshare.coop.screenLocked";
    public const string PadCoopSetAudioSource = "smartshare.padshare.coop.setAudioSource";
    public const string PadCoopSetDockerStatus = "smartshare.padshare.coop.setDockerStatus";
    public const string PadCoopSetPadResolution = "smartshare.padshare.coop.setPadResolution";
    public const string PadCoopTakeOver = "smartshare.padshare.coop.takeOver";
    public const string PadDragDropCancelV10 = "smartshare.padshare.dragdrop.cancelV10";
    public const string PadDragDropCancelV20 = "smartshare.padshare.dragdrop.cancelV20";
    public const string PadDragDropIsUsingV10 = "smartshare.padshare.dragdrop.isUsingV10";
    public const string PadDragDropIsUsingV20 = "smartshare.padshare.dragdrop.isUsingV20";
    public const string PadMouseTriggerAddDevice = "smartshare.padshare.mouseTrigger.addDevice";
    public const string PadMouseTriggerLostDevice = "smartshare.padshare.mouseTrigger.lostDevice";
    public const string PadMouseTriggerPadShareStatus = "smartshare.padshare.mouseTrigger.padShareStatus";
    public const string PadMouseTriggerTriggerWindowStatus = "smartshare.padshare.mouseTrigger.triggerWindowStatus";
    public const string PadShareDeviceChange = "smartshare.padshare.share.deviceChange";
    public const string PadShareTakeOver = "smartshare.padshare.share.takeOver";
    public const string PadShareTakeOverLegacy = "smartshare.padshare.share.takeOvS";

    // handoff（应用接续）
    public const string HandoffCancelDownloadApp = "smartshare.handoff.cancelDownloadApp";
    public const string HandoffInit = "smartshare.handoff.init";
    public const string HandoffIsAppMirrorExist = "smartshare.handoff.isAppMirrorExist";
    public const string HandoffIsWpsProcessing = "smartshare.handoff.isWpsProcessing";
    public const string HandoffOpenRelayApp = "smartshare.handoff.openRelayApp";
    public const string HandoffOpenWps = "smartshare.handoff.openWps";
    public const string HandoffPauseDownloadApp = "smartshare.handoff.pauseDownloadApp";
    public const string HandoffResumeDownloadApp = "smartshare.handoff.resumeDownloadApp";
    public const string HandoffSendAdvancedConnectionResult = "smartshare.handoff.sendAdvancedConnectionResult";
    public const string HandoffTaskbarMsg = "smartshare.handoff.taskbarMsg";
    public const string HandoffTryCloseTaskbarApp = "smartshare.handoff.tryCloseTaskbarApp";

    // earphone（TWS / 双耳流转）
    public const string EarphoneClearAllPods = "smartshare.earphone.devices.clearAllPods";
    public const string EarphoneConnectAutoFlow = "smartshare.earphone.devices.connectAutoFlow";
    public const string EarphoneDisableMiPods = "smartshare.earphone.devices.disableMiPods";
    public const string EarphoneDisconnectRemote = "smartshare.earphone.devices.disconnectRemote";
    public const string EarphoneEnableMiPods = "smartshare.earphone.devices.enableMiPods";
    public const string EarphoneEnableTws = "smartshare.earphone.devices.enableTws";
    public const string EarphoneGetCurAnim = "smartshare.earphone.devices.getCurAnim";
    public const string EarphoneGetTwsSwitch = "smartshare.earphone.devices.getTwsSwitch";
    public const string EarphoneIsShowTip2TwsOn = "smartshare.earphone.devices.isShowTip2TwsOn";
    public const string EarphoneReconnect = "smartshare.earphone.devices.reconnect";

    // telephoneCooperation（通话转移 / 响铃 / 释放）
    public const string TelephoneRelease = "smartshare.telephoneCooperation.release";
    public const string TelephoneRing = "smartshare.telephoneCooperation.ring";
    public const string TelephoneTransfer = "smartshare.telephoneCooperation.transfer";

    // nfcShare
    public const string NfcActiveWindow = "smartshare.nfcShare.activeWindow";
    public const string NfcGetTouchMonitorEnabled = "smartshare.nfcShare.getTouchMonitorEnabled";
    public const string NfcIgnoreUsage = "smartshare.nfcShare.ignoreUsage";

    // distributedFile（Lyra 虚拟盘）
    public const string DistributedFileToastResponse = "smartshare.distributedFile.distFile.toastResponse";
    public const string DistributedFileCancelAuthentication = "smartshare.distributedFile.miTrust.cancelAuthentication";
    public const string DistributedFileStartAccessAuthentication = "smartshare.distributedFile.miTrust.startAccessAuthentication";
    public const string DistributedFileServerEnable = "smartshare.distributedFile.server.enable";
    public const string DistributedFileServerInit = "smartshare.distributedFile.server.init";

    // common / lifecycle / trayControl
    public const string CommonMainTabChange = "smartshare.common.mainTabChange";
    public const string CommonWindowVisibilityChange = "smartshare.common.windowVisibilityChange";
    public const string LifecycleInit = "smartshare.lifecycle.init";
    public const string LifecycleInitLog = "smartshare.lifecycle.initLog";
    public const string LifecycleUninit = "smartshare.lifecycle.uninit";
    public const string TrayControlInit = "smartshare.trayControl.init";
    public const string TrayControlUninit = "smartshare.trayControl.uninit";
    public const string TrayControlUpdateTheme = "smartshare.trayControl.updateTheme";

    // debug / callback / hwRadio / appManager / deviceInfo / serviceChecker / audioShare
    public const string DebugEmitTestEvent = "smartshare.debug.emitTestEvent";
    public const string DebugLog = "smartshare.debug.log";
    public const string CallbackList = "smartshare.callback.list";
    public const string HwRadioGetState = "smartshare.hwRadio.getState";
    public const string AppManagerOpenAppInNewWindow = "smartshare.appManager.openAppInNewWindow";
    public const string DeviceInfoOpenActiveApp = "smartshare.deviceInfo.openActiveApp";
    public const string ServiceCheckerIgnoreRepairService = "smartshare.serviceChecker.ignoreRepairService";
    public const string AudioShareInit = "smartshare.audioShare.init";

    // lowPowerNotification
    public const string LowPowerDisconnectChannel = "smartshare.lowPowerNotification.disconnectChannel";
    public const string LowPowerPowerSavingMode = "smartshare.lowPowerNotification.powerSavingMode";

    // netcollab（网络协同）
    public const string NetCollabGetPendingConnect = "smartshare.netcollab.getPendingConnect";
    public const string NetCollabInit = "smartshare.netcollab.init";
    public const string NetCollabSetLastNetCollabTime = "smartshare.netcollab.setLastNetCollabTime";
    public const string NetCollabSetManualNetDisconnTime = "smartshare.netcollab.setManualNetDisconnTime";

    // miAccount（PC 账号面）
    public const string MiAccountGetLoginStatus = "smartshare.miAccount.getLoginStatus";
    public const string MiAccountLogin = "smartshare.miAccount.login";
    public const string MiAccountLogout = "smartshare.miAccount.logout";
    public const string MiAccountOpenWebsite = "smartshare.miAccount.openWebsite";

    // cameraCooperation / deviceRing
    public const string CameraDeviceChange = "smartshare.cameraCooperation.deviceChange";
    public const string CameraInit = "smartshare.cameraCooperation.init";
    public const string DeviceRingClearCapability = "smartshare.deviceRing.clearDeviceRingingCapability";
    public const string DeviceRingInitFinished = "smartshare.deviceRing.deviceRingInitFinished";

    // featureSettings / shareSearch
    public const string FeatureSettingsGetEarphoneQuickConnectEntryVisibility = "smartshare.featureSettings.getEarphoneQuickConnectEntryVisibility";
    public const string FeatureSettingsGetGlobal = "smartshare.featureSettings.getGlobal";
    public const string FeatureSettingsGetSetting = "smartshare.featureSettings.getSetting";
    public const string FeatureSettingsSetGlobal = "smartshare.featureSettings.setGlobal";
    public const string ShareSearchCheckShortcut = "smartshare.shareSearch.checkShortcut";
    public const string ShareSearchGetShortcutKey = "smartshare.shareSearch.getShortcutKey";
    public const string ShareSearchUpdateShortcutKey = "smartshare.shareSearch.updateShortcutKey";
}

/// <summary>
/// 事件订阅通配前缀。原生客户端一次性提交 31 条（<c>SmartShareService.cs:3279</c>，A 级）；
/// 本常量逐字对齐 <c>docs/xiaomipcmanager/03-smartshare-rpc.md</c> §3.6。
/// </summary>
public static class SmartShareEvents
{
    public static readonly IReadOnlyList<string> Subscriptions =
    [
        "smartshare.debug.*",
        "smartshare.debug.event.*",
        "smartshare.appSetting.event.*",
        "smartshare.audioShare.event.*",
        "smartshare.common.event.*",
        "smartshare.connection.event.*",
        "smartshare.deviceCenter.event.*",
        "smartshare.devicepin.event.*",
        "smartshare.cameraCooperation.event.*",
        "smartshare.desktop.event.*",
        "smartshare.deviceInfo.event.*",
        "smartshare.deviceRing.event.*",
        "smartshare.distributedFile.event.*",
        "smartshare.earphone.event.*",
        "smartshare.firewall.event.*",
        "smartshare.midrop.event.*",
        "smartshare.handoff.event.*",
        "smartshare.hwRadio.event.*",
        "smartshare.lowPowerNotification.event.*",
        "smartshare.miAccount.event.*",
        "smartshare.miracast.event.*",
        "smartshare.netcollab.event.*",
        "smartshare.nfcShare.event.*",
        "smartshare.padshare.event.*",
        "smartshare.power.event.*",
        "smartshare.relayBox.event.*",
        "smartshare.serviceChecker.event.*",
        "register_smart_share_service_error",
        "smartshare.telephoneCooperation.event.*",
        "smartshare.trayControl.event.*",
        "smartshare.update.event.*",
    ];

    /// <summary>设备列表变化（A 级：反编译 <c>SmartShareService.cs:3784,5109</c> 明确 Emit
    /// <c>smartshare.deviceCenter.event.devicesChanged</c>，域前缀是 deviceCenter 而非 connection）。</summary>
    public const string DevicesChanged = "smartshare.deviceCenter.event.devicesChanged";

    public const string PinnedDevicesChanged = "smartshare.devicepin.event.pinnedDevicesChanged";

    public const string ServiceError = "register_smart_share_service_error";
}

/// <summary>电脑管家侧错误码（<c>CLIENT_COMMAND_*</c> 与 JSON-RPC 数值码）。</summary>
public static class SmartShareErrors
{
    public const string CommandNotAllowed = "CLIENT_COMMAND_NOT_ALLOWED";
    public const string RequestInvalidJson = "CLIENT_REQUEST_INVALID_JSON";
    public const string CommandCancelled = "CLIENT_COMMAND_CANCELLED";
    public const string CommandFailed = "CLIENT_COMMAND_FAILED";

    /// <summary>宿主未运行 / 管道不存在。</summary>
    public const string HostNotFound = "NATIVE_HOST_NOT_FOUND";

    /// <summary>Thrift 传输层异常。</summary>
    public const string TransportFailed = "SMARTSHARE_TRANSPORT_FAILED";

    /// <summary>
    /// 扫码添加设备需要的 AI 搜索组件（<c>Search\XiaomiAISearch.exe</c>）不存在。
    /// 宿主在 <c>shareSearch.open</c> 里按自身目录查找该组件，随包宿主不包含它。
    /// </summary>
    public const string AiSearchNotFound = "AI_SEARCH_NOT_FOUND";

    /// <summary>回调注册 3 次重试后失败。</summary>
    public const string CallbackRegistrationFailed = "SMARTSHARE_CALLBACK_REGISTRATION_FAILED";
}

/// <summary>
/// 内层 JSON-RPC 信封与**宽松成功判定**。
/// <para>
/// 逆向依据：<c>SmartShareProtocol.ParseOkResult</c>（A 级）—— <c>error</c> 非空 → 失败；
/// 顶层或 <c>result</c> 里 <c>code != 0</c> → 失败；<c>ok == false</c> → 失败；其余都算成功。
/// 也就是说 <c>{ok:true}</c> / <c>{code:0}</c> / 空对象都合法，实现时不能只认一种形状。
/// </para>
/// </summary>
public static class SmartShareEnvelope
{
    private static int _sequence;

    /// <summary>下一个请求 id（与原生客户端一致，数值递增）。</summary>
    public static int NextSequenceId() => Interlocked.Increment(ref _sequence);

    /// <summary>构造内层请求：<c>{jsonrpc, method, params, id}</c>。</summary>
    public static JsonObject Request(string rpcMethod, JsonNode? parameters = null, int? id = null) => new()
    {
        ["jsonrpc"] = "2.0",
        ["method"] = rpcMethod,
        ["params"] = parameters ?? new JsonObject(),
        ["id"] = id ?? NextSequenceId(),
    };

    /// <summary>解析宿主返回的内层响应；非法 JSON 视为协议失败。</summary>
    public static JsonObject ParseResponse(string? responseText)
    {
        if (string.IsNullOrWhiteSpace(responseText))
        {
            return new JsonObject();
        }

        try
        {
            return JsonNode.Parse(responseText) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            throw new InterconnectException(SmartShareErrors.RequestInvalidJson, "SmartShare response is not valid JSON");
        }
    }

    /// <summary>宽松成功判定（逐条对齐 <c>ParseOkResult</c>）。</summary>
    public static bool IsSuccess(JsonObject response)
    {
        if (response["error"] is not null)
        {
            return false;
        }

        if (HasNonZeroCode(response))
        {
            return false;
        }

        if (response["result"] is JsonObject result)
        {
            if (HasNonZeroCode(result))
            {
                return false;
            }

            if (IsFalsy(result["ok"]))
            {
                return false;
            }
        }

        if (IsFalsy(response["ok"]))
        {
            return false;
        }

        return true;
    }

    /// <summary>取 <c>result</c>；没有 <c>result</c> 时返回整个响应体（有的方法把字段摊在顶层）。</summary>
    public static JsonNode? ExtractResult(JsonObject response)
        => response["result"] ?? response;

    /// <summary>
    /// 从失败响应里取错误消息（<c>error.message</c> → 顶层 <c>message</c> →
    /// <c>result.message</c> → <c>result.data.errorCode</c> → 原文）。
    /// </summary>
    public static string ExtractErrorMessage(JsonObject response)
    {
        if (response["error"] is JsonObject error && error["message"] is JsonValue m)
        {
            return m.ToString();
        }

        if (response["message"] is JsonValue top && !string.IsNullOrWhiteSpace(top.ToString()))
        {
            return top.ToString();
        }

        // 宿主把业务错误放在 result 里（如 shareSearch.open 的
        // {"result":{"code":-1,"message":"AI_SEARCH_NOT_FOUND","data":{"errorCode":"AI_SEARCH_NOT_FOUND"}}}）
        if (response["result"] is JsonObject result)
        {
            if (result["message"] is JsonValue inner && !string.IsNullOrWhiteSpace(inner.ToString()))
            {
                return inner.ToString();
            }

            if (result["data"] is JsonObject data && data["errorCode"] is JsonValue code
                && !string.IsNullOrWhiteSpace(code.ToString()))
            {
                return code.ToString();
            }
        }

        return "SmartShare operation failed";
    }

    /// <summary>
    /// 把失败响应映射成统一错误码：优先 JSON-RPC <c>error.code</c>，其次宿主业务码
    /// （<c>result.data.errorCode</c> / <c>result.data.code</c>），再退到顶层 / <c>result</c> 的 <c>code</c>。
    /// </summary>
    public static string ExtractErrorCode(JsonObject response)
    {
        if (response["error"] is JsonObject error && error["code"] is not null)
        {
            return FormatCode(error);
        }

        if (response["result"] is JsonObject result && result["data"] is JsonObject data)
        {
            if (data["errorCode"] is JsonValue errorCode && !string.IsNullOrWhiteSpace(errorCode.ToString()))
            {
                return errorCode.ToString();
            }

            if (data["code"] is JsonValue code && !string.IsNullOrWhiteSpace(code.ToString()))
            {
                return code.ToString();
            }
        }

        if (response["code"] is not null)
        {
            return FormatCode(response);
        }

        if (response["result"] is JsonObject nested && nested["code"] is not null)
        {
            return FormatCode(nested);
        }

        return SmartShareErrors.CommandFailed;
    }

    private static string FormatCode(JsonObject node)
        => node["code"] is JsonValue code ? code.ToString() : SmartShareErrors.CommandFailed;

    /// <summary>
    /// <c>code != 0</c> 即失败。数值型直接比较；字符串型先尝试解析，
    /// 解析不了（如 <c>"STR_FAILED"</c>）以及 null/对象等一律视为「非 0」→ 失败。
    /// </summary>
    private static bool HasNonZeroCode(JsonObject node)
    {
        if (node["code"] is not JsonValue value)
        {
            return false;
        }

        return value.GetValueKind() switch
        {
            JsonValueKind.Number => value.GetValue<int>() != 0,
            JsonValueKind.String => !int.TryParse(value.GetValue<string>(), out var parsed) || parsed != 0,
            JsonValueKind.Null => false,
            _ => true,
        };
    }

    private static bool IsFalsy(JsonNode? node)
        => node is JsonValue value && value.GetValueKind() == JsonValueKind.False;
}
