using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MiHome.Interconnect.Client;

/// <summary>
/// 设备能力位（<c>capabilities</c>）。
/// <para>
/// 实测 <c>listDevices</c> 每个设备回 9 个位：
/// <c>clipboard / distributedCamera / fileTransfer / hotspot / keyboardMouseShare /
/// networkCollaboration / padExtension / recentApps / sharedDesktop</c>。
/// 早期这里只解析了 7 个，<c>hotspot</c>、<c>networkCollaboration</c>、
/// <c>distributedCamera</c>、<c>padExtension</c> 会被静默丢掉，界面上表现为"功能项缺一块"。
/// </para>
/// </summary>
public sealed record InterconnectCapabilities
{
    public bool FileTransfer { get; init; }

    public bool SharedDesktop { get; init; }

    public bool ScreenMirroring { get; init; }

    public bool KeyboardMouseShare { get; init; }

    public bool Clipboard { get; init; }

    public bool Ring { get; init; }

    public bool RecentApps { get; init; }

    /// <summary>热点直连（<c>hotspot</c>）。</summary>
    public bool Hotspot { get; init; }

    /// <summary>网络协同（<c>networkCollaboration</c>）。</summary>
    public bool NetworkCollaboration { get; init; }

    /// <summary>分布式相机（<c>distributedCamera</c>）。</summary>
    public bool DistributedCamera { get; init; }

    /// <summary>平板扩展（<c>padExtension</c>）。</summary>
    public bool PadExtension { get; init; }

    public bool Any => FileTransfer || SharedDesktop || ScreenMirroring || KeyboardMouseShare ||
        Clipboard || Ring || RecentApps || Hotspot || NetworkCollaboration || DistributedCamera ||
        PadExtension;

    /// <summary>上报为 true 的能力位数量（用于"对方开放了 N 项"这类文案）。</summary>
    public int AvailableCount
    {
        get
        {
            var count = 0;
            foreach (var value in Flags())
            {
                if (value)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public static InterconnectCapabilities FromJson(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return new InterconnectCapabilities();
        }

        return new InterconnectCapabilities
        {
            FileTransfer = JsonHelpers.Bool(obj["fileTransfer"]),
            SharedDesktop = JsonHelpers.Bool(obj["sharedDesktop"]),
            ScreenMirroring = JsonHelpers.Bool(obj["screenMirroring"] ?? obj["mirroring"]),
            KeyboardMouseShare = JsonHelpers.Bool(obj["keyboardMouseShare"]),
            Clipboard = JsonHelpers.Bool(obj["clipboard"] ?? obj["crossDeviceClipboard"]),
            Ring = JsonHelpers.Bool(obj["ring"]),
            RecentApps = JsonHelpers.Bool(obj["recentApps"]),
            Hotspot = JsonHelpers.Bool(obj["hotspot"]),
            NetworkCollaboration = JsonHelpers.Bool(obj["networkCollaboration"]),
            DistributedCamera = JsonHelpers.Bool(obj["distributedCamera"]),
            PadExtension = JsonHelpers.Bool(obj["padExtension"]),
        };
    }

    private IEnumerable<bool> Flags()
    {
        yield return FileTransfer;
        yield return SharedDesktop;
        yield return ScreenMirroring;
        yield return KeyboardMouseShare;
        yield return Clipboard;
        yield return Ring;
        yield return RecentApps;
        yield return Hotspot;
        yield return NetworkCollaboration;
        yield return DistributedCamera;
        yield return PadExtension;
    }
}

/// <summary><c>interconnect.listDevices</c> 返回的设备。</summary>
public sealed class InterconnectDevice
{
    public required string Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string Type { get; init; } = string.Empty;

    public string ModelCode { get; init; } = string.Empty;

    public string ModelName { get; init; } = string.Empty;

    public string MarketName { get; init; } = string.Empty;

    public bool IsGenericName { get; init; }

    public bool IsGenericMarketName { get; init; }

    public bool Online { get; init; }

    public bool Selected { get; init; }

    public bool History { get; init; }

    public bool SameAccount { get; init; }

    public bool InterconnectEligible { get; init; }

    public string UniDid { get; init; } = string.Empty;

    public string BuildRegion { get; init; } = string.Empty;

    public string OsVersion { get; init; } = string.Empty;

    public string ConnectionType { get; init; } = string.Empty;

    public string AvatarUrl { get; init; } = string.Empty;

    public long? LastSeenAt { get; init; }

    /// <summary>设备电量（0–100）；列表没带回来时为 <c>null</c>。</summary>
    public int? BatteryLevel { get; init; }

    /// <summary>是否在充电。</summary>
    public bool Charging { get; init; }

    public InterconnectCapabilities Capabilities { get; init; } = new();

    public IReadOnlyList<string> RecentApps { get; init; } = [];

    public string DisplayName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Name))
            {
                return Name;
            }

