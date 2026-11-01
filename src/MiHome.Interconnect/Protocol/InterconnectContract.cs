using System.Security.Cryptography;
using System.Text;

namespace MiHome.Interconnect.Protocol;

/// <summary>
/// 互联服务 JSON-RPC 契约常量。数值全部来自逆向结果：
/// packages/interconnect-contract/src/{protocol,methods,events,errors}.ts 与
/// packages/base/src/internal/ipc/{FrameCodec,JsonRpcServer,JsonRpcBridge,endpoint}.ts。
/// </summary>
public static class InterconnectProtocol
{
    /// <summary>协议版本；握手双方不一致时只告警，不拒绝。</summary>
    public const string Version = "1.0.0";

    /// <summary>命名管道前缀，完整名为 "\\.\pipe\miclaw-interconnect-{md5(用户名)}"。</summary>
    public const string PipePrefix = "miclaw-interconnect";

    /// <summary>主进程作为服务端时的名字（逆向上游默认值 "miclaw-desktop"）。</summary>
    public const string ServerName = "miclaw-desktop";

    /// <summary>默认上游客户端标识（原生宿主）。</summary>
    public const string DefaultClientId = "continuity-runtime";

    /// <summary>另一个被保留的客户端标识（小爱宿主），防会话劫持。</summary>
    public const string HostClientId = "xiaoai-host";

    /// <summary>单帧 JSON 上限，超过即丢弃整段缓冲（FrameCodec 中的 16*1024*1024）。</summary>
    public const int MaxFrameBytes = 16 * 1024 * 1024;

    /// <summary>RPC 超时（毫秒），对应 protocol.ts 的 sPe。</summary>
    public static class Timeouts
    {
        public const int Query = 15_000;
        public const int Command = 30_000;
        public const int TaskStart = 60_000;
        public const int Hello = 10_000;
        public const int Ping = 5_000;
        public const int Heartbeat = 15_000;
        /// <summary>原生宿主事件静默上限（5 分钟）。</summary>
        public const int EventSilence = 5 * 60 * 1000;
    }

    /// <summary>根据方法登记的类型（query / command / task）。</summary>
    public static RpcMethodKind KindOf(string method) => InterconnectMethods.KindOf(method);

    /// <summary>握手方法名。</summary>
    public const string HandshakeMethod = "system.handshake";
}

/// <summary>RPC 方法的语义类别，决定默认超时。</summary>
public enum RpcMethodKind
{
    Query,
    Command,
    Task,
}

/// <summary>interconnect.* 方法名。</summary>
public static class InterconnectMethods
{
    public const string Hello = "interconnect.hello";
    public const string Ping = "interconnect.ping";
    public const string GetPlatformStatus = "interconnect.getPlatformStatus";
    public const string GetAccountStatus = "interconnect.getAccountStatus";
    public const string SyncAccount = "interconnect.syncAccount";
    public const string Login = "interconnect.login";
    public const string Logout = "interconnect.logout";
    public const string AcceptPrivacyConsent = "interconnect.acceptPrivacyConsent";
    public const string WithdrawPrivacyConsent = "interconnect.withdrawPrivacyConsent";
    public const string ListDevices = "interconnect.listDevices";
    public const string SwitchDevice = "interconnect.switchDevice";
    public const string RemoveDevice = "interconnect.removeDevice";
    public const string RequestAddDeviceQr = "interconnect.requestAddDeviceQr";
    public const string CancelAddDeviceQr = "interconnect.cancelAddDeviceQr";
    public const string RefreshFileTransferDiscovery = "interconnect.refreshFileTransferDiscovery";
    public const string OpenFileTransfer = "interconnect.openFileTransfer";
    public const string SendFileTransfer = "interconnect.sendFileTransfer";
    public const string SendFileListConfirmed = "interconnect.sendFileListConfirmed";
    public const string CancelFileTransfer = "interconnect.cancelFileTransfer";
    public const string GetFileTransferStatus = "interconnect.getFileTransferStatus";
    public const string RespondToTransfer = "interconnect.respondToTransfer";
    public const string RespondToHotspotConfirm = "interconnect.respondToHotspotConfirm";
    public const string CancelReceiveTransfer = "interconnect.cancelReceiveTransfer";
    public const string OpenSharedDesktop = "interconnect.openSharedDesktop";
    public const string ActivateSharedDesktop = "interconnect.activateSharedDesktop";
    public const string DisconnectSharedDesktop = "interconnect.disconnectSharedDesktop";
    public const string GetSharedDesktopStatus = "interconnect.getSharedDesktopStatus";
    public const string GetSharedDesktopFocus = "interconnect.getSharedDesktopFocus";
    public const string SendNavigationCommand = "interconnect.sendNavigationCommand";
    public const string CheckEnv = "interconnect.checkEnv";
    public const string RequestLocationPermission = "interconnect.requestLocationPermission";
    public const string GetLocationAuthorizationStatus = "interconnect.getLocationAuthorizationStatus";
    public const string GetPrivateNetworkStatus = "interconnect.getPrivateNetworkStatus";
    public const string GetRecentApps = "interconnect.getRecentApps";
    public const string CheckAppIsValid = "interconnect.checkAppIsValid";
    public const string OpenRecentApp = "interconnect.openRecentApp";
    public const string DisconnectRecentApp = "interconnect.disconnectRecentApp";
    public const string GetFeatureSettings = "interconnect.getFeatureSettings";
    public const string SetFeatureSetting = "interconnect.setFeatureSetting";
    public const string UpdateScreenExtensionSidebarPosition = "interconnect.updateScreenExtensionSidebarPosition";
    public const string GetNetworkStatus = "interconnect.getNetworkStatus";
    public const string RequestHotspot = "interconnect.requestHotspot";
    public const string DisconnectHotspot = "interconnect.disconnectHotspot";
    public const string EnableHotspotAutoConnect = "interconnect.enableHotspotAutoConnect";
    public const string GetHotspotAutoConnectEligibility = "interconnect.getHotspotAutoConnectEligibility";
    public const string OpenNativePanel = "interconnect.openNativePanel";
    public const string CheckUpdate = "interconnect.checkUpdate";
    public const string SubmitFeedback = "interconnect.submitFeedback";
    public const string RingDevice = "interconnect.ringDevice";
    public const string StopRing = "interconnect.stopRing";

