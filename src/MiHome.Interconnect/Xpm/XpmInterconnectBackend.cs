using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;

namespace MiHome.Interconnect.Xpm;

/// <summary>互联后端：未连接 / 小米电脑管家（MiSmartShareHost）/ 小米互联服务原生宿主（MiPcContinuity）。</summary>
public enum InterconnectBackend
{
    None,
    Xpm,
    HyperConnect,
}

/// <summary>XPM 宿主 <c>midrop.taskArrived</c> 里带的接收参数（<c>receiveTask</c> 要用）。</summary>
public sealed record XpmPendingReceive(int TaskId, string DeviceId, int FileCount, int Nounce, int Channel);

/// <summary>
/// 把互联的 JSON-RPC 方法面翻译到小米电脑管家的 SmartShare RPC（XPM 后端）。
/// <para>
/// 只映射 <c>MiSmartShareHost</c> 真实实现的方法（6.0.0.39 逐条实测）；其余一律抛
/// <see cref="InterconnectErrors.MethodNotFound"/>，由 <c>InterconnectClient</c> 的宽容路径
/// 翻译成「后端不支持」，绝不伪造成功。
/// </para>
/// <para>
/// 设备有两套 ID：<c>deviceCenter</c> / <c>connection</c> / <c>desktop</c> 用 8 位十六进制 idhash
/// （<c>D367017C</c>），<c>midrop</c> 的收发任务用宿主内的 <c>uint id</c>（十进制）。
/// 发送 / 取消时用 <c>getCachedDeviceList</c> 把 idhash 换成 <c>id</c>。
/// </para>
/// </summary>
public sealed class XpmInterconnectCaller(IXpmSmartShareClient client, Action<string>? log = null)
    : IInterconnectCaller
{
    private const string GetCachedDeviceList = "smartshare.midrop.getCachedDeviceList";
    private const string TaskStatusGet = "smartshare.midrop.task.status.get";
    private const string TaskProgressGet = "smartshare.midrop.task.progress.get";
    private const string DiscoveryStatus = "smartshare.midrop.getDeviceDiscoveryStatus";
    private const string SwitchDiscoveryStatus = "smartshare.midrop.switchDeviceDiscoveryStatus";
    private const string StartRinging = "smartshare.deviceRing.startRingingDevice";
    private const string StopRinging = "smartshare.deviceRing.stopRingingDevice";
    private const string DeviceBatteryLevel = "smartshare.deviceInfo.getDeviceBatteryLevel";
    private const string TaskbarSwitchGet = "smartshare.desktop.getTaskbarSwitch";
    private const string TaskbarSwitchSet = "smartshare.desktop.setTaskbarSwitch";
    private const string ClipboardShortcutGet = "smartshare.relayBox.clipboardSync.getShortcutKey";
    private const string ClipboardShortcutSet = "smartshare.relayBox.clipboardSync.updateShortcutKey";
    private const string ClipboardShortcutCheck = "smartshare.relayBox.clipboardSync.checkShortcut";
    private const string DesktopShortcutGet = "smartshare.desktop.getShortcutKey";
    private const string DesktopShortcutSet = "smartshare.desktop.updateShortcutKey";
    private const string DesktopShortcutCheck = "smartshare.desktop.checkShortcut";
    private const string DesktopShortcutsReset = "smartshare.desktop.resetShortcuts";
    private const string DesktopWlanGet = "smartshare.desktop.getCanSupportWlan";
    private const string DesktopWlanSet = "smartshare.desktop.setCanSupportWlan";
    private const string DesktopTitleGet = "smartshare.desktop.getTitleState";
    private const string DesktopTitleSet = "smartshare.desktop.setTitleState";
    private const string OpenReceiveFolder = "smartshare.midrop.downloadFileExplorer";
    private const string DownloadFolderGet = "smartshare.midrop.getDownloadFolder";
    private const string DownloadFolderSet = "smartshare.midrop.setDownloadFolder";
    private const string DeviceNameGet = "smartshare.midrop.getDeviceName";
    private const string DeviceNameSet = "smartshare.midrop.setDeviceName";

    /// <summary>原生「打开剪贴板面板」快捷键的状态槽位（妙享桌面用 1/2/3）。</summary>
    private const int ClipboardShortcutState = 10;

    /// <summary>1 TB：超过这个量级的「总大小」一定是未初始化值，不采信。</summary>
    private const long PlausibleSizeLimit = 1_099_511_627_776L;

    /// <summary><c>devicepin.getPinnedDevices</c> 的缓存窗口：置顶设备只在用户切换时变，30 秒够用。</summary>
    private static readonly TimeSpan PinnedCacheWindow = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, XpmPendingReceive> _pendingReceives =
        new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, string> _taskDirection = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _taskDevice = new(StringComparer.Ordinal);

    private string? _selectedDeviceId;
    private string? _lastDesktopDeviceId;
    private string? _pinnedDeviceId;
    private DateTimeOffset _pinnedCheckedAt = DateTimeOffset.MinValue;

    /// <summary>宿主没有 <c>midrop.task.progress.get</c> 时只记一次，之后不再每轮白打一次往返。</summary>
    private bool _progressUnavailable;

    /// <summary>XPM 宿主真实提供的能力所对应的互联方法（其余一律不支持）。</summary>
    public static readonly IReadOnlyList<string> SupportedMethods =
    [
        InterconnectMethods.Ping,
        InterconnectMethods.GetPlatformStatus,
        InterconnectMethods.ListDevices,
        InterconnectMethods.GetAccountStatus,
        InterconnectMethods.SwitchDevice,
        InterconnectMethods.GetFileTransferStatus,
        InterconnectMethods.SendFileTransfer,
        InterconnectMethods.CancelFileTransfer,
        InterconnectMethods.RespondToTransfer,
        InterconnectMethods.CancelReceiveTransfer,
        InterconnectMethods.RefreshFileTransferDiscovery,
        InterconnectMethods.RingDevice,
        InterconnectMethods.StopRing,
        InterconnectMethods.GetDeviceBatteryLevel,
        InterconnectMethods.OpenFileTransferFolder,
        InterconnectMethods.GetFileTransferFolder,
        InterconnectMethods.SetFileTransferFolder,
        InterconnectMethods.GetLocalDeviceName,
        InterconnectMethods.SetLocalDeviceName,
        InterconnectMethods.ResetSharedDesktopShortcuts,
        InterconnectMethods.OpenSharedDesktop,
        InterconnectMethods.GetSharedDesktopStatus,
        InterconnectMethods.DisconnectSharedDesktop,
        InterconnectMethods.GetFeatureSettings,
        InterconnectMethods.SetFeatureSetting,
    ];

    public async Task<JsonNode?> CallAsync(
        string method,
        JsonObject? parameters,
        int? timeoutMs,
        CancellationToken cancellationToken)
    {
        return method switch
        {
            InterconnectMethods.Ping => Ping(parameters),
            InterconnectMethods.GetPlatformStatus => PlatformStatus(),
            InterconnectMethods.ListDevices => await ListDevicesAsync(cancellationToken).ConfigureAwait(false),
            InterconnectMethods.GetAccountStatus => await AccountAsync(cancellationToken).ConfigureAwait(false),
            InterconnectMethods.SwitchDevice => await SwitchDeviceAsync(parameters, cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.GetFileTransferStatus => await FileTransferStatusAsync(cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.SendFileTransfer => await SendAsync(parameters, cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.CancelFileTransfer => await CancelAsync(parameters, cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.RespondToTransfer => await RespondAsync(parameters, cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.CancelReceiveTransfer => await RespondAsync(
                WithAccept(parameters, accept: false), cancellationToken).ConfigureAwait(false),
            InterconnectMethods.RefreshFileTransferDiscovery => await RefreshDiscoveryAsync(cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.RingDevice => await RingAsync(parameters, ring: true, cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.StopRing => await RingAsync(parameters, ring: false, cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.GetDeviceBatteryLevel => await DeviceBatteryAsync(parameters, cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.OpenFileTransferFolder => await OpenFileTransferFolderAsync(cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.GetFileTransferFolder => await GetFileTransferFolderAsync(cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.SetFileTransferFolder => await SetFileTransferFolderAsync(parameters, cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.GetLocalDeviceName => await GetLocalDeviceNameAsync(cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.SetLocalDeviceName => await SetLocalDeviceNameAsync(parameters, cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.ResetSharedDesktopShortcuts => await ResetSharedDesktopShortcutsAsync(
                cancellationToken).ConfigureAwait(false),
            InterconnectMethods.OpenSharedDesktop => await OpenSharedDesktopAsync(parameters, cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.GetSharedDesktopStatus => await SharedDesktopStatusAsync(cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.DisconnectSharedDesktop => await DisconnectSharedDesktopAsync(parameters,
                cancellationToken).ConfigureAwait(false),
            InterconnectMethods.GetFeatureSettings => await FeatureSettingsAsync(cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.SetFeatureSetting => await SetFeatureAsync(parameters, cancellationToken)
                .ConfigureAwait(false),
            _ => throw new InterconnectException(
                InterconnectErrors.MethodNotFound,
                $"XPM 后端未提供 {method}"),
        };
    }

    private static JsonObject Ping(JsonObject? parameters)
        => new()
        {
            ["clientTs"] = parameters?["clientTs"]?.DeepClone(),
            ["ts"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ["backend"] = "xpm",
        };

    /// <summary>
    /// 平台状态：自报 <see cref="SupportedMethods"/>，让 <c>InterconnectClient</c> 把其余方法
    /// 直接判定为「后端不支持」，不去白发一轮调用。
    /// </summary>
    private static JsonObject PlatformStatus()
    {
        var methods = new JsonArray();
        foreach (var method in SupportedMethods)
        {
            methods.Add(JsonValue.Create(method));
        }

        return new JsonObject
        {
            ["protocolVersion"] = InterconnectProtocol.ProtocolVersion,
            ["hostVersion"] = "xiaomipcmanager/mi-smart-share-host",
            ["supportedMethods"] = methods,
        };
    }

    private async Task<JsonNode?> ListDevicesAsync(CancellationToken cancellationToken)
    {
        var data = await client.InvokeAsync(
            "smartshare.deviceCenter.getDeviceList", null, null, cancellationToken).ConfigureAwait(false);
        var selected = _selectedDeviceId ?? await PinnedDeviceIdAsync(cancellationToken).ConfigureAwait(false);
        return new JsonObject { ["devices"] = MapDevices(data, selected) };
    }

    /// <summary>
    /// 「当前设备」取当前账号置顶的第一台（<c>devicepin.getPinnedDevices</c>）；
    /// 未登录 / 取不到时回落本地选择。
    /// <para>
    /// 结果（含「没有置顶设备」这个空结果）按 <see cref="PinnedCacheWindow"/> 缓存：
    /// 宿主侧只有用户切换设备时才变，跟着设备列表刷新反复去问没有意义——
    /// 之前只缓存非空结果，没有置顶设备时每次刷新设备列表都会多打一轮
    /// <c>getPinnedDevices</c>（实测一秒一次）。
    /// </para>
    /// </summary>
    private async Task<string?> PinnedDeviceIdAsync(CancellationToken cancellationToken)
    {
        if (DateTimeOffset.UtcNow - _pinnedCheckedAt < PinnedCacheWindow)
        {
            return _pinnedDeviceId;
        }

        _pinnedCheckedAt = DateTimeOffset.UtcNow;
        try
        {
            var data = await client.InvokeAsync(
                "smartshare.devicepin.getPinnedDevices", null, null, cancellationToken).ConfigureAwait(false);
            var current = Text(data?["currentAccountId"]);
            if (data?["accounts"] is JsonArray accounts)
            {
                foreach (var account in accounts)
                {
                    if (current is not null
                        && !string.Equals(Text(account?["accountId"]), current, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (account?["devices"] is JsonArray devices && devices.Count > 0)
                    {
                        _pinnedDeviceId = Text(devices[0]?["deviceId"]);
                        return _pinnedDeviceId;
                    }
                }
            }

            _pinnedDeviceId = null;
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.AccountRequired)
        {
            _pinnedDeviceId = null;
        }
        catch (InterconnectException ex)
        {
            log?.Invoke($"XPM 置顶设备读取失败：{ex.Message}");
        }

        return _pinnedDeviceId;
    }

    /// <summary>把 <c>deviceCenter.getDeviceList</c> 的 <c>devices[]</c> 翻译成互联的设备形状。</summary>
    public static JsonArray MapDevices(JsonNode? data, string? selectedId = null)
    {
        var devices = new JsonArray();
        if (data?["devices"] is not JsonArray source)
        {
            return devices;
        }

        foreach (var item in source)
        {
            // deviceCenter 的 deviceId 是字符串；事件载荷里偶尔是数字，两种都收。
            var id = Text(item?["deviceId"]) ?? Text(item?["idhash"]);
            if (id is not { Length: > 0 })
            {
                continue;
            }

            var features = item?["displayedFeatures"];
            var miDrop = Bool(features?["miDropAvailable"]) || Bool(item?["miDropAvailable"]);
            var mirror = Bool(features?["mirror"]);
            var padMirror = Bool(features?["padMirror"]);
            var online = !Bool(item?["offline"]);
            var sameAccount = Bool(item?["sameAccount"]);

            devices.Add(new JsonObject
            {
                ["id"] = id,
                ["name"] = Text(item?["name"]) ?? id,
                ["online"] = online,
                ["sameAccount"] = sameAccount,
                ["modelCode"] = Text(item?["modelCode"]) ?? string.Empty,
                ["type"] = DeviceTypeText(item?["deviceType"]),
                // 电量只在设备列表带回来时才有；powerStatus 非 0 表示充电中。
                ["batteryLevel"] = PlausibleBattery(item?["batteryLevel"] ?? item?["battery_level"]),
                ["charging"] = Bool(item?["isCharging"]) || Bool(item?["charging"])
                    || Int(item?["powerStatus"]) is > 0,
                ["selected"] = selectedId is not null
                    && string.Equals(selectedId, id, StringComparison.OrdinalIgnoreCase),
                ["capabilities"] = new JsonObject
                {
                    ["fileTransfer"] = miDrop,
                    // XPM 没有「妙享桌面」独立能力位，用投屏 / 平板镜像位近似（实测该设备可正常拉起）。
                    ["sharedDesktop"] = mirror || padMirror,
                    ["ring"] = Bool(features?["ringDevice"]),
                    ["hotspot"] = Bool(features?["hotspot"]),
                    ["networkCollaboration"] = Bool(features?["hotspot"]),
                    // 跨设备剪贴板是账号级开关（relayBox.clipboardSync），同账号在线设备都能用。
                    ["clipboard"] = sameAccount && online,
                },
            });
        }

        return devices;
    }

    private static string DeviceTypeText(JsonNode? node)
    {
        var value = node is null ? 0 : (int)Math.Round(Double(node) ?? 0);
        return value switch
        {
            1 => "phone",
            2 => "tablet",
            3 => "pc",
            _ => "unknown",
        };
    }

    /// <summary>
    /// 账号态：<c>miAccount.getLoginStatus</c> 只在部分版本回 <c>loggedIn</c>，
    /// 拿不到时用 <c>devicepin.getPinnedDevices</c> 的 <c>AccountNotReady</c> 兜底。
    /// <para>
    /// 账号 uid 只在后者的 <c>currentAccountId</c> 里：6.0.0.39 实测
    /// <c>getLoginStatus</c> 只回 <c>{"ok":true}</c>，而 <c>getPinnedDevices</c> 回
    /// <c>{"accounts":[],"currentAccountId":"2218394416"}</c>，与米家 <c>auth.json</c> 的
    /// <c>userId</c> 是同一个值。宿主没有 <c>getAccountInfo</c> / <c>getUserInfo</c>
    /// （都回 <c>method not found</c>），所以昵称 / 头像拿不到，只能拿 uid。
    /// </para>
    /// </summary>
    private async Task<JsonNode?> AccountAsync(CancellationToken cancellationToken)
    {
        // 某些版本会在登录态里带 uid；带了就先留着，下面 pinned 再兜一次。
        var userId = string.Empty;
        var loginStatusKnown = false;

        try
        {
            var status = await client.InvokeAsync(
                "smartshare.miAccount.getLoginStatus", null, null, cancellationToken).ConfigureAwait(false);

            userId = Text(status?["userId"]) ?? Text(status?["accountId"]) ?? string.Empty;

            if (status?["loggedIn"] is JsonValue loggedIn && loggedIn.TryGetValue<bool>(out var logged))
            {
                loginStatusKnown = true;
                if (!logged)
                {
                    // 明确回「未登录」时不用再问 pinned，省一次往返。
                    return new JsonObject
                    {
                        ["loggedIn"] = false,
                        ["source"] = "xpm",
                        ["tokenAvailable"] = false,
                        ["userId"] = string.Empty,
                        ["reason"] = "AccountNotReady",
                    };
                }
            }
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.MethodNotFound)
        {
        }

        try
        {
            var pinned = await client.InvokeAsync(
                "smartshare.devicepin.getPinnedDevices", null, null, cancellationToken).ConfigureAwait(false);

            return new JsonObject
            {
                ["loggedIn"] = true,
                ["source"] = "xpm",
                ["tokenAvailable"] = true,
                // 当前账号 uid：多账号机器上就是「正在用的那个」。
                ["userId"] = Text(pinned?["currentAccountId"]) ?? userId,
            };
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.AccountRequired)
        {
            return new JsonObject
            {
                ["loggedIn"] = false,
                ["source"] = "xpm",
                ["tokenAvailable"] = false,
                // 登录态已知为真却拿不到账号：保留已解析到的 uid（没有就是空串）。
                ["userId"] = loginStatusKnown ? userId : string.Empty,
                ["reason"] = "AccountNotReady",
            };
        }
    }

    /// <summary>
    /// 切换当前设备：XPM 的「选择设备」就是把设备置顶（<c>devicepin.setDevicePinned</c>）。
    /// 未登录时宿主回 <c>AccountNotReady</c>，这里翻译成业务拒绝，不抛异常。
    /// </summary>
    private async Task<JsonNode?> SwitchDeviceAsync(
        JsonObject? parameters,
        CancellationToken cancellationToken)
    {
        var deviceId = Text(parameters?["deviceId"]);
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new InterconnectException(InterconnectErrors.InvalidParams, "switchDevice 需要 deviceId");
        }

        try
        {
            await client.InvokeAsync(
                "smartshare.devicepin.setDevicePinned",
                new JsonObject { ["deviceId"] = deviceId, ["pinned"] = true },
                null,
                cancellationToken).ConfigureAwait(false);
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.AccountRequired)
        {
            return new JsonObject
            {
                ["accepted"] = false,
                ["reason"] = "AccountNotReady",
                ["operationId"] = null,
            };
        }

        _selectedDeviceId = deviceId;

        // 刚写过置顶，缓存作废（下一轮设备列表重新读一次真实值）
        _pinnedCheckedAt = DateTimeOffset.MinValue;
        return Receipt();
    }

    private async Task<JsonNode?> FileTransferStatusAsync(CancellationToken cancellationToken)
    {
        var statuses = await client.InvokeAsync(TaskStatusGet, null, null, cancellationToken)
            .ConfigureAwait(false);

        JsonNode? progresses = null;
        if (!_progressUnavailable)
        {
            try
            {
                progresses = await client.InvokeAsync(TaskProgressGet, null, null, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (InterconnectException ex) when (ex.Code == InterconnectErrors.MethodNotFound)
            {
                _progressUnavailable = true;
                log?.Invoke("XPM 宿主未提供 midrop.task.progress.get，进度按状态估算");
            }
        }

        RememberStatuses(statuses);
        return MapFileTransferStatus(statuses, progresses);
    }

    /// <summary>把 <c>midrop.task.status.get</c> 的 <c>statuses[]</c> 翻译成互联的 <c>transfers[]</c>。</summary>
    public static JsonObject MapFileTransferStatus(JsonNode? data)
        => MapFileTransferStatus(data, null);

    /// <summary>
    /// 状态 + 进度合并：原生把「状态」（含 task 快照）和「进度」（字节数）分成两个方法，
    /// 这里按 taskId 合并成一条传输项。
    /// </summary>
    public static JsonObject MapFileTransferStatus(JsonNode? data, JsonNode? progressData)
    {
        var progressByTask = new Dictionary<string, (long Current, long Total)>(StringComparer.Ordinal);
        if (progressData?["progresses"] is JsonArray progresses)
        {
            foreach (var item in progresses)
            {
                if (Text(item?["taskId"]) is not { Length: > 0 } taskId)
                {
                    continue;
                }

                progressByTask[$"{Text(item?["deviceId"])}|{taskId}"] =
                    (Long(item?["currentProgress"]) ?? 0, Long(item?["totalProgress"]) ?? 0);
            }
        }

        var transfers = new JsonArray();
        if (data?["statuses"] is JsonArray statuses)
        {
            foreach (var item in statuses)
            {
                var task = item?["task"];
                var taskId = Text(item?["taskId"]);
                var rawDevice = Text(item?["deviceId"] ?? task?["deviceId"]);
                var type = Int(item?["type"]) ?? Int(task?["taskType"]);
                var direction = type == 1 ? "receive" : "send";

                long? current = null;
                long? total = null;
                double? progress = null;
                if (taskId is not null
                    && progressByTask.TryGetValue($"{rawDevice}|{taskId}", out var measured))
                {
                    current = measured.Current;
                    total = measured.Total is > 0 and < PlausibleSizeLimit ? measured.Total : null;
                }

                var files = task?["files"] as JsonArray;
                var fileName = files is { Count: > 0 } ? Text(files[0]?["fileName"]) : null;
                fileName ??= BaseName(task?["filePath"]);

                // 进度方法缺失（或任务已完成、进度条目已清空）时，用任务自带的文件大小兜底；
                // filesTotalSize 实测可能是未初始化值，只有落在合理区间才采信。
                total ??= SumFileSizes(files);
                total ??= PlausibleSize(task?["filesTotalSize"]);

                var state = Int(item?["state"]);
                if (state == 12 && current is null)
                {
                    // 已成功：总大小已知即视为全部字节已传完，避免完成态显示成「0 B / N B」。
                    current = total;
                }

                if (current is > 0 && total is > 0)
                {
                    progress = Math.Clamp((double)current.Value / total.Value, 0, 1);
                }

                transfers.Add(new JsonObject
                {
                    ["operationId"] = taskId,
                    ["taskId"] = taskId,
                    ["deviceId"] = UInt32ToHex(item?["deviceId"] ?? task?["deviceId"]),
                    ["direction"] = direction,
                    ["status"] = state is null ? MapStatus(Text(item?["event"])) : MapTaskState(state),
                    ["progress"] = progress,
                    ["currentSize"] = current,
                    // 原生 filesTotalSize 实测是未初始化值（140732842542240），不要采信；
                    // 只有 progress 报出来的 totalProgress、或 files[].fileSize 合计才可信。
                    ["totalSize"] = total,
                    ["fileCount"] = task?["fileCount"]?.DeepClone(),
                    ["fileName"] = fileName ?? string.Empty,
                    // 失败原因在 statuses[].error（midrop 任务错误码，实测 402 = 通道被对端释放、
                    // 404 = 通道建不起来）。以前没带出去，界面只能落回「原生未说明失败原因」。
                    ["error"] = TaskErrorCode(item?["error"]),
                    ["event"] = Text(item?["event"]),
                });
            }
        }

        return new JsonObject
        {
            ["transfers"] = transfers,
            ["count"] = transfers.Count,
        };
    }

    private async Task<JsonNode?> SendAsync(JsonObject? parameters, CancellationToken cancellationToken)
    {
        var deviceId = Text(parameters?["deviceId"]);
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new InterconnectException(InterconnectErrors.InvalidParams, "sendFileTransfer 需要 deviceId");
        }

        var paths = new List<string>();
        if (parameters?["filePaths"] is JsonArray array)
        {
            foreach (var path in array)
            {
                if (path?.GetValue<string>() is { Length: > 0 } value)
                {
                    paths.Add(value);
                }
            }
        }

        var files = new JsonArray();
        foreach (var path in paths)
        {
            files.Add(JsonValue.Create(path));
        }

        var midropId = await ResolveMidropDeviceIdAsync(deviceId, cancellationToken).ConfigureAwait(false);
        if (midropId is null)
        {
            // 拿不到宿主的 uint 设备号时不能退回 idhash 字符串：宿主会照单全收，
            // 但任务实际落到本机（界面显示「发给自己」），对端收不到也永远传不出字节。
            throw new InterconnectException(
                InterconnectErrors.FeatureNotSupported,
                $"小米电脑管家没有找到 {deviceId} 的互传通道，请确认对方已开启小米互传并与本机在同一网络");
        }

        await client.InvokeAsync(
            "smartshare.midrop.createSendTask",
            new JsonObject
            {
                ["deviceId"] = midropId.Value,
                ["files"] = files,
                ["selectedParentDir"] = CommonParentDirectory(paths),
                // 3 = 文件选择器来源（官方客户端 CreateMiDropSendTaskAsync(…, 3, …)）。
                ["type"] = 3,
            },
            null,
            cancellationToken).ConfigureAwait(false);

        return Receipt();
    }

    /// <summary>多选文件时取公共父目录；不同目录返回空串（原生此时也不做限制）。</summary>
    private static string CommonParentDirectory(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return string.Empty;
        }

        var parent = System.IO.Path.GetDirectoryName(paths[0]);
        if (string.IsNullOrEmpty(parent))
        {
            return string.Empty;
        }

        foreach (var path in paths)
        {
            if (!string.Equals(
                    System.IO.Path.GetDirectoryName(path),
                    parent,
                    StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }
        }

        return parent;
    }

    private async Task<JsonNode?> CancelAsync(JsonObject? parameters, CancellationToken cancellationToken)
    {
        var operationId = Text(parameters?["operationId"]);
        if (string.IsNullOrWhiteSpace(operationId))
        {
            await client.InvokeAsync(
                "smartshare.midrop.cancelAllTaskOfAllDevice", null, null, cancellationToken).ConfigureAwait(false);
            return Receipt();
        }

        var rawDevice = _taskDevice.TryGetValue(operationId, out var tracked)
            ? tracked
            : Text(parameters?["deviceId"]);

        if (string.IsNullOrWhiteSpace(rawDevice) || !int.TryParse(operationId, out var taskId))
        {
            // 拿不到原生的 uint 设备号就没法按设备取消，退回「取消全部」（与空参数语义一致）。
            await client.InvokeAsync(
                "smartshare.midrop.cancelAllTaskOfAllDevice", null, null, cancellationToken).ConfigureAwait(false);
            return Receipt();
        }

        await client.InvokeAsync(
            "smartshare.midrop.cancelTask",
            new JsonObject
            {
                ["deviceId"] = rawDevice,
                ["taskId"] = taskId,
                ["allTask"] = false,
            },
            null,
            cancellationToken).ConfigureAwait(false);

        return Receipt();
    }

    /// <summary>
    /// 接收确认：<c>receiveTask</c> 需要 taskArrived 里的 <c>{taskId,deviceId,fileCount,nounce,channel}</c>，
    /// 从事件 / 状态快照里缓存的参数补齐；拒绝走 <c>rejectTask</c>。
    /// </summary>
    private async Task<JsonNode?> RespondAsync(JsonObject? parameters, CancellationToken cancellationToken)
    {
        var operationId = Text(parameters?["operationId"]);
        if (string.IsNullOrWhiteSpace(operationId))
        {
            throw new InterconnectException(
                InterconnectErrors.InvalidParams, "respondToTransfer 需要 operationId");
        }

        var accept = Bool(parameters?["accept"]);
        if (!int.TryParse(operationId, out var taskId))
        {
            throw new InterconnectException(
                InterconnectErrors.InvalidParams, $"XPM 任务号不是整数：{operationId}");
        }

        // 回调只推了 taskStateChanged / 应用刚重启时，缓存里没有 taskArrived 的
        // nounce/channel；先回查一次状态快照，不能拿 0 去调 receiveTask。
        var pending = await ResolvePendingAsync(operationId, cancellationToken).ConfigureAwait(false);
        var rawDevice = pending?.DeviceId;
        if (string.IsNullOrWhiteSpace(rawDevice))
        {
            rawDevice = _taskDevice.TryGetValue(operationId, out var tracked)
                ? tracked
                : Text(parameters?["deviceId"]);
        }

        if (accept && pending is null)
        {
            throw new InterconnectException(
                InterconnectErrors.InvalidParams,
                $"XPM 未能取到任务 {operationId} 的接收参数（nounce/channel），请稍后重试");
        }

        if (string.IsNullOrWhiteSpace(rawDevice))
        {
            throw new InterconnectException(
                InterconnectErrors.InvalidParams,
                $"XPM 未能确定任务 {operationId} 的来源设备，无法响应");
        }

        if (accept)
        {
            await client.InvokeAsync(
                "smartshare.midrop.receiveTask",
                new JsonObject
                {
                    ["taskId"] = taskId,
                    ["deviceId"] = rawDevice,
                    ["fileCount"] = pending!.FileCount,
                    ["nounce"] = pending.Nounce,
                    ["channel"] = pending.Channel,
                },
                null,
                cancellationToken).ConfigureAwait(false);
            ForgetPending(operationId);
        }
        else
        {
            await client.InvokeAsync(
                "smartshare.midrop.rejectTask",
                new JsonObject { ["taskId"] = taskId, ["deviceId"] = rawDevice },
                null,
                cancellationToken).ConfigureAwait(false);
            ForgetPending(operationId);
        }

        return Receipt();
    }

    /// <summary>
    /// 接收参数的兜底来源：缓存里没有时回查一次 <c>midrop.task.status.get</c>，
    /// 由 <see cref="RememberStatuses"/> 补齐 nounce / channel / fileCount。
    /// </summary>
    private async Task<XpmPendingReceive?> ResolvePendingAsync(
        string operationId,
        CancellationToken cancellationToken)
    {
        if (TryGetPending(operationId) is { } cached)
        {
            return cached;
        }

        try
        {
            var statuses = await client.InvokeAsync(TaskStatusGet, null, null, cancellationToken)
                .ConfigureAwait(false);
            RememberStatuses(statuses);
        }
        catch (InterconnectException ex)
        {
            log?.Invoke($"XPM 接收参数回查失败（{ex.Code}）：{ex.Message}");
        }

        return TryGetPending(operationId);
    }

    private async Task<JsonNode?> RefreshDiscoveryAsync(CancellationToken cancellationToken)
    {
        var status = await client.InvokeAsync(DiscoveryStatus, null, null, cancellationToken)
            .ConfigureAwait(false);
        if (Int(status?["status"]) == 0)
        {
            // switch 的两个参数是宿主 UI 的「可被发现」开关（bool）；**空参数等于全关**：
            // 宿主会按 CanBeFoundStatus=0 收尾，把本机从附近设备里摘掉，并把正在等对端接手的
            // 任务按取消处理（taskmgr RemoveReceivingTask → state 8 kCancelled）。
            // 所以这里必须显式置为开启，不能沿用空载荷。
            await client.InvokeAsync(
                SwitchDiscoveryStatus,
                new JsonObject
                {
                    ["controlCenterStatus"] = true,
                    ["settingPageStatus"] = true,
                },
                null,
                cancellationToken).ConfigureAwait(false);
        }

        return new JsonObject { ["accepted"] = true, ["operationId"] = null, ["reason"] = null };
    }

    /// <summary>响铃查找：宿主 <c>deviceRing.startRingingDevice</c> / <c>stopRingingDevice</c>（载荷 <c>{deviceId}</c>）。</summary>
    private async Task<JsonNode?> RingAsync(
        JsonObject? parameters,
        bool ring,
        CancellationToken cancellationToken)
    {
        var deviceId = DeviceIdCodec.ForNative(Text(parameters?["deviceId"]));
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new InterconnectException(
                InterconnectErrors.InvalidParams,
                $"{(ring ? "ringDevice" : "stopRing")} 需要 deviceId");
        }

        await client.InvokeAsync(
            ring ? StartRinging : StopRinging,
            new JsonObject { ["deviceId"] = deviceId },
            null,
            cancellationToken).ConfigureAwait(false);

        return Receipt();
    }

    /// <summary>
    /// 设备电量：宿主 <c>deviceInfo.getDeviceBatteryLevel{deviceId}</c>。电量也可能只经
    /// <c>deviceInfo.event.phoneBatteryLevelResult</c> 异步回来，这里能取到多少就透传多少。
    /// </summary>
    private async Task<JsonNode?> DeviceBatteryAsync(
        JsonObject? parameters,
        CancellationToken cancellationToken)
    {
        var deviceId = DeviceIdCodec.ForNative(Text(parameters?["deviceId"]));
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new InterconnectException(
                InterconnectErrors.InvalidParams, "getDeviceBatteryLevel 需要 deviceId");
        }

        var data = await client.InvokeAsync(
            DeviceBatteryLevel,
            new JsonObject { ["deviceId"] = deviceId },
            null,
            cancellationToken).ConfigureAwait(false);

        return new JsonObject
        {
            ["deviceId"] = Text(data?["idhash"]) ?? deviceId,
            ["batteryLevel"] = PlausibleBattery(data?["batteryLevel"] ?? data?["battery"] ?? data?["level"]),
            ["charging"] = Bool(data?["isCharging"]) || Bool(data?["charging"])
                || Int(data?["powerStatus"]) is > 0,
        };
    }

    private async Task<JsonNode?> OpenSharedDesktopAsync(
        JsonObject? parameters,
        CancellationToken cancellationToken)
    {
        var deviceId = Text(parameters?["deviceId"]);
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new InterconnectException(InterconnectErrors.InvalidParams, "openSharedDesktop 需要 deviceId");
        }

        await client.InvokeAsync(
            "smartshare.desktop.open",
            new JsonObject { ["deviceId"] = deviceId, ["source"] = 1 },
            null,
            cancellationToken).ConfigureAwait(false);

        _lastDesktopDeviceId = deviceId;
        return Receipt();
    }

    /// <summary>断开妙享桌面；互联的载荷只有 <c>reason</c>，用最近一次打开的设备补 <c>deviceId</c>。</summary>
    private async Task<JsonNode?> DisconnectSharedDesktopAsync(
        JsonObject? parameters,
        CancellationToken cancellationToken)
    {
        var deviceId = Text(parameters?["deviceId"]) ?? _lastDesktopDeviceId;
        await client.InvokeAsync(
            "smartshare.desktop.close",
            deviceId is null ? null : new JsonObject { ["deviceId"] = deviceId },
            null,
            cancellationToken).ConfigureAwait(false);

        _lastDesktopDeviceId = null;
        return Receipt();
    }

    private async Task<JsonNode?> SharedDesktopStatusAsync(CancellationToken cancellationToken)
    {
        var parameters = _lastDesktopDeviceId is null
            ? null
            : new JsonObject { ["deviceId"] = _lastDesktopDeviceId };

        var data = await client.InvokeAsync(
            "smartshare.desktop.isDeviceScreenShare", parameters, null, cancellationToken).ConfigureAwait(false);

        return new JsonObject
        {
            ["status"] = Bool(data?["opened"]) ? "open" : "closed",
            ["supported"] = true,
        };
    }

    private async Task<JsonNode?> FeatureSettingsAsync(CancellationToken cancellationToken)
    {
        var clipboard = await client.InvokeAsync(
            "smartshare.relayBox.clipboardSync.getSwitch", null, null, cancellationToken).ConfigureAwait(false);
        var folder = await client.InvokeAsync(
            "smartshare.midrop.getDownloadFolder", null, null, cancellationToken).ConfigureAwait(false);

        var result = new JsonObject
        {
            ["crossDeviceClipboardEnabled"] = Bool(clipboard?["enabled"]),
            ["fileTransferSaveDirectory"] = Text(folder?["downloadFolder"]) ?? string.Empty,
            ["downloadPath"] = Text(folder?["downloadFolder"]) ?? string.Empty,
        };

        // 这两项是 XPM 的附加开关，取不到就不写，避免整页设置因一项失败而不可用。
        try
        {
            var notification = await client.InvokeAsync(
                "smartshare.appSetting.getShowNotification", null, null, cancellationToken).ConfigureAwait(false);
            result["notificationFlowEnabled"] = Bool(notification?["show"]);
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.MethodNotFound)
        {
        }

        try
        {
            var remoteFile = await client.InvokeAsync(
                "smartshare.appSetting.getRemoteFileManagement", null, null, cancellationToken)
                .ConfigureAwait(false);
            result["remoteFileManagementEnabled"] = Bool(remoteFile?["enabled"]);
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.MethodNotFound)
        {
        }

        // 妙享桌面：投屏时是否在任务栏显示入口。
        try
        {
            var taskbar = await client.InvokeAsync(TaskbarSwitchGet, null, null, cancellationToken)
                .ConfigureAwait(false);
            result["sharedDesktopTaskbarEntryEnabled"] =
                Bool(taskbar?["on"]) || Bool(taskbar?["enabled"]) || Bool(taskbar?["visible"]);
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.MethodNotFound)
        {
        }

        // 跨设备剪贴板：原生「打开剪贴板面板」快捷键（state=10）。
        try
        {
            var shortcut = await client.InvokeAsync(
                ClipboardShortcutGet,
                new JsonObject { ["state"] = ClipboardShortcutState },
                null,
                cancellationToken).ConfigureAwait(false);
            result["clipboardShortcut"] = JoinShortcut(shortcut, "Alt+V");
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.MethodNotFound)
        {
        }

        // 妙享桌面：返回上级 / 回到桌面 / 最近任务三个快捷键（默认 Alt+B/H/R）。
        result["sharedDesktopBackShortcut"] =
            await ReadDesktopShortcutAsync(1, "Alt+B", cancellationToken).ConfigureAwait(false);
        result["sharedDesktopHomeShortcut"] =
            await ReadDesktopShortcutAsync(2, "Alt+H", cancellationToken).ConfigureAwait(false);
        result["sharedDesktopRecentShortcut"] =
            await ReadDesktopShortcutAsync(3, "Alt+R", cancellationToken).ConfigureAwait(false);

        // 妙享桌面：优先局域网互联 / 是否显示标题栏。
        try
        {
            var wlan = await client.InvokeAsync(DesktopWlanGet, null, null, cancellationToken)
                .ConfigureAwait(false);
            result["sharedDesktopWlanPreferred"] = Bool(wlan?["support"]);
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.MethodNotFound)
        {
        }

        try
        {
            var title = await client.InvokeAsync(DesktopTitleGet, null, null, cancellationToken)
                .ConfigureAwait(false);
            result["sharedDesktopTitleVisible"] = title?["show"] is null || Bool(title["show"]);
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.MethodNotFound)
        {
        }

        return result;
    }

    private async Task<JsonNode?> SetFeatureAsync(JsonObject? parameters, CancellationToken cancellationToken)
    {
        var key = Text(parameters?["key"]);
        var value = parameters?["value"];

        switch (key)
        {
            case "crossDeviceClipboardEnabled":
                await client.InvokeAsync(
                    "smartshare.relayBox.clipboardSync.setSwitch",
                    new JsonObject { ["enabled"] = Bool(value) },
                    null,
                    cancellationToken).ConfigureAwait(false);
                break;
            case "fileTransferSaveDirectory":
            case "downloadPath":
                var folder = Text(value);
                if (string.IsNullOrWhiteSpace(folder))
                {
                    throw new InterconnectException(
                        InterconnectErrors.InvalidParams, $"{key} 需要目录字符串");
                }

                await client.InvokeAsync(
                    "smartshare.midrop.setDownloadFolder",
                    new JsonObject { ["downloadFolder"] = folder },
                    null,
                    cancellationToken).ConfigureAwait(false);
                break;
            case "notificationFlowEnabled":
                await client.InvokeAsync(
                    "smartshare.appSetting.setShowNotification",
                    new JsonObject { ["show"] = Bool(value) },
                    null,
                    cancellationToken).ConfigureAwait(false);
                break;
            case "remoteFileManagementEnabled":
                await client.InvokeAsync(
                    "smartshare.appSetting.setRemoteFileManagement",
                    new JsonObject { ["enabled"] = Bool(value) },
                    null,
                    cancellationToken).ConfigureAwait(false);
                break;
            case "sharedDesktopTaskbarEntryEnabled":
                await client.InvokeAsync(
                    TaskbarSwitchSet,
                    new JsonObject { ["on"] = Bool(value) },
                    null,
                    cancellationToken).ConfigureAwait(false);
                break;
            case "clipboardShortcut":
                var shortcut = SplitShortcut(Text(value))
                    ?? throw new InterconnectException(
                        InterconnectErrors.InvalidParams, "快捷键格式应为「修饰键+按键」，例如 Alt+V");
                var check = await client.InvokeAsync(
                    ClipboardShortcutCheck,
                    new JsonObject
                    {
                        ["state"] = ClipboardShortcutState,
                        ["firstKey"] = shortcut.First,
                        ["secondKey"] = shortcut.Second,
                        ["thirdKey"] = string.Empty,
                    },
                    null,
                    cancellationToken).ConfigureAwait(false);
                if (check?["available"] is JsonNode available && !Bool(available))
                {
                    throw new InterconnectException(
                        InterconnectErrors.InvalidParams,
                        $"{shortcut.First}+{shortcut.Second} 已被其它功能占用");
                }

                await client.InvokeAsync(
                    ClipboardShortcutSet,
                    new JsonObject
                    {
                        ["state"] = ClipboardShortcutState,
                        ["firstKey"] = shortcut.First,
                        ["secondKey"] = shortcut.Second,
                    },
                    null,
                    cancellationToken).ConfigureAwait(false);
                break;
            case "sharedDesktopBackShortcut":
                await SetDesktopShortcutAsync(1, Text(value), cancellationToken).ConfigureAwait(false);
                break;
            case "sharedDesktopHomeShortcut":
                await SetDesktopShortcutAsync(2, Text(value), cancellationToken).ConfigureAwait(false);
                break;
            case "sharedDesktopRecentShortcut":
                await SetDesktopShortcutAsync(3, Text(value), cancellationToken).ConfigureAwait(false);
                break;
            case "sharedDesktopWlanPreferred":
                await client.InvokeAsync(
                    DesktopWlanSet,
                    new JsonObject { ["support"] = Bool(value) },
                    null,
                    cancellationToken).ConfigureAwait(false);
                break;
            case "sharedDesktopTitleVisible":
                await client.InvokeAsync(
                    DesktopTitleSet,
                    new JsonObject { ["show"] = Bool(value) },
                    null,
                    cancellationToken).ConfigureAwait(false);
                break;
            default:
                throw new InterconnectException(
                    InterconnectErrors.FeatureNotSupported, $"XPM 后端不支持开关 {key}");
        }

        return new JsonObject { ["accepted"] = true, ["key"] = key, ["value"] = value?.DeepClone() };
    }

    /// <summary>
    /// 把 <c>deviceCenter</c> 的 8 位 idhash 换成 <c>midrop</c> 的 uint 设备号；找不到返回 <c>null</c>。
    /// <para>
    /// 必须返回数字：宿主对 <c>deviceId</c> 是字符串的请求同样回 <c>ok:true</c>，
    /// 但任务会落到本机（界面显示「发给自己」），对端收不到文件。
    /// </para>
    /// </summary>
    private async Task<uint?> ResolveMidropDeviceIdAsync(string deviceId, CancellationToken cancellationToken)
    {
        try
        {
            var cached = await client.InvokeAsync(GetCachedDeviceList, null, null, cancellationToken)
                .ConfigureAwait(false);
            if (cached?["devices"] is JsonArray devices)
            {
                foreach (var item in devices)
                {
                    if (Text(item?["id"]) is not { Length: > 0 } numeric
                        || !uint.TryParse(numeric, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
                    {
                        continue;
                    }

                    if (MatchesDeviceId(item?["idhash"] ?? item?["idHash"] ?? item?["devId"], deviceId)
                        || MatchesDeviceId(item?["deviceId"], deviceId)
                        || MatchesDeviceId(item?["id"], deviceId))
                    {
                        return value;
                    }
                }
            }
        }
        catch (InterconnectException ex)
        {
            log?.Invoke($"XPM 互传设备缓存不可用（{ex.Code}），无法发送到 {deviceId}");
        }

        return null;
    }

    private static bool MatchesDeviceId(JsonNode? candidate, string deviceId)
    {
        var text = Text(candidate);
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (string.Equals(text, deviceId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && (uint)number is var value
            && (string.Equals(
                    value.ToString("X8", CultureInfo.InvariantCulture),
                    deviceId,
                    StringComparison.OrdinalIgnoreCase)
                || (uint.TryParse(deviceId, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex)
                    && hex == value));
    }

    // ---------------------------------------------------------------- 任务状态缓存（事件 / 轮询共用）

    /// <summary>记录 task 快照（<c>taskArrived</c> / <c>taskCreated</c> / 状态快照里的 task）。</summary>
    public void RememberTask(JsonNode? task, bool assumeReceive = false)
    {
        var taskId = Text(task?["taskId"]);
        if (string.IsNullOrEmpty(taskId))
        {
            return;
        }

        var device = Text(task?["deviceId"]);
        if (!string.IsNullOrEmpty(device))
        {
            _taskDevice[taskId] = device;
        }

        // taskArrived 的任务对象用 taskType 标方向，部分版本用 type：两个都认，
        // 否则本端自己发起的任务会被当成对端请求（界面显示成「发给自己」）。
        var type = Int(task?["taskType"]) ?? Int(task?["type"]);
        if (type is 0 or 1)
        {
            _taskDirection[taskId] = type == 1 ? "receive" : "send";
        }
        else if (assumeReceive)
        {
            // 拿不到方向字段时才按「对端发来的文件」处理。
            _taskDirection[taskId] = "receive";
        }

        if (_taskDirection.TryGetValue(taskId, out var direction) && direction == "receive")
        {
            _pendingReceives[taskId] = new XpmPendingReceive(
                int.TryParse(taskId, out var numeric) ? numeric : 0,
                device ?? string.Empty,
                Int(task?["fileCount"]) ?? 0,
                Int(task?["nounce"]) ?? 0,
                Int(task?["channel"]) ?? 0);
        }
    }

    /// <summary>记录 <c>task.status.get</c> 快照：方向、设备号，以及「等待接收」任务的接收参数。</summary>
    public void RememberStatuses(JsonNode? data)
    {
        if (data?["statuses"] is not JsonArray statuses)
        {
            return;
        }

        foreach (var item in statuses)
        {
            var taskId = Text(item?["taskId"]);
            if (string.IsNullOrEmpty(taskId))
            {
                continue;
            }

            var task = item?["task"];
            var device = Text(item?["deviceId"] ?? task?["deviceId"]);
            if (!string.IsNullOrEmpty(device))
            {
                _taskDevice[taskId] = device;
            }

            var type = Int(item?["type"]) ?? Int(task?["taskType"]);
            if (type is 0 or 1)
            {
                _taskDirection[taskId] = type == 1 ? "receive" : "send";
            }

            var state = Int(item?["state"]);
            if (type == 1 && state is 0 or 1 or 2)
            {
                _pendingReceives[taskId] = new XpmPendingReceive(
                    int.TryParse(taskId, out var numeric) ? numeric : 0,
                    device ?? string.Empty,
                    Int(task?["fileCount"]) ?? 0,
                    Int(task?["nounce"]) ?? 0,
                    Int(task?["channel"]) ?? 0);
            }
        }
    }

    /// <summary>记录事件里的任务号 / 设备号 / 方向（<c>taskStateChanged</c>、<c>updateProgress</c> 等）。</summary>
    public void RememberEvent(JsonNode? parameters)
    {
        var taskId = Text(parameters?["taskId"]);
        if (string.IsNullOrEmpty(taskId))
        {
            return;
        }

        var device = Text(parameters?["deviceId"]);
        if (!string.IsNullOrEmpty(device))
        {
            _taskDevice[taskId] = device;
        }

        var type = Int(parameters?["type"]);
        if (type is 0 or 1)
        {
            _taskDirection[taskId] = type == 1 ? "receive" : "send";
        }
    }

    /// <summary>
    /// 某个任务的方向；未知返回 <c>null</c>（调用方自己决定默认值）。
    /// 这里不能把「未知」直接降级成 <c>send</c>：<c>taskArrived</c> 要靠它区分本端发起与对端发起。
    /// </summary>
    public string? DirectionOf(string? taskId)
        => taskId is not null && _taskDirection.TryGetValue(taskId, out var direction) ? direction : null;

    public XpmPendingReceive? TryGetPending(string? taskId)
        => taskId is not null && _pendingReceives.TryGetValue(taskId, out var pending) ? pending : null;

    public void ForgetPending(string? taskId)
    {
        if (taskId is not null)
        {
            _pendingReceives.TryRemove(taskId, out _);
        }
    }

    // ---------------------------------------------------------------- 载荷翻译

    private static JsonObject? WithAccept(JsonObject? parameters, bool accept)
    {
        if (parameters is null)
        {
            return new JsonObject { ["accept"] = accept };
        }

        var clone = (JsonObject)parameters.DeepClone();
        clone["accept"] = accept;
        return clone;
    }

    private static JsonObject Receipt()
        => new() { ["accepted"] = true, ["operationId"] = null, ["reason"] = null };

    /// <summary>XPM 的 uint32 设备号 → 8 位大写十六进制（<c>D367017C</c>），与桌面端 id 同形。</summary>
    public static string? UInt32ToHex(JsonNode? node)
    {
        if (node is null)
        {
            return null;
        }

        try
        {
            var value = (uint)node.GetValue<long>();
            return value.ToString("X8", CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or OverflowException)
        {
            return Text(node);
        }
    }

    /// <summary>原生事件名 → 传输状态词。</summary>
    public static string MapStatus(string? eventName) => eventName switch
    {
        null or "" => "running",
        "taskCreated" => "running",
        "taskStateChanged" => "running",
        "taskSucceeded" => "succeeded",
        "taskFailed" => "failed",
        "taskCanceled" or "taskCancelled" => "canceled",
        "transferArrived" or "taskArrived" => "waiting",
        _ => eventName,
    };

    /// <summary><c>MiDropTaskState</c> 枚举 → 传输状态词。</summary>
    public static string MapTaskState(int? state) => state switch
    {
        null => "running",
        0 or 1 or 2 => "waiting",
        3 => "connecting",
        4 or 5 => "running",
        6 or 7 => "failed",
        8 or 9 or 10 or 11 => "canceled",
        12 => "succeeded",
        _ => "running",
    };

    /// <summary>
    /// <c>statuses[].error</c> → 错误码字符串；0 / 缺失视为无错误（成功任务恒为 0）。
    /// </summary>
    private static string? TaskErrorCode(JsonNode? node)
    {
        var code = Int(node);
        return code is null or 0 ? null : code.Value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary><c>files[]</c> 里各文件的 <c>fileSize</c> 合计；出现超大值（未初始化）时不采信。</summary>
    private static long? SumFileSizes(JsonArray? files)
    {
        if (files is null || files.Count == 0)
        {
            return null;
        }

        long sum = 0;
        foreach (var file in files)
        {
            var size = Long(file?["fileSize"] ?? file?["size"]);
            if (size is not > 0)
            {
                continue;
            }

            sum += size.Value;
            if (sum >= PlausibleSizeLimit)
            {
                return null;
            }
        }

        return sum > 0 ? sum : null;
    }

    /// <summary>打开接收文件夹：由宿主决定真实目录（<c>midrop.downloadFileExplorer</c>）。</summary>
    private async Task<JsonNode?> OpenFileTransferFolderAsync(CancellationToken cancellationToken)
    {
        await client.InvokeAsync(OpenReceiveFolder, null, null, cancellationToken).ConfigureAwait(false);
        return Receipt();
    }

    /// <summary>恢复妙享桌面三个快捷键的默认值（<c>desktop.resetShortcuts</c>）。</summary>
    private async Task<JsonNode?> ResetSharedDesktopShortcutsAsync(CancellationToken cancellationToken)
    {
        await client.InvokeAsync(DesktopShortcutsReset, null, null, cancellationToken).ConfigureAwait(false);
        return Receipt();
    }

    /// <summary>读互传接收目录（<c>midrop.getDownloadFolder</c>）。</summary>
    private async Task<JsonNode?> GetFileTransferFolderAsync(CancellationToken cancellationToken)
    {
        var data = await client.InvokeAsync(DownloadFolderGet, null, null, cancellationToken).ConfigureAwait(false);
        return new JsonObject { ["folder"] = Text(data?["downloadFolder"]) ?? string.Empty };
    }

    /// <summary>改互传接收目录（<c>midrop.setDownloadFolder</c>，载荷 <c>{downloadFolder}</c>）。</summary>
    private async Task<JsonNode?> SetFileTransferFolderAsync(
        JsonObject? parameters,
        CancellationToken cancellationToken)
    {
        var folder = Text(parameters?["folder"]);
        if (string.IsNullOrWhiteSpace(folder))
        {
            throw new InterconnectException(
                InterconnectErrors.InvalidParams, "setFileTransferFolder 需要 folder");
        }

        await client.InvokeAsync(
            DownloadFolderSet,
            new JsonObject { ["downloadFolder"] = folder },
            null,
            cancellationToken).ConfigureAwait(false);

        return Receipt();
    }

    /// <summary>读本机在互传里显示的名称（<c>midrop.getDeviceName</c>）。</summary>
    private async Task<JsonNode?> GetLocalDeviceNameAsync(CancellationToken cancellationToken)
    {
        var data = await client.InvokeAsync(DeviceNameGet, null, null, cancellationToken).ConfigureAwait(false);
        return new JsonObject { ["name"] = Text(data?["deviceName"]) ?? string.Empty };
    }

    /// <summary>改本机在互传里显示的名称（<c>midrop.setDeviceName</c>，载荷 <c>{deviceName}</c>）。</summary>
    private async Task<JsonNode?> SetLocalDeviceNameAsync(
        JsonObject? parameters,
        CancellationToken cancellationToken)
    {
        var name = Text(parameters?["name"]);
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InterconnectException(
                InterconnectErrors.InvalidParams, "setLocalDeviceName 需要 name");
        }

        await client.InvokeAsync(
            DeviceNameSet,
            new JsonObject { ["deviceName"] = name },
            null,
            cancellationToken).ConfigureAwait(false);

        return Receipt();
    }

    /// <summary>读一个妙享桌面快捷键；宿主回的 <c>state</c> 不一致时按默认值（与官方前端一致）。</summary>
    private async Task<string> ReadDesktopShortcutAsync(
        int state,
        string fallback,
        CancellationToken cancellationToken)
    {
        try
        {
            var data = await client.InvokeAsync(
                DesktopShortcutGet,
                new JsonObject { ["state"] = state },
                null,
                cancellationToken).ConfigureAwait(false);
            return Int(data?["state"]) == state ? JoinShortcut(data, fallback) : fallback;
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.MethodNotFound)
        {
            return fallback;
        }
    }

    /// <summary>改一个妙享桌面快捷键：先校验冲突，再下发 <c>updateShortcutKey{state}</c>。</summary>
    private async Task SetDesktopShortcutAsync(
        int state,
        string? shortcutText,
        CancellationToken cancellationToken)
    {
        var shortcut = SplitShortcut(shortcutText)
            ?? throw new InterconnectException(
                InterconnectErrors.InvalidParams, "快捷键格式应为「修饰键+按键」，例如 Alt+B");

        var check = await client.InvokeAsync(
            DesktopShortcutCheck,
            new JsonObject
            {
                ["state"] = state,
                ["firstKey"] = shortcut.First,
                ["secondKey"] = shortcut.Second,
                ["thirdKey"] = string.Empty,
            },
            null,
            cancellationToken).ConfigureAwait(false);
        if (check?["available"] is JsonNode available && !Bool(available))
        {
            throw new InterconnectException(
                InterconnectErrors.InvalidParams,
                $"{shortcut.First}+{shortcut.Second} 已被其它功能占用");
        }

        await client.InvokeAsync(
            DesktopShortcutSet,
            new JsonObject
            {
                ["state"] = state,
                ["firstKey"] = shortcut.First,
                ["secondKey"] = shortcut.Second,
            },
            null,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>"Alt+V" → (Alt, V)；只接受「一个修饰键 + 一个按键」。</summary>
    private static (string First, string Second)? SplitShortcut(string? shortcut)
    {
        var parts = (shortcut ?? string.Empty).Split(
            '+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2)
        {
            return null;
        }

        var modifier = parts[0].ToLowerInvariant() switch
        {
            "alt" => "Alt",
            "ctrl" or "control" => "Ctrl",
            "shift" => "Shift",
            "win" or "windows" => "Win",
            _ => null,
        };
        return modifier is null || parts[1].Length == 0
            ? null
            : (modifier, parts[1].ToUpperInvariant());
    }

    /// <summary>宿主的 <c>{firstKey,secondKey}</c> → "Alt+V"；缺失时用默认值。</summary>
    private static string JoinShortcut(JsonNode? node, string fallback)
    {
        var first = Text(node?["firstKey"]);
        var second = Text(node?["secondKey"]);
        return string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second)
            ? fallback
            : $"{first}+{second}";
    }

    /// <summary>只接受落在合理区间的字节数（过滤原生未初始化的大数）。</summary>
    private static long? PlausibleSize(JsonNode? node)
    {
        var value = Long(node);
        return value is > 0 and < PlausibleSizeLimit ? value : null;
    }

    /// <summary>电量百分比：只接受 0–100，负值 / 越界一律当作未知。</summary>
    private static int? PlausibleBattery(JsonNode? node)
    {
        var value = Int(node);
        return value is >= 0 and <= 100 ? value : null;
    }

    private static string? BaseName(JsonNode? path)
    {
        var text = Text(path);
        return string.IsNullOrWhiteSpace(text) ? null : System.IO.Path.GetFileName(text);
    }

    private static string? Text(JsonNode? node)
    {
        if (node is null)
        {
            return null;
        }

        return node is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : node.ToJsonString();
    }

    private static bool Bool(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return false;
        }

        return value.TryGetValue<bool>(out var flag) ? flag : false;
    }

    private static int? Int(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<int>(out var number))
        {
            return number;
        }

        if (value.TryGetValue<long>(out var large) && large is >= int.MinValue and <= int.MaxValue)
        {
            return (int)large;
        }

        return value.TryGetValue<string>(out var text) && int.TryParse(text, out var parsed) ? parsed : null;
    }

    private static long? Long(JsonNode? node)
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

        return value.TryGetValue<string>(out var text) && long.TryParse(text, out var parsed) ? parsed : null;
    }

    private static double? Double(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        try
        {
            return value.GetValue<double>();
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