            return !string.IsNullOrWhiteSpace(MarketName) ? MarketName : ModelName;
        }
    }

    /// <summary>设备卡片第二行：能力位摘要（以 <c>capabilities</c> 为准）。</summary>
    public string CapabilitiesText
    {
        get
        {
            var parts = new List<string>();
            if (Capabilities.FileTransfer)
            {
                parts.Add("互传");
            }

            if (Capabilities.SharedDesktop || Capabilities.ScreenMirroring)
            {
                parts.Add("投屏");
            }

            if (Capabilities.KeyboardMouseShare)
            {
                parts.Add("键鼠");
            }

            if (Capabilities.Clipboard)
            {
                parts.Add("剪贴板");
            }

            if (Capabilities.Ring)
            {
                parts.Add("响铃");
            }

            if (Capabilities.RecentApps)
            {
                parts.Add("最近应用");
            }

            if (Capabilities.Hotspot)
            {
                parts.Add("热点");
            }

            if (Capabilities.NetworkCollaboration)
            {
                parts.Add("网络协同");
            }

            if (Capabilities.DistributedCamera)
            {
                parts.Add("相机");
            }

            if (Capabilities.PadExtension)
            {
                parts.Add("平板扩展");
            }

            return parts.Count > 0 ? string.Join(" · ", parts) : "—";
        }
    }

    public bool IsOnline => Online;

    public static InterconnectDevice? FromJson(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return null;
        }

        var id = JsonHelpers.String(obj["id"]) ?? JsonHelpers.String(obj["deviceId"]);
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var apps = new List<string>();
        if (obj["recentApps"] is JsonArray appArray)
        {
            foreach (var app in appArray)
            {
                var appId = JsonHelpers.String(app?["appId"] ?? app?["id"]);
                if (!string.IsNullOrWhiteSpace(appId))
                {
                    apps.Add(appId);
                }
            }
        }

        var batteryLevel = JsonHelpers.Int(obj["batteryLevel"]);
        return new InterconnectDevice
        {
            Id = id,
            Name = JsonHelpers.String(obj["name"]) ?? string.Empty,
            Type = JsonHelpers.String(obj["type"]) ?? string.Empty,
            ModelCode = JsonHelpers.String(obj["modelCode"]) ?? string.Empty,
            ModelName = JsonHelpers.String(obj["modelName"]) ?? string.Empty,
            MarketName = JsonHelpers.String(obj["marketName"]) ?? string.Empty,
            IsGenericName = JsonHelpers.Bool(obj["isGenericName"]),
            IsGenericMarketName = JsonHelpers.Bool(obj["isGenericMarketName"]),
            Online = JsonHelpers.Bool(obj["online"]),
            Selected = JsonHelpers.Bool(obj["selected"]),
            History = JsonHelpers.Bool(obj["history"]),
            SameAccount = JsonHelpers.Bool(obj["sameAccount"]),
            InterconnectEligible = JsonHelpers.Bool(obj["interconnectEligible"] ?? obj["eligible"]),
            UniDid = JsonHelpers.String(obj["uniDid"]) ?? string.Empty,
            BuildRegion = JsonHelpers.String(obj["buildRegion"]) ?? string.Empty,
            OsVersion = JsonHelpers.String(obj["osVersion"]) ?? string.Empty,
            ConnectionType = JsonHelpers.String(obj["connectionType"]) ?? string.Empty,
            AvatarUrl = JsonHelpers.String(obj["avatarUrl"]) ?? string.Empty,
            LastSeenAt = JsonHelpers.Long(obj["lastSeenAt"]),
            BatteryLevel = batteryLevel is >= 0 and <= 100 ? batteryLevel : null,
            Charging = JsonHelpers.Bool(obj["charging"])
                || JsonHelpers.Int(obj["powerStatus"]) is > 0,
            Capabilities = InterconnectCapabilities.FromJson(obj["capabilities"]),
            RecentApps = apps,
        };
    }

    public static IReadOnlyList<InterconnectDevice> ListFromJson(JsonNode? node)
    {
        var array = node?["devices"] as JsonArray ?? node as JsonArray;
        if (array is null)
        {
            return [];
        }

        var list = new List<InterconnectDevice>();
        foreach (var item in array)
        {
            var device = FromJson(item);
            if (device is not null)
            {
                list.Add(device);
            }
        }

        return list;
    }
}

/// <summary><c>interconnect.platformStatus</c>。</summary>
public sealed class PlatformStatus
{
    public string Platform { get; init; } = string.Empty;

    public bool NativeHostAvailable { get; init; }

    public string Availability { get; init; } = string.Empty;

    public string ProtocolVersion { get; init; } = string.Empty;

    public string HostVersion { get; init; } = string.Empty;

    public IReadOnlyList<string> SupportedMethods { get; init; } = [];

