using System.Security.Cryptography;
using System.Text;

namespace MiHome.Interconnect.Protocol;

/// <summary>
/// HyperConnect 互联 RPC 协议常量（唯一后端）。
/// <para>
/// 以 HC 协议为准（<c>docs/hyperconnect/03-interconnect-rpc.md</c>）。
/// </para>
/// </summary>
public static class InterconnectProtocol
{
    public const string ServerName = "miclaw-desktop";
    public const string ProtocolVersion = "1.0.0";
    public const string DefaultClientId = "continuity-runtime";
    public const string MainClientId = "miclaw-desktop-main";

    /// <summary>单帧上限 16 MiB（超过视为协议错误）。</summary>
    public const int MaxFrameBytes = 16 * 1024 * 1024;

    public const int QueryTimeoutMs = 15_000;
    public const int CommandTimeoutMs = 30_000;
    public const int TaskStartTimeoutMs = 60_000;
    public const int HelloTimeoutMs = 10_000;
    public const int PingTimeoutMs = 5_000;
    public const int HandshakeTimeoutMs = 30_000;
    public const int HeartbeatIntervalMs = 15_000;
    public const int EventSilenceLimitMs = 5 * 60_000;

    public static readonly string[] ServerCapabilities = ["binary-channel", "interconnect-hosted-tools"];

    public static readonly string[] HelloCapabilities = ["events", "tasks", "heartbeat"];

    /// <summary>命名管道前缀：<c>\\.\pipe\miclaw-interconnect-&lt;md5(用户名)&gt;</c>。</summary>
    public const string PipePrefix = @"\\.\pipe\miclaw-interconnect-";

    /// <summary>按 HC 规则计算管道名（用户名 UTF-8 的 MD5 小写十六进制）。</summary>
    public static string PipeNameFor(string? userName)
    {
        var user = userName ?? string.Empty;
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(user));
        return PipePrefix + Convert.ToHexString(hash).ToLowerInvariant();
    }
}

/// <summary>互联方法名（完整名，带 <c>interconnect.</c> 前缀）。</summary>
public static class InterconnectMethods
{
    // query
    public const string Hello = "interconnect.hello";
    public const string Ping = "interconnect.ping";
    public const string GetPlatformStatus = "interconnect.getPlatformStatus";
    public const string GetAccountStatus = "interconnect.getAccountStatus";
    public const string ListDevices = "interconnect.listDevices";
    public const string GetFileTransferStatus = "interconnect.getFileTransferStatus";
    public const string GetSharedDesktopStatus = "interconnect.getSharedDesktopStatus";
    public const string GetSharedDesktopFocus = "interconnect.getSharedDesktopFocus";
    public const string CheckEnv = "interconnect.checkEnv";
    public const string GetLocationAuthorizationStatus = "interconnect.getLocationAuthorizationStatus";
    public const string GetPrivateNetworkStatus = "interconnect.getPrivateNetworkStatus";
    public const string GetRecentApps = "interconnect.getRecentApps";
    public const string CheckAppIsValid = "interconnect.checkAppIsValid";
    public const string GetFeatureSettings = "interconnect.getFeatureSettings";
    public const string GetNetworkStatus = "interconnect.getNetworkStatus";
    public const string GetHotspotAutoConnectEligibility = "interconnect.getHotspotAutoConnectEligibility";

    /// <summary>
    /// 设备电量（XPM 扩展方法）：宿主用 <c>smartshare.deviceInfo.getDeviceBatteryLevel</c> 异步回
    /// <c>interconnect.deviceBatteryChanged</c> 事件，HC 原生方法面里没有这一项。
    /// </summary>
    public const string GetDeviceBatteryLevel = "interconnect.getDeviceBatteryLevel";

