using System.Text.Json;

namespace MiHome.Interconnect.Client;

/// <summary>反序列化选项：契约里是 camelCase，模型用 PascalCase，靠忽略大小写对齐。</summary>
public static class InterconnectJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
    };
}

/// <summary>设备能力位（capabilities）。</summary>
public sealed record DeviceCapabilities
{
    public bool FileTransfer { get; init; }

    public bool SharedDesktop { get; init; }

    public bool ScreenMirroring { get; init; }

    public bool NetworkCollaboration { get; init; }

    public bool KeyboardMouseShare { get; init; }

    public bool Hotspot { get; init; }

    public bool Clipboard { get; init; }

    public bool RecentApps { get; init; }

    public bool DistributedCamera { get; init; }

    public bool PadExtension { get; init; }
}

/// <summary>最近应用（接续）。</summary>
public sealed record RecentApp
{
    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string? PackageName { get; init; }
}

/// <summary>互联设备。</summary>
public sealed record InterconnectDevice
{
    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    /// <summary>phone / pad。</summary>
    public string Type { get; init; } = string.Empty;

    public bool Online { get; init; }

    public bool Selected { get; init; }

    public bool SameAccount { get; init; }

    public bool History { get; init; }

    public string? ModelCode { get; init; }

    public string? ModelName { get; init; }

    public string? MarketName { get; init; }

    public bool IsGenericName { get; init; }

    public bool IsGenericMarketName { get; init; }

    public DeviceCapabilities Capabilities { get; init; } = new();

    public long? LastSeenAt { get; init; }

    public string? UniDid { get; init; }

    public string? BuildRegion { get; init; }

    public string? OsVersion { get; init; }

    public string? ConnectionType { get; init; }

    public string? AvatarUrl { get; init; }

    public bool? InterconnectEligible { get; init; }

    public IReadOnlyList<RecentApp>? RecentApps { get; init; }

    /// <summary>UI 用：优先展示市场名。</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(MarketName) ? Name : MarketName!;

    /// <summary>能力位的展示文本（设备卡片第二行用）。</summary>
    public string CapabilitiesText
    {
        get
        {
            var items = new List<string>(10);
            var capabilities = Capabilities;
            if (capabilities.FileTransfer)
            {
                items.Add("互传");
            }

            if (capabilities.SharedDesktop)
            {
                items.Add("共享桌面");
            }

            if (capabilities.ScreenMirroring)
            {
                items.Add("屏幕镜像");
            }

            if (capabilities.NetworkCollaboration)
            {
                items.Add("网络协同");
            }

            if (capabilities.KeyboardMouseShare)
            {
                items.Add("键鼠共享");
            }

            if (capabilities.Hotspot)
            {
                items.Add("热点");
            }

            if (capabilities.Clipboard)
            {
                items.Add("剪贴板");
            }

            if (capabilities.RecentApps)
            {
                items.Add("接续");
            }

            if (capabilities.DistributedCamera)
            {
                items.Add("相机");
            }

            if (capabilities.PadExtension)
            {
                items.Add("扩展屏");
            }

            return items.Count == 0 ? "无互联能力位" : string.Join(" · ", items);
        }
    }
}

/// <summary>平台状态（getPlatformStatus）。</summary>
public sealed record PlatformStatus
{
    public string Platform { get; init; } = string.Empty;

    public bool NativeHostAvailable { get; init; }

    /// <summary>ok / degraded。</summary>
    public string Availability { get; init; } = "degraded";

    public string ProtocolVersion { get; init; } = string.Empty;

    public string HostVersion { get; init; } = string.Empty;

    public IReadOnlyList<string>? SupportedMethods { get; init; }

    public string? Reason { get; init; }
}

/// <summary>账号状态（getAccountStatus）。</summary>
public sealed record AccountStatus
{
    public bool LoggedIn { get; init; }

    public string? UserId { get; init; }

    public string? DisplayName { get; init; }

    public bool TokenAvailable { get; init; }

    public string? Source { get; init; }
}