    public static PlatformStatus FromJson(JsonNode? node) => node is not JsonObject obj
        ? new PlatformStatus()
        : new PlatformStatus
        {
            Platform = JsonHelpers.String(obj["platform"]) ?? string.Empty,
            NativeHostAvailable = JsonHelpers.Bool(obj["nativeHostAvailable"]),
            Availability = JsonHelpers.String(obj["availability"]) ?? string.Empty,
            ProtocolVersion = JsonHelpers.String(obj["protocolVersion"]) ?? string.Empty,
            HostVersion = JsonHelpers.String(obj["hostVersion"]) ?? string.Empty,
            SupportedMethods = JsonHelpers.StringList(obj["supportedMethods"]),
        };
}

/// <summary><c>interconnect.accountStatus</c>。</summary>
public sealed class AccountStatus
{
    /// <summary>空回包或无效字段不能作为已退出登录的依据。</summary>
    public bool HasLoginState { get; init; }

    public bool LoggedIn { get; init; }

    public string Source { get; init; } = string.Empty;

    public bool TokenAvailable { get; init; }

    /// <summary>
    /// 当前小米账号 uid（纯数字串，如 <c>2218394416</c>）。
    /// <para>
    /// XPM 后端从 <c>smartshare.devicepin.getPinnedDevices</c> 的 <c>currentAccountId</c> 取，
    /// 与米家 <c>auth.json</c> 里的 <c>userId</c> 是同一个小米账号的同值；宿主未登录时为空串。
    /// 换过账号的机器上靠它区分「当前这批设备属于哪个账号」。
    /// </para>
    /// </summary>
    public string UserId { get; init; } = string.Empty;

    public static AccountStatus FromJson(JsonNode? node) => node is not JsonObject obj
        ? new AccountStatus()
        : new AccountStatus
        {
            HasLoginState = obj["loggedIn"] is JsonValue state
                && (state.TryGetValue<bool>(out _) || state.TryGetValue<int>(out _)
                    || state.TryGetValue<string>(out var text) && text is "1" or "0" or "true" or "false" or "TRUE" or "FALSE"),
            LoggedIn = JsonHelpers.Bool(obj["loggedIn"]),
            Source = JsonHelpers.String(obj["source"]) ?? string.Empty,
            TokenAvailable = JsonHelpers.Bool(obj["tokenAvailable"]),
            // 原生两种形状都见过：字符串 uid，或直接给数字
            UserId = JsonHelpers.String(obj["userId"]) ?? JsonHelpers.Long(obj["userId"])?.ToString() ?? string.Empty,
        };
}

/// <summary>发送/确认/取消类调用的统一回执。</summary>
public sealed class NativeReceipt
{
    public bool Accepted { get; init; }

    public string? OperationId { get; init; }

    public string? Reason { get; init; }

    public JsonNode? Raw { get; init; }

    public static NativeReceipt FromJson(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return new NativeReceipt { Accepted = false, Reason = "EMPTY_RESPONSE", Raw = node };
        }

        return new NativeReceipt
        {
            Accepted = JsonHelpers.Bool(obj["accepted"]),
            OperationId = JsonHelpers.String(obj["operationId"]),
            Reason = JsonHelpers.String(obj["reason"]),
            Raw = node,
        };
    }
}

/// <summary>传输状态（兼容真实 <c>{count,transfers[]}</c> 与旧 <c>{running,status,progress}</c>）。</summary>
public sealed class FileTransferStatus
{
    public int? Count { get; init; }

    public IReadOnlyList<FileTransferItem> Transfers { get; init; } = [];

    public bool Running { get; init; }

    public string? Status { get; init; }

    public double? Progress { get; init; }

    public static bool IsAcceptableStatus(string? status)
    {
        var normalized = status?.Trim().ToLowerInvariant();
        return normalized is null or "" or "idle" or "cancelled" or "canceled" or "completed"
            or "done" or "success" or "failed" or "rejected" or "timeout";
    }

    public string EffectiveStatus
    {
        get
        {
            if (Transfers.Count > 0)
            {
                var active = Transfers.FirstOrDefault(t => t.IsActive);
                return active?.Status ?? Transfers[0].Status;
            }

            return Status ?? (Transfers.Count > 0 ? "running" : "idle");
        }
    }