    // command
    public const string SyncAccount = "interconnect.syncAccount";
    public const string Login = "interconnect.login";
    public const string Logout = "interconnect.logout";
    public const string AcceptPrivacyConsent = "interconnect.acceptPrivacyConsent";
    public const string WithdrawPrivacyConsent = "interconnect.withdrawPrivacyConsent";
    public const string SwitchDevice = "interconnect.switchDevice";
    public const string RemoveDevice = "interconnect.removeDevice";
    public const string RequestAddDeviceQr = "interconnect.requestAddDeviceQr";
    public const string CancelAddDeviceQr = "interconnect.cancelAddDeviceQr";
    public const string RefreshFileTransferDiscovery = "interconnect.refreshFileTransferDiscovery";
    public const string OpenFileTransfer = "interconnect.openFileTransfer";
    public const string SendFileTransfer = "interconnect.sendFileTransfer";
    public const string SendFileListConfirmed = "interconnect.sendFileListConfirmed";
    public const string CancelFileTransfer = "interconnect.cancelFileTransfer";
    public const string RespondToTransfer = "interconnect.respondToTransfer";
    public const string RespondToHotspotConfirm = "interconnect.respondToHotspotConfirm";
    public const string CancelReceiveTransfer = "interconnect.cancelReceiveTransfer";
    public const string RingDevice = "interconnect.ringDevice";
    public const string StopRing = "interconnect.stopRing";

    /// <summary>打开接收文件夹（XPM <c>midrop.downloadFileExplorer</c>，由宿主决定真实目录）。</summary>
    public const string OpenFileTransferFolder = "interconnect.openFileTransferFolder";

    /// <summary>恢复妙享桌面三个快捷键默认值（XPM <c>desktop.resetShortcuts</c>）。</summary>
    public const string ResetSharedDesktopShortcuts = "interconnect.resetSharedDesktopShortcuts";

    public const string OpenSharedDesktop = "interconnect.openSharedDesktop";
    public const string ActivateSharedDesktop = "interconnect.activateSharedDesktop";
    public const string DisconnectSharedDesktop = "interconnect.disconnectSharedDesktop";
    public const string SendNavigationCommand = "interconnect.sendNavigationCommand";
    public const string RequestLocationPermission = "interconnect.requestLocationPermission";
    public const string OpenRecentApp = "interconnect.openRecentApp";
    public const string DisconnectRecentApp = "interconnect.disconnectRecentApp";
    public const string SetFeatureSetting = "interconnect.setFeatureSetting";
    public const string OpenNativePanel = "interconnect.openNativePanel";
    public const string RequestHotspot = "interconnect.requestHotspot";
    public const string DisconnectHotspot = "interconnect.disconnectHotspot";
    public const string EnableHotspotAutoConnect = "interconnect.enableHotspotAutoConnect";

    // task
    public const string CheckUpdate = "interconnect.checkUpdate";
    public const string SubmitFeedback = "interconnect.submitFeedback";

    // system
    public const string GetRemoteScreenAccessStatus = "system.getRemoteScreenAccessStatus";

    // 契约外但原生会调
    public const string NotifyAction = "interconnect.notifyAction";

    private static readonly HashSet<string> QueryMethods = new(StringComparer.Ordinal)
    {
        Hello, Ping, GetPlatformStatus, GetAccountStatus, ListDevices, GetFileTransferStatus,
        GetSharedDesktopStatus, GetSharedDesktopFocus, CheckEnv, GetLocationAuthorizationStatus,
        GetPrivateNetworkStatus, GetRecentApps, CheckAppIsValid, GetFeatureSettings,
        GetNetworkStatus, GetHotspotAutoConnectEligibility, GetDeviceBatteryLevel,
    };

    private static readonly HashSet<string> TaskMethods = new(StringComparer.Ordinal)
    {
        CheckUpdate, SubmitFeedback,
    };

    /// <summary>
    /// 历史方法面基线：HC 2.0.3.566（宿主 <c>MiPcContinuity</c> 1.0.0.100，2026-11-04）
    /// <c>getPlatformStatus.supportedMethods</c> 自报的 31 个方法。
    /// <para>
    /// HyperConnect 后端已于 2026-11-16 移除；当前后端（小米电脑管家 6.0.0.39）的真实方法面见
    /// <c>XpmInterconnectCaller.SupportedMethods</c>。此集合只保留作契约对照，
    /// 运行时判定一律以宿主自报的 <c>supportedMethods</c> 为准。
    /// </para>
    /// </summary>
    public static readonly IReadOnlySet<string> HostSupportedBaseline = new HashSet<string>(StringComparer.Ordinal)
    {
        Ping, GetPlatformStatus, GetNetworkStatus, GetFeatureSettings, SetFeatureSetting,
        AcceptPrivacyConsent, WithdrawPrivacyConsent, OpenNativePanel, CheckEnv, GetAccountStatus,
        SyncAccount, ListDevices, SwitchDevice, RemoveDevice,
        OpenSharedDesktop, ActivateSharedDesktop, DisconnectSharedDesktop,
        GetSharedDesktopStatus, GetSharedDesktopFocus,
        GetRecentApps, OpenRecentApp, DisconnectRecentApp, CheckAppIsValid,
        OpenFileTransfer, SendFileTransfer, CancelFileTransfer, GetFileTransferStatus,
        RespondToTransfer, CancelReceiveTransfer, RequestAddDeviceQr, CancelAddDeviceQr,
    };