/// <summary>网络状态。</summary>
public sealed record NetworkStatus
{
    public bool Connected { get; init; }

    public string? NetworkType { get; init; }

    public bool HotspotActive { get; init; }

    public bool LanAvailable { get; init; }

    public string? Ssid { get; init; }
}

/// <summary>私有网络（A/B 判定）。</summary>
public sealed record PrivateNetworkStatus
{
    public string? Type { get; init; }

    public bool IsPrivateNetworkAorB { get; init; }
}

/// <summary>定位授权状态。</summary>
public sealed record LocationAuthorizationStatus
{
    public string Authorization { get; init; } = "undetermined";

    public bool CanRequest { get; init; }
}

/// <summary>位置授权请求结果。</summary>
public sealed record LocationPermissionResult
{
    public bool Accepted { get; init; }

    public string? Authorization { get; init; }

    public bool CanRequest { get; init; }

    public bool RequestSubmitted { get; init; }
}

/// <summary>特性设置（getFeatureSettings 的 settings）。</summary>
public sealed record FeatureSettings
{
    public bool FileTransferEnabled { get; init; }

    public bool SharedDesktopEnabled { get; init; }

    public bool ScreenMirroringAudioEnabled { get; init; }

    public bool CrossDeviceClipboardEnabled { get; init; }

    public bool NetworkCollaborationEnabled { get; init; }

    public bool KeyboardMouseShareEnabled { get; init; }

    public string? FileTransferSaveDirectory { get; init; }

    public string? DownloadPath { get; init; }

    public string? ServiceName { get; init; }

    public string? ServiceDescription { get; init; }

    public string? IconUrl { get; init; }

    public string? UserAgreementUrl { get; init; }

    public string? PrivacyPolicyUrl { get; init; }
}

/// <summary>
/// 传输状态（getFileTransferStatus）。
/// 原生 1.2.0.34 实测返回 <c>{"count":N,"transfers":[...]}</c>；契约文档里的
/// <c>{running, status, progress}</c> 作为兼容字段保留（Mock 与旧实现仍可能返回该形状）。
/// </summary>
public sealed record FileTransferStatus
{
    /// <summary>真实形状：传输条数。</summary>
    public int? Count { get; init; }

    /// <summary>真实形状：当前所有传输（含已完成/失败，原生不会自动清空）。</summary>
    public IReadOnlyList<FileTransferItem>? Transfers { get; init; }

    // ---- 兼容旧形状 ----

    public bool Running { get; init; }

    /// <summary>idle / running / ...（仅旧形状有顶层状态）。</summary>
    public string? Status { get; init; }

    public double Progress { get; init; }

    /// <summary>可视为"没有阻塞"的传输状态集合（上游 Npr 判定）。</summary>
    public static bool IsAcceptableStatus(string? status)
        => string.IsNullOrEmpty(status)
            || status is "idle" or "waiting" or "cancelled" or "completed" or "failed" or "rejected";

    /// <summary>UI 展示用状态：真实形状优先，其次旧形状顶层状态。</summary>
    public string EffectiveStatus
    {
        get
        {
            if (Transfers is { Count: > 0 } transfers)
            {
                var active = transfers.FirstOrDefault(t => t.IsActive);
                return (active ?? transfers[0]).Status ?? "idle";
            }

            if (!string.IsNullOrEmpty(Status))
            {
                return Status!;
            }

            return Running ? "running" : "idle";
        }
    }

    /// <summary>
    /// 是否有该设备（null 表示任意设备）的阻塞性传输。
    /// 真实形状按 <c>deviceId</c> 过滤；旧形状回落到顶层 <see cref="Status"/>。
    /// </summary>
    public bool IsBusyFor(string? deviceId)
    {
        if (Transfers is not { Count: > 0 } transfers)
        {
            return !IsAcceptableStatus(Status);
        }

        return transfers.Any(t =>
            !IsAcceptableStatus(t.Status)
            && (deviceId is null || Protocol.DeviceIdCodec.AreEquivalent(t.DeviceId, deviceId)));
    }
}