    /// <summary>
    /// 真实形状按 deviceId 过滤（旧形状没有 transfers 时退化为全局判定）。
    /// 已完成/失败条目不会被原生清空，所以不能只看 <see cref="Count"/>。
    /// </summary>
    public bool IsBusyFor(string? deviceId)
    {
        if (Transfers.Count == 0)
        {
            return !IsAcceptableStatus(Status);
        }

        foreach (var item in Transfers)
        {
            if (!item.IsActive)
            {
                continue;
            }

            if (deviceId is null || item.DeviceId is null ||
                MiHome.Interconnect.Protocol.DeviceIdCodec.AreEquivalent(item.DeviceId, deviceId) ||
                string.Equals(item.DeviceId, deviceId, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary><c>getFileTransferStatus.transfers[]</c> 的一项。</summary>
public sealed class FileTransferItem
{
    public string? OperationId { get; init; }

    public string? DeviceId { get; init; }

    public string? Direction { get; init; }

    public string Status { get; init; } = "idle";

    public double? Progress { get; init; }

    public long? CurrentSize { get; init; }

    public long? TotalSize { get; init; }

    public int? FileCount { get; init; }

    public string? FileType { get; init; }

    public string? FileName { get; init; }

    public string ThumbnailData { get; init; } = string.Empty;

    public string? Message { get; init; }

    public bool IsActive => Status.Trim().ToLowerInvariant() is "running" or "transferring" or "waiting" or "connecting";

    public string TitleText => string.IsNullOrWhiteSpace(FileName)
        ? (FileCount is > 1 ? $"{FileCount} 个文件" : (FileType ?? "文件"))
        : (FileCount is > 1 ? $"{FileName} 等 {FileCount} 个文件" : FileName);

    public double Percent => TransferProgress.ComputePercent(Progress, CurrentSize, TotalSize);

    public string SizeText => TransferProgress.FormatSize(CurrentSize, TotalSize);
}

/// <summary><c>interconnect.transferProgress</c> 事件（归一化后）。</summary>
public sealed class TransferProgress
{
    public string? OperationId { get; init; }

    public string? NativeTaskId { get; init; }

    public string? DeviceId { get; init; }

    public string Direction { get; init; } = "send";

    public string Status { get; init; } = "running";

    public double? Progress { get; init; }

    public long? CurrentSize { get; init; }

    public long? TotalSize { get; init; }

    public int? FileCount { get; init; }

    public string? FileName { get; init; }

    public string? FileType { get; init; }

    public string ThumbnailData { get; init; } = string.Empty;

    public string? Error { get; init; }

    public string? Message { get; init; }

    public bool IsActive => Status.Trim().ToLowerInvariant() is "running" or "transferring" or "waiting" or "connecting";

    public double Percent => ComputePercent(Progress, CurrentSize, TotalSize);

    public string SizeText => FormatSize(CurrentSize, TotalSize);

    public string TitleText => string.IsNullOrWhiteSpace(FileName)
        ? (FileCount is > 1 ? $"{FileCount} 个文件" : string.Empty)
        : (FileCount is > 1 ? $"{FileName} 等 {FileCount} 个文件" : FileName);

    public TransferProgress With(string? operationId = null, string? deviceId = null, long? totalSize = null,
        string? nativeTaskId = null, string? fileName = null, int? fileCount = null)
        => new()
        {
            OperationId = operationId ?? OperationId,
            NativeTaskId = nativeTaskId ?? NativeTaskId,
            DeviceId = deviceId ?? DeviceId,
            Direction = Direction,
            Status = Status,
            Progress = Progress,
            CurrentSize = CurrentSize,
            TotalSize = totalSize ?? TotalSize,
            FileCount = fileCount ?? FileCount,
            FileName = fileName ?? FileName,
            FileType = FileType,
            ThumbnailData = ThumbnailData,
            Error = Error,
            Message = Message,
        };

    internal static double ComputePercent(double? progress, long? current, long? total)
    {
        if (progress is > 0)
        {
            return Math.Clamp(progress.Value, 0, 1);
        }

        if (current is > 0 && total is > 0)
        {
            return Math.Clamp((double)current.Value / total.Value, 0, 1);
        }

        return 0;
    }

    internal static string FormatSize(long? current, long? total)
    {
        if (current is null && total is null)
        {
            return string.Empty;
        }

        return total is > 0
            ? $"{FormatBytes(current ?? 0)} / {FormatBytes(total.Value)}"
            : FormatBytes(current ?? 0);
    }

    private static string FormatBytes(long bytes)
    {
        const double kb = 1024;
        var value = (double)Math.Max(0, bytes);
        if (value < kb)
        {
            return $"{value:0} B";
        }

        if (value < kb * kb)
        {
            return $"{value / kb:0.0} KB";
        }

        if (value < kb * kb * kb)
        {
            return $"{value / (kb * kb):0.0} MB";
        }

        return $"{value / (kb * kb * kb):0.0} GB";
    }
}

/// <summary><c>interconnect.transferArrived</c>。</summary>
public sealed class TransferArrival
{
    public string OperationId { get; init; } = string.Empty;

    public string? DeviceId { get; init; }

    public string? FileName { get; init; }

    public int FileCount { get; init; }

    public IReadOnlyList<TransferFile> Files { get; init; } = [];

    public string FileNamesText => Files.Count > 0
        ? string.Join("、", Files.Select(f => f.FileName).Where(n => !string.IsNullOrWhiteSpace(n)))
        : (FileName ?? (FileCount > 1 ? $"{FileCount} 个文件" : "文件"));
}

/// <summary><c>transferArrived.files[]</c>。</summary>
public sealed class TransferFile
{
    public string? FileName { get; init; }

    public string? FilePath { get; init; }

    public long? FileSize { get; init; }

    public string? FileType { get; init; }
}

/// <summary>热点事件（<c>transferHotspotConfirmRequired</c> / <c>transferHotspotConnectResult</c>）。</summary>
public sealed class HotspotTransferEvent
{
    public string OperationId { get; init; } = string.Empty;

    public string? DeviceId { get; init; }

    public string? Role { get; init; }

    public bool? Success { get; init; }

    public string? Error { get; init; }
}

/// <summary>共享桌面状态。</summary>
public sealed class SharedDesktopStatus
{
    public string Status { get; init; } = "closed";

    public string? Reason { get; init; }

    public bool IsConnected => Status is "open" or "active";

    public static SharedDesktopStatus FromJson(JsonNode? node) => node is not JsonObject obj
        ? new SharedDesktopStatus()
        : new SharedDesktopStatus
        {
            Status = JsonHelpers.String(obj["status"]) ?? "closed",
            Reason = JsonHelpers.String(obj["reason"]),
        };
}

/// <summary>
/// <c>nativeError</c> 事件：原生侧业务失败（不是 JSON-RPC 错误，<c>openSharedDesktop</c> 照样
/// 回 <c>accepted:true</c>，失败是几秒后单独推过来的）。
/// <para>
/// 实测载荷：<c>{code, deviceId, message, operationId, recoverable}</c>。典型一条：
/// <c>{"code":"NATIVE_OPERATION_FAILED","message":"Session preempt failed, concurrent business conflict"}</c>
/// ——意思是 PC 侧上一轮投屏会话没释放，本轮抢占超时（10 秒）后放弃，界面上表现为
/// 「点了没反应，过一会儿弹一句设备正忙」。
/// </para>
/// </summary>
public sealed class NativeError
{
    public string Code { get; init; } = string.Empty;

    public string? Message { get; init; }

    public string? DeviceId { get; init; }

    public string? OperationId { get; init; }

    public bool Recoverable { get; init; }

    /// <summary>本端（电脑侧）上一轮会话没释放，抢不到投屏资源。</summary>
    public bool IsSessionConflict =>
        Message is { Length: > 0 } message &&
        message.Contains("concurrent business conflict", StringComparison.OrdinalIgnoreCase);

    /// <summary>设备本身正在连接，重复请求被拒。</summary>
    public bool IsAlreadyConnecting =>
        Message is { Length: > 0 } message &&
        message.Contains("already connecting", StringComparison.OrdinalIgnoreCase);

    /// <summary>手机侧的共享桌面开关没打开。</summary>
    public bool IsRemoteSwitchOff =>
        Message is { Length: > 0 } message &&
        message.Contains("switch is off", StringComparison.OrdinalIgnoreCase);

    public static NativeError FromJson(JsonNode? node) => node is not JsonObject obj
        ? new NativeError()
        : new NativeError
        {
            Code = JsonHelpers.String(obj["code"]) ?? string.Empty,
            Message = JsonHelpers.String(obj["message"]),
            DeviceId = JsonHelpers.String(obj["deviceId"]),
            OperationId = JsonHelpers.String(obj["operationId"]),
            Recoverable = JsonHelpers.Bool(obj["recoverable"]),
        };
}

/// <summary><c>getFeatureSettings</c>（原生实测只有 5 项）。</summary>
public sealed class FeatureSettings
{
    public bool CrossDeviceClipboardEnabled { get; init; }

    public string DownloadPath { get; init; } = string.Empty;

    public string FileTransferSaveDirectory { get; init; } = string.Empty;

    public bool SharedDesktopAutoHideControls { get; init; }

    public bool UserExperienceProgramEnabled { get; init; }

    /// <summary>妙享桌面：投屏时是否在任务栏显示入口（XPM <c>desktop.getTaskbarSwitch</c>）。</summary>
    public bool SharedDesktopTaskbarEntryEnabled { get; init; }

    /// <summary>原生「打开剪贴板」快捷键（XPM <c>relayBox.clipboardSync.getShortcutKey{state:10}</c>）。</summary>
    public string ClipboardShortcut { get; init; } = string.Empty;

    /// <summary>妙享桌面返回上级快捷键（XPM <c>desktop.getShortcutKey{state:1}</c>）。</summary>
    public string SharedDesktopBackShortcut { get; init; } = string.Empty;

    /// <summary>妙享桌面回到桌面快捷键（<c>state:2</c>）。</summary>
    public string SharedDesktopHomeShortcut { get; init; } = string.Empty;

    /// <summary>妙享桌面最近任务快捷键（<c>state:3</c>）。</summary>
    public string SharedDesktopRecentShortcut { get; init; } = string.Empty;

    /// <summary>妙享桌面：是否优先走局域网互联（XPM <c>desktop.getCanSupportWlan</c>）。</summary>
    public bool SharedDesktopWlanPreferred { get; init; }

    /// <summary>妙享桌面：投屏窗口是否显示标题栏（XPM <c>desktop.getTitleState</c>）。</summary>
    public bool SharedDesktopTitleVisible { get; init; } = true;

    public static FeatureSettings FromJson(JsonNode? node)
    {
        var settings = node?["settings"] as JsonObject ?? node as JsonObject;
        return new FeatureSettings
        {
            CrossDeviceClipboardEnabled = JsonHelpers.Bool(settings?["crossDeviceClipboardEnabled"]),
            DownloadPath = JsonHelpers.String(settings?["downloadPath"]) ?? string.Empty,
            FileTransferSaveDirectory = JsonHelpers.String(settings?["fileTransferSaveDirectory"]) ?? string.Empty,
            SharedDesktopAutoHideControls = JsonHelpers.Bool(settings?["sharedDesktopAutoHideControls"]),
            UserExperienceProgramEnabled = JsonHelpers.Bool(settings?["userExperienceProgramEnabled"]),
            SharedDesktopTaskbarEntryEnabled = JsonHelpers.Bool(settings?["sharedDesktopTaskbarEntryEnabled"]),
            ClipboardShortcut = JsonHelpers.String(settings?["clipboardShortcut"]) ?? string.Empty,
            SharedDesktopBackShortcut = JsonHelpers.String(settings?["sharedDesktopBackShortcut"]) ?? string.Empty,
            SharedDesktopHomeShortcut = JsonHelpers.String(settings?["sharedDesktopHomeShortcut"]) ?? string.Empty,
            SharedDesktopRecentShortcut = JsonHelpers.String(settings?["sharedDesktopRecentShortcut"]) ?? string.Empty,
            SharedDesktopWlanPreferred = JsonHelpers.Bool(settings?["sharedDesktopWlanPreferred"]),
            SharedDesktopTitleVisible = settings?["sharedDesktopTitleVisible"] is null
                || JsonHelpers.Bool(settings?["sharedDesktopTitleVisible"]),
        };
    }
}

/// <summary>设备电量（XPM <c>deviceInfo.getDeviceBatteryLevel</c> / <c>phoneBatteryLevelResult</c>）。</summary>
public sealed record DeviceBattery
{
    public string DeviceId { get; init; } = string.Empty;

    /// <summary>电量百分比；宿主没给或数值非法时为 <c>null</c>。</summary>
    public int? Level { get; init; }

    public bool Charging { get; init; }

    /// <summary>界面文案：未知电量 / 86% / 86%（充电中）。</summary>
    public string Text => Level is null
        ? (Charging ? "充电中" : "电量未知")
        : Charging ? $"电量 {Level}%（充电中）" : $"电量 {Level}%";

    public static DeviceBattery? FromJson(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return null;
        }

        var deviceId = JsonHelpers.String(obj["deviceId"]) ?? JsonHelpers.String(obj["idhash"]);
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return null;
        }

        var level = JsonHelpers.Int(obj["batteryLevel"]);
        return new DeviceBattery
        {
            DeviceId = deviceId,
            Level = level is >= 0 and <= 100 ? level : null,
            Charging = JsonHelpers.Bool(obj["charging"]),
        };
    }
}

/// <summary>
/// 响铃查找状态（XPM <c>deviceRing.event.updateDeviceRingStatus</c>）。
/// <para>
/// <c>status</c>：<c>idle / sendingRing / ringing / sendingStop / failed / unknown</c>。
/// </para>
/// </summary>
public sealed record RingStatus
{
    public string DeviceId { get; init; } = string.Empty;

    public string Status { get; init; } = string.Empty;

    public string? Error { get; init; }

    public bool IsRinging => Status is "sendingRing" or "ringing" or "sendingStop";

    public static RingStatus FromJson(JsonNode? node) => new()
    {
        DeviceId = JsonHelpers.String(node?["deviceId"]) ?? string.Empty,
        Status = JsonHelpers.String(node?["status"]) ?? "unknown",
        Error = JsonHelpers.String(node?["error"]),
    };
}

/// <summary>
/// <c>addDeviceQrStatusChanged</c> 事件（扫码添加设备的状态机）。
/// <para>
/// 载荷实测/逆向形状：<c>{sessionId, status, expiresAt?, qr?{kind,value}, deviceId?, device?{id,name},
/// error?{code,message}}</c>；<c>status</c> 取值
/// <c>waiting / scanned / confirming / success / expired / cancelled / failed</c>。
/// </para>
/// </summary>
public sealed record AddDeviceQrStatus
{
    public string SessionId { get; init; } = string.Empty;

    public string Status { get; init; } = string.Empty;

    public long? ExpiresAt { get; init; }

    /// <summary>事件里带新二维码时才有（过期自动换码）。</summary>
    public string? QrKind { get; init; }

    public string? QrValue { get; init; }

    public string? DeviceId { get; init; }

    public string? DeviceName { get; init; }

    public string? ErrorCode { get; init; }

    public string? ErrorMessage { get; init; }

    /// <summary>流程是否已结束（success / cancelled / expired / failed）。</summary>
    public bool IsTerminal => Status.ToLowerInvariant() is "success" or "cancelled" or "expired" or "failed";

    public bool IsSuccess => string.Equals(Status, "success", StringComparison.OrdinalIgnoreCase);

    public static AddDeviceQrStatus FromJson(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return new AddDeviceQrStatus();
        }

        var qr = obj["qr"] as JsonObject;
        var device = obj["device"] as JsonObject;
        var error = obj["error"] as JsonObject;

        return new AddDeviceQrStatus
        {
            SessionId = JsonHelpers.String(obj["sessionId"]) ?? string.Empty,
            Status = JsonHelpers.String(obj["status"]) ?? string.Empty,
            ExpiresAt = JsonHelpers.Long(obj["expiresAt"]),
            QrKind = JsonHelpers.String(qr?["kind"]),
            QrValue = JsonHelpers.String(qr?["value"]),
            // 成功时 id 可能在顶层 deviceId，也可能在 device.id
            DeviceId = JsonHelpers.String(obj["deviceId"]) ?? JsonHelpers.String(device?["id"]),
            DeviceName = JsonHelpers.String(device?["name"]) ?? JsonHelpers.String(device?["marketName"]),
            ErrorCode = JsonHelpers.String(error?["code"]),
            ErrorMessage = JsonHelpers.String(error?["message"]),
        };
    }
}

/// <summary>扫码添加设备的会话。</summary>
public sealed class AddDeviceQrSession
{
    public string SessionId { get; init; } = string.Empty;

    public long? ExpiresAt { get; init; }

    public int? RefreshAfterMs { get; init; }

    public string QrKind { get; init; } = string.Empty;

    public string QrValue { get; init; } = string.Empty;

    public static AddDeviceQrSession FromJson(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return new AddDeviceQrSession();
        }

        var qr = obj["qr"] as JsonObject;
        return new AddDeviceQrSession
        {
            SessionId = JsonHelpers.String(obj["sessionId"]) ?? string.Empty,
            ExpiresAt = JsonHelpers.Long(obj["expiresAt"]),
            RefreshAfterMs = JsonHelpers.Int(obj["refreshAfterMs"]),
            QrKind = JsonHelpers.String(qr?["kind"]) ?? string.Empty,
            QrValue = JsonHelpers.String(qr?["value"]) ?? string.Empty,
        };
    }
}

/// <summary>
/// <c>getRecentApps</c> 的一条最近应用（实测：<c>{id,name,packageName,iconUrl}</c>）。
/// <para>
/// <c>iconUrl</c> 实际是**裸 base64（PNG）**，不是 URL；渲染侧要自己拼 <c>data:</c> 或解码成位图。
/// </para>
/// </summary>
public sealed record RecentApp
{
    public required string Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string PackageName { get; init; } = string.Empty;