    /// <summary>系统侧方法（远端投屏授权）。</summary>
    public const string GetRemoteScreenAccessStatus = "system.getRemoteScreenAccessStatus";

    private static readonly Dictionary<string, RpcMethodKind> Kinds = new(StringComparer.Ordinal)
    {
        [GetPlatformStatus] = RpcMethodKind.Query,
        [GetAccountStatus] = RpcMethodKind.Query,
        [ListDevices] = RpcMethodKind.Query,
        [GetFileTransferStatus] = RpcMethodKind.Query,
        [GetSharedDesktopStatus] = RpcMethodKind.Query,
        [GetSharedDesktopFocus] = RpcMethodKind.Query,
        [CheckEnv] = RpcMethodKind.Query,
        [GetLocationAuthorizationStatus] = RpcMethodKind.Query,
        [GetPrivateNetworkStatus] = RpcMethodKind.Query,
        [GetRecentApps] = RpcMethodKind.Query,
        [CheckAppIsValid] = RpcMethodKind.Query,
        [GetFeatureSettings] = RpcMethodKind.Query,
        [GetNetworkStatus] = RpcMethodKind.Query,
        [GetHotspotAutoConnectEligibility] = RpcMethodKind.Query,
        [Hello] = RpcMethodKind.Query,
        [Ping] = RpcMethodKind.Query,
        [CheckUpdate] = RpcMethodKind.Task,
        [SubmitFeedback] = RpcMethodKind.Task,
    };

    /// <summary>未登记的方法一律按 command（30s 超时）处理，与逆向实现一致。</summary>
    public static RpcMethodKind KindOf(string method)
        => Kinds.TryGetValue(method, out var kind) ? kind : RpcMethodKind.Command;

    public static int TimeoutOf(string method) => KindOf(method) switch
    {
        RpcMethodKind.Query => InterconnectProtocol.Timeouts.Query,
        RpcMethodKind.Task => InterconnectProtocol.Timeouts.TaskStart,
        _ => InterconnectProtocol.Timeouts.Command,
    };
}