/// <summary>单条传输（getFileTransferStatus 的 <c>transfers[]</c> 元素）。</summary>
public sealed record FileTransferItem
{
    public string? OperationId { get; init; }

    public string? DeviceId { get; init; }

    /// <summary>send / receive。</summary>
    public string? Direction { get; init; }

    /// <summary>running / waiting / completed / failed / cancelled / rejected。</summary>
    public string? Status { get; init; }

    public double? Progress { get; init; }

    public long? CurrentSize { get; init; }

    public long? TotalSize { get; init; }

    public int? FileCount { get; init; }

    /// <summary>file / txt / jpg …（原生按扩展名推断）。</summary>
    public string? FileType { get; init; }

    public string? ThumbnailData { get; init; }

    /// <summary>失败原因（如 "Device not found"）。</summary>
    public string? Message { get; init; }

    public bool IsActive => Status is "running" or "waiting";

    /// <summary>0-100，UI 直接绑定。</summary>
    public double Percent => TransferProgress.ComputePercent(Progress, CurrentSize, TotalSize);

    public string SizeText => TransferProgress.FormatSize(CurrentSize, TotalSize);
}

/// <summary>
/// 文件到达请求（interconnect.transferArrived）。原生按需要给出 <c>files</c> 数组或只有
/// <c>fileName/fileCount</c>，这里统一成列表视图。
/// </summary>
public sealed record TransferArrival
{
    public string? OperationId { get; init; }

    public string? DeviceId { get; init; }

    public string? FileName { get; init; }

    public int FileCount { get; init; }

    public IReadOnlyList<TransferFile>? Files { get; init; }

    /// <summary>展开后的文件名摘要（无文件名时为空串）。</summary>
    public string FileNamesText
    {
        get
        {
            var names = Files?.Select(f => f.FileName).Where(n => !string.IsNullOrEmpty(n)).ToArray();
            if (names is { Length: > 0 })
            {
                return string.Join("、", names!);
            }

            return FileName ?? string.Empty;
        }
    }
}

/// <summary>到达请求里的单个文件。</summary>
public sealed record TransferFile
{
    public string? FileName { get; init; }

    public string? FilePath { get; init; }

    public long? FileSize { get; init; }

    public string? FileType { get; init; }
}

/// <summary>
/// 热点中转事件（transferHotspotConfirmRequired / transferHotspotConnectResult）。
/// 注意事件用 <c>role</c>（send/receive）而不是 <c>direction</c>。
/// </summary>
public sealed record HotspotTransferEvent
{
    public string? OperationId { get; init; }

    public string? DeviceId { get; init; }

    /// <summary>send / receive。</summary>
    public string? Role { get; init; }

    public bool? Success { get; init; }

    public string? Error { get; init; }
}

/// <summary>共享桌面状态；Status 取值 closed/opening/open/active/interrupted/failed。</summary>
public sealed record SharedDesktopStatus
{
    public string Status { get; init; } = "closed";

    /// <summary>user / quit / native-disconnected / device-offline / network-lost。</summary>
    public string? Reason { get; init; }
}

/// <summary>共享桌面焦点。</summary>
public sealed record SharedDesktopFocus
{
    public bool Focused { get; init; }
}

/// <summary>命令/任务的通用回执（accepted + operationId/reason）。</summary>
public sealed record OperationResult
{
    public bool Accepted { get; init; }

    public string? OperationId { get; init; }

    public string? Reason { get; init; }

    public string? Message { get; init; }
}

/// <summary>环境自检（checkEnv）。</summary>
public sealed record EnvironmentCheckResult
{
    public bool WifiEnabled { get; init; }

    public bool BluetoothEnabled { get; init; }

    public bool AccountLoggedIn { get; init; }

    public bool InterconnectEnabled { get; init; }

    public bool AllReady { get; init; }

    public IReadOnlyList<string>? FixedItems { get; init; }
}

/// <summary>热点自动连接资格。</summary>
public sealed record HotspotEligibility
{
    public bool AutoShareEnabled { get; init; }

    public bool PhoneOnCellular { get; init; }
}