    public string? IconBase64 { get; init; }

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Id : Name;

    public static IReadOnlyList<RecentApp> ListFromJson(JsonNode? payload)
    {
        var apps = payload as JsonArray ?? payload?["apps"] as JsonArray;
        if (apps is null)
        {
            return [];
        }

        var list = new List<RecentApp>(apps.Count);
        foreach (var item in apps)
        {
            if (item is not JsonObject obj)
            {
                // 宽松：也接受裸 id 字符串数组
                var text = JsonHelpers.String(item);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    list.Add(new RecentApp { Id = text });
                }

                continue;
            }

            var id = JsonHelpers.String(obj["id"]) ?? JsonHelpers.String(obj["appId"]);
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            list.Add(new RecentApp
            {
                Id = id,
                Name = JsonHelpers.String(obj["name"]) ?? string.Empty,
                PackageName = JsonHelpers.String(obj["packageName"]) ?? string.Empty,
                IconBase64 = JsonHelpers.String(obj["iconUrl"]),
            });
        }

        return list;
    }
}

/// <summary><c>recentAppsChanged</c> 事件载荷：<c>{deviceId, apps[]}</c>。</summary>
public sealed record RecentAppsChange
{
    public string DeviceId { get; init; } = string.Empty;

    public IReadOnlyList<RecentApp> Apps { get; init; } = [];