    /// <summary>
    /// 契约里有、但该版本宿主实测回 <c>-32601 Method not found</c> 的方法（2026-11-04 逐个调用验证）。
    /// <para>
    /// 这些常量保留是因为它们仍在 HC 的 JS 契约与 IPC 面里；出站调用一律走宽容路径返回 <c>null</c>，
    /// 由界面显示"宿主未实现"，不当成错误。
    /// </para>
    /// </summary>
    public static readonly IReadOnlySet<string> HostUnimplementedBaseline = new HashSet<string>(StringComparer.Ordinal)
    {
        Login, Logout,
        GetLocationAuthorizationStatus, GetPrivateNetworkStatus, GetHotspotAutoConnectEligibility,
        RefreshFileTransferDiscovery, SendFileListConfirmed, RespondToHotspotConfirm,
        SendNavigationCommand, RequestLocationPermission,
        RequestHotspot, DisconnectHotspot, EnableHotspotAutoConnect,
        CheckUpdate, SubmitFeedback, GetRemoteScreenAccessStatus,
    };

    /// <summary>按 HC 契约返回调用超时（query 15s / command 30s / task 60s）。</summary>
    public static int TimeoutFor(string method)
    {
        if (QueryMethods.Contains(method))
        {
            return InterconnectProtocol.QueryTimeoutMs;
        }

        return TaskMethods.Contains(method)
            ? InterconnectProtocol.TaskStartTimeoutMs
            : InterconnectProtocol.CommandTimeoutMs;
    }
}

/// <summary>互联事件名（HC 契约）。</summary>
public static class InterconnectEvents
{
    public const string DeviceListChanged = "interconnect.deviceListChanged";
    public const string FileTransferDeviceListChanged = "interconnect.fileTransferDeviceListChanged";
    public const string CachedDeviceSnapshotChanged = "interconnect.cachedDeviceSnapshotChanged";
    public const string AccountChanged = "interconnect.accountChanged";
    public const string TransferProgress = "interconnect.transferProgress";
    public const string TransferArrived = "interconnect.transferArrived";
    public const string TransferHotspotConfirmRequired = "interconnect.transferHotspotConfirmRequired";
    public const string TransferHotspotConnectResult = "interconnect.transferHotspotConnectResult";
    public const string SendFileListConfirmed = "interconnect.sendFileListConfirmed";
    public const string SharedDesktopStatus = "interconnect.sharedDesktopStatus";
    public const string RecentAppsChanged = "interconnect.recentAppsChanged";
    public const string NetworkChanged = "interconnect.networkChanged";
    public const string SettingsChanged = "interconnect.settingsChanged";
    public const string PermissionRequired = "interconnect.permissionRequired";
    public const string UpdateStatusChanged = "interconnect.updateStatusChanged";
    public const string NativeError = "interconnect.nativeError";
    public const string RingStatusChanged = "interconnect.ringStatusChanged";
    public const string HotspotPhaseChanged = "interconnect.hotspotPhaseChanged";
    public const string HotspotAutoConnected = "interconnect.hotspotAutoConnected";
    public const string AddDeviceQrStatusChanged = "interconnect.addDeviceQrStatusChanged";
    public const string ConnectionChanged = "interconnect.connectionChanged";
    public const string NotifyShow = "interconnect.notify.show";
    public const string NotifyProgress = "interconnect.notify.progress";
    public const string NotifyClose = "interconnect.notify.close";
    public const string DeviceImagesChanged = "deviceImagesChanged";
    public const string RemoteScreenAccessDisabled = "system.remoteScreenAccessDisabled";

    /// <summary>设备电量变化（XPM 扩展事件，载荷 <c>{deviceId,batteryLevel,charging}</c>）。</summary>
    public const string DeviceBatteryChanged = "interconnect.deviceBatteryChanged";
}