/// <summary>扩展屏侧栏位置回执。</summary>
public sealed record SidebarPositionResult
{
    public string? Position { get; init; }

    public bool Persisted { get; init; }

    public bool AppliedToActiveSession { get; init; }
}

/// <summary>二维码（kind:text|image）。</summary>
public sealed record AddDeviceQr
{
    public string Kind { get; init; } = "text";

    public string Value { get; init; } = string.Empty;
}

/// <summary>扫码添加设备会话（requestAddDeviceQr）。</summary>
public sealed record AddDeviceQrSession
{
    public string SessionId { get; init; } = string.Empty;

    public long ExpiresAt { get; init; }

    public int RefreshAfterMs { get; init; }

    public AddDeviceQr Qr { get; init; } = new();
}

/// <summary>扫码添加设备的状态事件（addDeviceQrStatusChanged）。</summary>
public sealed record AddDeviceQrStatusEvent
{
    public string SessionId { get; init; } = string.Empty;

    /// <summary>waiting / scanned / confirming / success / cancelled / expired。</summary>
    public string Status { get; init; } = string.Empty;

    public long? ScannedAt { get; init; }

    public long? ExpiresAt { get; init; }

    public InterconnectDevice? Device { get; init; }
}

/// <summary>传输进度（transferProgress）。</summary>
public sealed record TransferProgress
{
    public string? OperationId { get; init; }

    /// <summary>原生任务 id（<c>taskId</c>）；与规范 operationId 不一致时保留原值。</summary>
    public string? NativeTaskId { get; init; }

    public string? DeviceId { get; init; }

    /// <summary>send / receive。</summary>
    public string Direction { get; init; } = "send";

    /// <summary>running / completed / failed / cancelled / rejected / waiting。</summary>
    public string Status { get; init; } = "running";

    public long? CurrentSize { get; init; }

    public long? TotalSize { get; init; }

    public double? Progress { get; init; }

    public string? Error { get; init; }

    /// <summary>本次传输包含的文件数（原生 1.2.0.34 真实字段）。</summary>
    public int? FileCount { get; init; }

    /// <summary>单文件传输时原生给出文件名。</summary>
    public string? FileName { get; init; }

    /// <summary>file / txt / jpg …（原生按扩展名推断）。</summary>
    public string? FileType { get; init; }

    public string? ThumbnailData { get; init; }

    /// <summary>状态的补充说明（失败时通常与 <see cref="Error"/> 相同）。</summary>
    public string? Message { get; init; }

    /// <summary>0-100，UI 直接绑定。</summary>
    public double Percent => ComputePercent(Progress, CurrentSize, TotalSize);

    public string SizeText => FormatSize(CurrentSize, TotalSize);

    /// <summary>列表标题：优先文件名，其次文件数。</summary>
    public string TitleText
    {
        get
        {
            if (FileName is { Length: > 0 } name)
            {
                return FileCount is > 1 ? $"{name} 等 {FileCount} 个文件" : name;
            }

            return FileCount is > 1 ? $"{FileCount} 个文件" : (FileType ?? string.Empty);
        }
    }

    internal static double ComputePercent(double? progress, long? currentSize, long? totalSize)
    {
        if (progress is { } ratio)
        {
            var normalized = ratio <= 1 ? ratio : ratio / 100.0;
            return Math.Round(Math.Clamp(normalized, 0, 1) * 100, 1);
        }

        if (totalSize is > 0 and var total && currentSize is { } current)
        {
            return Math.Round(Math.Clamp((double)current / total, 0, 1) * 100, 1);
        }

        return 0;
    }

    internal static string FormatSize(long? currentSize, long? totalSize)
        => $"{TransferSize.Format(currentSize ?? 0)} / {TransferSize.Format(totalSize ?? 0)}";
}

/// <summary>传输体积文本（对应逆向的 B/KB/MB/GB 单位表）。</summary>
public static class TransferSize
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB"];

    public static string Format(long bytes)
    {
        var value = (double)Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{value:0} {Units[unit]}" : $"{value:0.##} {Units[unit]}";
    }
}