    public static RecentAppsChange FromJson(JsonNode? payload)
        => new()
        {
            DeviceId = JsonHelpers.String(payload?["deviceId"]) ?? string.Empty,
            Apps = RecentApp.ListFromJson(payload?["apps"]),
        };
}

/// <summary>
/// <c>checkEnv</c> 的环境自检结果（实测：<c>{accountLoggedIn,wifiEnabled,bluetoothEnabled,
/// interconnectEnabled,allReady,fixedItems[]}</c>）。
/// </summary>
public sealed record CheckEnvStatus
{
    public bool AccountLoggedIn { get; init; }

    public bool WifiEnabled { get; init; }

    public bool BluetoothEnabled { get; init; }

    public bool InterconnectEnabled { get; init; }

    public bool AllReady { get; init; }

    public IReadOnlyList<string> FixedItems { get; init; } = [];

    public static CheckEnvStatus FromJson(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return new CheckEnvStatus();
        }

        return new CheckEnvStatus
        {
            AccountLoggedIn = JsonHelpers.Bool(obj["accountLoggedIn"]),
            WifiEnabled = JsonHelpers.Bool(obj["wifiEnabled"]),
            BluetoothEnabled = JsonHelpers.Bool(obj["bluetoothEnabled"]),
            InterconnectEnabled = JsonHelpers.Bool(obj["interconnectEnabled"]),
            AllReady = JsonHelpers.Bool(obj["allReady"]),
            FixedItems = JsonHelpers.StringList(obj["fixedItems"]),
        };
    }
}