/// <summary>interconnect.* 事件名（服务端 -> 客户端推送）。</summary>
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
    public const string SubScreenLoadingChanged = "interconnect.subScreenLoadingChanged";
    public const string NetworkChanged = "interconnect.networkChanged";
    public const string SettingsChanged = "interconnect.settingsChanged";
    public const string PermissionRequired = "interconnect.permissionRequired";
    public const string UpdateStatusChanged = "interconnect.updateStatusChanged";
    public const string NativeError = "interconnect.nativeError";
    public const string RingStatusChanged = "interconnect.ringStatusChanged";
    public const string HotspotPhaseChanged = "interconnect.hotspotPhaseChanged";
    public const string HotspotAutoConnected = "interconnect.hotspotAutoConnected";
    public const string PadExtensionStatusChanged = "interconnect.padExtensionStatusChanged";
    public const string AddDeviceQrStatusChanged = "interconnect.addDeviceQrStatusChanged";
    public const string ConnectionChanged = "interconnect.connectionChanged";
    public const string NotifyShow = "interconnect.notify.show";
    public const string NotifyProgress = "interconnect.notify.progress";
    public const string NotifyClose = "interconnect.notify.close";
    public const string AnalyticsMirrorConnectSuccess = "interconnect.analytics.mirrorConnectSuccess";
    public const string AnalyticsMirrorConnectFail = "interconnect.analytics.mirrorConnectFail";
    public const string AnalyticsTransferConnectResult = "interconnect.analytics.transferConnectResult";
    public const string AnalyticsTransferResult = "interconnect.analytics.transferResult";
    public const string AnalyticsDeviceAction = "interconnect.analytics.deviceAction";

    /// <summary>远端投屏权限被关闭（系统事件）。</summary>
    public const string RemoteScreenAccessDisabled = "system.remoteScreenAccessDisabled";

    public static readonly IReadOnlyList<string> All =
    [
        DeviceListChanged, FileTransferDeviceListChanged, CachedDeviceSnapshotChanged, AccountChanged,
        TransferProgress, TransferArrived, TransferHotspotConfirmRequired, TransferHotspotConnectResult,
        SendFileListConfirmed, SharedDesktopStatus, RecentAppsChanged, SubScreenLoadingChanged,
        NetworkChanged, SettingsChanged, PermissionRequired, UpdateStatusChanged, NativeError,
        RingStatusChanged, HotspotPhaseChanged, HotspotAutoConnected, PadExtensionStatusChanged,
        AddDeviceQrStatusChanged, ConnectionChanged, NotifyShow, NotifyProgress, NotifyClose,
        AnalyticsMirrorConnectSuccess, AnalyticsMirrorConnectFail, AnalyticsTransferConnectResult,
        AnalyticsTransferResult, AnalyticsDeviceAction, RemoteScreenAccessDisabled,
    ];
}

/// <summary>错误码（InterconnectErrors）。</summary>
public static class InterconnectErrors
{
    public const string NativeHostNotFound = "NATIVE_HOST_NOT_FOUND";
    public const string NativeHostNotReady = "NATIVE_HOST_NOT_READY";
    public const string NativeRpcTimeout = "NATIVE_RPC_TIMEOUT";
    public const string NativeRpcDisconnected = "NATIVE_RPC_DISCONNECTED";
    public const string UnsupportedPlatform = "UNSUPPORTED_PLATFORM";
    public const string AccountRequired = "ACCOUNT_REQUIRED";
    public const string PermissionRequired = "PERMISSION_REQUIRED";
    public const string DeviceNotFound = "DEVICE_NOT_FOUND";
    public const string FeatureNotSupported = "FEATURE_NOT_SUPPORTED";
    public const string NativeOperationFailed = "NATIVE_OPERATION_FAILED";
    public const string ProtocolVersionMismatch = "PROTOCOL_VERSION_MISMATCH";
    public const string InvalidParams = "INVALID_PARAMS";

    /// <summary>JSON-RPC 标准错误码：原生宿主没有实现该方法（实测 1.2.0.34 有 3 个文件互传方法缺实现）。</summary>
    public const string MethodNotFound = "-32601";

    private static readonly HashSet<string> RetryableSet = new(StringComparer.Ordinal)
    {
        NativeHostNotReady, NativeRpcTimeout, NativeRpcDisconnected,
        AccountRequired, PermissionRequired, NativeOperationFailed,
    };

    public static bool IsRetryable(string code) => RetryableSet.Contains(code);
}

/// <summary>命名管道端点计算（endpoint.ts）。</summary>
public static class InterconnectEndpoint
{
    /// <summary>Windows: "\\.\pipe\miclaw-interconnect-{md5(username)}"（带 scope 时 md5("username:scope")）。</summary>
    public static string GetDefaultPipeName(string? userName = null, string? scope = null)
    {
        var user = string.IsNullOrWhiteSpace(userName) ? Environment.UserName : userName;
        var key = string.IsNullOrEmpty(scope) ? user : $"{user}:{scope}";
        return $@"\\.\pipe\{InterconnectProtocol.PipePrefix}-{Md5Hex(key)}";
    }

    public static string Md5Hex(string value)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