/// <summary>
/// <c>getNetworkStatus</c>（实测：<c>{connected,networkType,lanAvailable,hotspotActive}</c>）。
/// </summary>
public sealed record NetworkStatus
{
    public bool Connected { get; init; }

    public string NetworkType { get; init; } = string.Empty;

    public bool LanAvailable { get; init; }

    public bool HotspotActive { get; init; }

    public static NetworkStatus FromJson(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return new NetworkStatus();
        }

        return new NetworkStatus
        {
            Connected = JsonHelpers.Bool(obj["connected"]),
            NetworkType = JsonHelpers.String(obj["networkType"]) ?? string.Empty,
            LanAvailable = JsonHelpers.Bool(obj["lanAvailable"]),
            HotspotActive = JsonHelpers.Bool(obj["hotspotActive"]),
        };
    }
}

/// <summary>
/// 隐私协议回执（<c>acceptPrivacyConsent</c> / <c>withdrawPrivacyConsent</c>）。
/// 原生只在明确拒绝时回 <c>accepted:false</c> + <c>reason</c>。
/// </summary>
public sealed record ConsentResult
{
    public bool Accepted { get; init; } = true;

    public string? Reason { get; init; }

    public static ConsentResult FromJson(JsonNode? node)
        => new()
        {
            Accepted = node?["accepted"] is null || JsonHelpers.Bool(node["accepted"]),
            Reason = JsonHelpers.String(node?["reason"]),
        };
}

/// <summary>共用的 JsonNode 读取工具（不抛异常，宽容原生旧形状）。</summary>
internal static class JsonHelpers
{
    public static string? String(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<string>(out var text))
        {
            return text;
        }

        return null;
    }

    public static bool Bool(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return false;
        }

        if (value.TryGetValue<bool>(out var flag))
        {
            return flag;
        }

        if (value.TryGetValue<int>(out var number))
        {
            return number != 0;
        }

        if (value.TryGetValue<string>(out var text))
        {
            return text is "1" or "true" or "TRUE";
        }

        return false;
    }

    public static int? Int(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<int>(out var number))
        {
            return number;
        }

        if (value.TryGetValue<double>(out var real))
        {
            return (int)real;
        }

        return value.TryGetValue<string>(out var text) && int.TryParse(text, out var parsed) ? parsed : null;
    }

    public static long? Long(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<long>(out var number))
        {
            return number;
        }

        if (value.TryGetValue<int>(out var small))
        {
            return small;
        }

        if (value.TryGetValue<decimal>(out var precise))
        {
            return (long)precise;
        }

        if (value.TryGetValue<double>(out var real))
        {
            return (long)real;
        }

        return value.TryGetValue<string>(out var text) && long.TryParse(text, out var parsed) ? parsed : null;
    }

    public static double? Double(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<double>(out var number))
        {
            return number;
        }

        if (value.TryGetValue<int>(out var small))
        {
            return small;
        }

        if (value.TryGetValue<long>(out var large))
        {
            return large;
        }

        if (value.TryGetValue<decimal>(out var precise))
        {
            return (double)precise;
        }

        return value.TryGetValue<string>(out var text) && double.TryParse(text, out var parsed) ? parsed : null;
    }

    public static IReadOnlyList<string> StringList(JsonNode? node)
    {
        if (node is not JsonArray array)
        {
            return [];
        }

        var list = new List<string>();
        foreach (var item in array)
        {
            var text = String(item);
            if (!string.IsNullOrWhiteSpace(text))
            {
                list.Add(text);
            }
        }

        return list;
    }

    public static T? TryDeserialize<T>(JsonNode? node) where T : class
    {
        if (node is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(node.ToJsonString());
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
