using System.Globalization;
using System.Text.Json.Nodes;

namespace MiHome.Interconnect.SmartShare;

/// <summary>
/// 互传任务方向（对齐反编译 <c>MiDropTaskType.cs</c>：<c>Send=0</c> / <c>Receive=1</c> / <c>None=2</c>）。
/// </summary>
public enum MiDropTaskType
{
    Send = 0,
    Receive = 1,
    None = 2,
}

/// <summary>
/// 互传任务状态（对齐反编译 <c>MiDropTaskState.cs</c> 的 13 个取值，<c>-1</c> 为未识别）。
/// </summary>
public enum MiDropTaskState
{
    Unknown = -1,
    WaitInQueue = 0,
    CreatingAccessPoint = 1,
    WaitReceive = 2,
    Connecting = 3,
    FileReceiving = 4,
    FileSending = 5,
    Failed = 6,
    Timeout = 7,
    Cancelled = 8,
    ConnectDeviceCancelled = 9,
    Aborted = 10,
    Rejected = 11,
    Done = 12,
}

/// <summary>任务内单个文件（<c>task.files[]</c> 的 <c>fileName</c>/<c>isLivePhoto</c>）。</summary>
public sealed record MiDropFileInfo(string FileName, bool IsLivePhoto);

/// <summary>互传任务键（原生 <c>MiDropTaskKey(DeviceId, TaskId)</c>）。</summary>
public sealed record MiDropTaskKey(string DeviceId, int TaskId)
{
    public override string ToString() => $"{DeviceId}/{TaskId}";
}

/// <summary>
/// 互传任务详情（<c>MiDropProtocol.ParseTask</c> 的等价实现，A 级，反编译
/// <c>XiaomiPCManager2.Services.SmartShare/MiDropProtocol.cs</c>）。
/// </summary>
public sealed record MiDropTaskInfo
{
    public string DeviceId { get; init; } = string.Empty;

    public int TaskId { get; init; }

    public int FileCount { get; init; }

    public int DeviceType { get; init; }

    /// <summary><c>foundByLyra</c> / <c>foundByLyraBroadcast</c> / <c>foundByLyraService</c> 三者之一为真。</summary>
    public bool FoundByLyra { get; init; }

    public string DeviceName { get; init; } = string.Empty;

    public string FilePath { get; init; } = string.Empty;

    /// <summary>热点接入用的随机串（原生拼写就是 <c>nounce</c>，勿"修好"）。</summary>
    public int Nounce { get; init; }

    public int Channel { get; init; }

    public MiDropTaskType TaskType { get; init; } = MiDropTaskType.None;

    public long FilesTotalSize { get; init; }

    public IReadOnlyList<MiDropFileInfo> Files { get; init; } = Array.Empty<MiDropFileInfo>();

    public string ThumbnailPath { get; init; } = string.Empty;

    public MiDropTaskKey Key => new(DeviceId, TaskId);
}

/// <summary><c>midrop.task.status.get</code> 的 <c>statuses[]</code> 一项。</summary>
public sealed record MiDropTaskStatus(
    uint DeviceId,
    int TaskId,
    MiDropTaskState State,
    MiDropTaskType TaskType,
    MiDropTaskInfo? Task = null)
{
    public string DeviceKey => DeviceId.ToString(CultureInfo.InvariantCulture);

    public MiDropTaskKey Key => new(DeviceKey, TaskId);
}

/// <summary><c>midrop.task.progress.get</code> 的 <c>progresses[]</code> 一项。</summary>
public sealed record MiDropTaskProgress(
    uint DeviceId,
    int TaskId,
    long CurrentProgress,
    long TotalProgress,
    int RemainedSeconds)
{
    public string DeviceKey => DeviceId.ToString(CultureInfo.InvariantCulture);

    /// <summary>进度比例（0–1）；<see cref="TotalProgress"/> 为 0 或负数时为 null。</summary>
    public double? Progress => TotalProgress > 0
        ? Math.Clamp(CurrentProgress / (double)TotalProgress, 0d, 1d)
        : null;
}

/// <summary>
/// 互传可发现设备（<c>midrop.getCachedDeviceList</c> 的 <c>devices[]</c>，字段逐条对齐反编译
/// <c>SmartShareService.ParseMiDropDevice</c>，A 级）。
/// </summary>
public sealed record MiDropDevice
{
    public string Name { get; init; } = string.Empty;

    /// <summary>RPC 里用的数字 id（<c>createSendTask</c>/<c>receiveTask</c> 的 <c>deviceId</c> 就是它）。</summary>
    public uint Id { get; init; }

    public long Address { get; init; }

    public int Rssi { get; init; }

    public int DeviceType { get; init; }

    public int SendState { get; init; }

    public int ReceiveState { get; init; }

    public int PayloadType { get; init; }

    public bool Discovered { get; init; }

    public bool ForceShow { get; init; }

    /// <summary>对方正在与本机传输。</summary>
    public bool BusyWithMe { get; init; }

    public bool Offline { get; init; }

    /// <summary>字符串形态的设备标识（可能是 <c>deviceId</c>/<c>devId</c>/<c>id</c>/<c>idhash</c>/<c>modelCode</c>）。</summary>
    public string DeviceId { get; init; } = string.Empty;

    public string IdHash { get; init; } = string.Empty;

    public string ModelName { get; init; } = string.Empty;

    public string Source { get; init; } = "midrop";

    public bool Pinned { get; init; }

    public bool SameAccount { get; init; }

    public bool CanUseMiDrop2nd { get; init; }

    public bool FoundByLyraBroadcast { get; init; }

    public bool FoundByLyraService { get; init; }

    public bool CanUseWlan { get; init; }

    /// <summary>原生计算属性：同账号，或由 Lyra 服务发现。</summary>
    public bool IsSameAccountDevice => SameAccount || FoundByLyraService;

    public string DisplayName => string.IsNullOrWhiteSpace(Name)
        ? (string.IsNullOrWhiteSpace(ModelName) ? DeviceKey : ModelName)
        : Name;

    /// <summary>字符串形态的 id（无 <c>DeviceId</c> 时回退到数字 id）。</summary>
    public string DeviceKey => string.IsNullOrWhiteSpace(DeviceId)
        ? Id.ToString(CultureInfo.InvariantCulture)
        : DeviceId;

    public string RpcDeviceId => Id.ToString(CultureInfo.InvariantCulture);
}

/// <summary>文件选择器菜单里选中的项（<c>midrop.showFromMenuWindow</c> 的 <c>fileName/fileCount/folder/filesTotalSize</c>）。</summary>
public sealed record MiDropMenuSelection(
    string FileName,
    int FileCount,
    bool Folder,
    long? FilesTotalSize);

/// <summary>
/// 互传（<c>midrop</c>）负载解析：设备列表、任务详情、状态/进度快照与 RPC 设备 id 编码。
/// <para>
/// 逆向依据（A 级）：<c>_re/XiaomiPCManager/01-managed/…/MiDropProtocol.cs</c> 与
/// <c>SmartShareService.ParseMiDropDevice/GetMiDropTaskStatusSnapshotsAsync/GetMiDropTaskProgressSnapshotsAsync</c>。
/// </para>
/// </summary>
public static class MiDropProtocol
{
    /// <summary>
    /// 解析设备列表：<c>getCachedDeviceList</c> 的 <c>devices[]</c>、
    /// <c>deviceAdded/deviceUpdated</c> 的单台 <c>device</c> 对象、或裸数组。
    /// </summary>
    public static IReadOnlyList<MiDropDevice> ParseDevices(JsonNode? payload)
    {
        var node = SmartShareJson.Unwrap(payload);
        if (node is JsonObject single && single["device"] is JsonObject deviceOnly)
        {
            return new[] { ParseDevice(deviceOnly) };
        }

        var array = node switch
        {
            JsonArray direct => direct,
            JsonObject obj when obj["devices"] is JsonArray devices => devices,
            _ => null,
        };

        if (array is null)
        {
            return Array.Empty<MiDropDevice>();
        }

        var list = new List<MiDropDevice>(array.Count);
        foreach (var item in array)
        {
            if (item is JsonObject device)
            {
                list.Add(ParseDevice(device));
            }
        }

        return list;
    }

    /// <summary>单个设备（字段优先级逐条对齐 <c>ParseMiDropDevice</c>）。</summary>
    public static MiDropDevice ParseDevice(JsonObject obj)
    {
        var idHash = FirstNotEmpty(ReadText(obj["idhash"]), ReadText(obj["idHash"]), ReadText(obj["devId"]));
        var modelName = FirstNotEmpty(ReadText(obj["modelName"]), ReadText(obj["deviceModelName"]), ReadText(obj["modelCode"]));
        var deviceId = FirstNotEmpty(
            ReadText(obj["deviceId"]),
            ReadText(obj["devId"]),
            ReadText(obj["id"]),
            idHash,
            ReadText(obj["modelCode"]));

        return new MiDropDevice
        {
            Name = FirstNotEmpty(ReadText(obj["name"]), ReadText(obj["podName"]), modelName),
            Id = ReadUInt32(obj["id"]),
            Address = ReadInt64(obj["address"]),
            Rssi = ReadInt32(obj["rssi"]),
            DeviceType = ReadInt32(obj["deviceType"]),
            SendState = ReadInt32(obj["sendState"]),
            ReceiveState = ReadInt32(obj["receiveState"]),
            PayloadType = ReadInt32(obj["payloadType"]),
            Discovered = ReadBoolean(obj["discovered"]),
            ForceShow = ReadBoolean(obj["forceShow"]),
            BusyWithMe = ReadBoolean(obj["busyWithMe"]),
            Offline = ReadBoolean(obj["offline"]),
            DeviceId = deviceId,
            IdHash = idHash,
            ModelName = modelName,
            Source = FirstNotEmpty(ReadText(obj["source"]), "midrop"),
            Pinned = ReadBoolean(obj["pinned"]) || ReadBoolean(obj["isPinned"]),
            SameAccount = ReadBoolean(obj["sameAccount"]) || ReadBoolean(obj["sameAccountDevice"]),
            CanUseMiDrop2nd = ReadBoolean(obj["canUseMiDrop2nd"]),
            FoundByLyraBroadcast = ReadBoolean(obj["foundByLyraBroadcast"]),
            FoundByLyraService = ReadBoolean(obj["foundByLyraService"]),
            CanUseWlan = ReadBoolean(obj["canUseWlan"]),
        };
    }

    /// <summary>单个任务（<c>task</c> 节点；非对象时返回默认值，<c>TaskId</c> 为 0）。</summary>
    public static MiDropTaskInfo ParseTask(JsonNode? node)
    {
        if (node is not JsonObject task)
        {
            return new MiDropTaskInfo();
        }

        var files = new List<MiDropFileInfo>();
        if (task["files"] is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is JsonObject file)
                {
                    files.Add(new MiDropFileInfo(ReadText(file["fileName"]), ReadBoolean(file["isLivePhoto"])));
                }
            }
        }

        return new MiDropTaskInfo
        {
            DeviceId = ReadText(task["deviceId"]),
            TaskId = ReadInt32(task["taskId"]),
            FileCount = ReadInt32(task["fileCount"]),
            DeviceType = ReadInt32(task["deviceType"]),
            FoundByLyra = ReadBoolean(task["foundByLyra"])
                || ReadBoolean(task["foundByLyraBroadcast"])
                || ReadBoolean(task["foundByLyraService"]),
            DeviceName = ReadText(task["deviceName"]),
            FilePath = ReadText(task["filePath"]),
            Nounce = ReadInt32(task["nounce"]),
            Channel = ReadInt32(task["channel"]),
            TaskType = ParseTaskType(ReadInt32(task["taskType"], (int)MiDropTaskType.None)),
            FilesTotalSize = ReadInt64(task["filesTotalSize"]),
            Files = files,
            ThumbnailPath = ReadText(task["thumbnailPath"]),
        };
    }

    /// <summary>解析 <c>task.status.get</c> 的 <c>statuses[]</c>（deviceId/taskId 非法的条目会被跳过）。</summary>
    public static IReadOnlyList<MiDropTaskStatus> ParseStatuses(JsonNode? payload)
    {
        var node = SmartShareJson.Unwrap(payload);
        if (node is not JsonObject obj || obj["statuses"] is not JsonArray statuses)
        {
            return Array.Empty<MiDropTaskStatus>();
        }

        var list = new List<MiDropTaskStatus>(statuses.Count);
        foreach (var item in statuses)
        {
            if (item is not JsonObject status)
            {
                continue;
            }

            var deviceId = ReadUInt32(status["deviceId"]);
            var taskId = ReadInt32(status["taskId"]);
            if (deviceId == 0 || taskId <= 0 || status["state"] is null)
            {
                continue;
            }

            var task = ParseTask(status["task"]);
            var type = status["type"] is not null
                ? ParseTaskType(ReadInt32(status["type"]))
                : task.TaskType;

            list.Add(new MiDropTaskStatus(deviceId, taskId, ParseTaskState(ReadInt32(status["state"])), type, status["task"] is null ? null : task));
        }

        return list;
    }

    /// <summary>解析 <c>task.progress.get</c> 的 <c>progresses[]</c>。</summary>
    public static IReadOnlyList<MiDropTaskProgress> ParseProgresses(JsonNode? payload)
    {
        var node = SmartShareJson.Unwrap(payload);
        if (node is not JsonObject obj || obj["progresses"] is not JsonArray progresses)
        {
            return Array.Empty<MiDropTaskProgress>();
        }

        var list = new List<MiDropTaskProgress>(progresses.Count);
        foreach (var item in progresses)
        {
            if (item is not JsonObject progress)
            {
                continue;
            }

            var deviceId = ReadUInt32(progress["deviceId"]);
            var taskId = ReadInt32(progress["taskId"]);
            if (deviceId == 0 || taskId <= 0)
            {
                continue;
            }

            list.Add(new MiDropTaskProgress(
                deviceId,
                taskId,
                ReadInt64(progress["currentProgress"]),
                ReadInt64(progress["totalProgress"]),
                ReadInt32(progress["remainedSeconds"])));
        }

        return list;
    }

    /// <summary>监听菜单窗口的选中项（<c>MiDropProtocol.ParseMenuSelection</c>）。</summary>
    public static MiDropMenuSelection? ParseMenuSelection(JsonNode? payload)
    {
        var node = SmartShareJson.Unwrap(payload);
        if (node is not JsonObject selection)
        {
            return null;
        }

        var fileName = ReadText(selection["fileName"]).Trim();
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var totalSize = selection["filesTotalSize"] is null
            ? (long?)null
            : Math.Max(0L, ReadInt64(selection["filesTotalSize"]));

        return new MiDropMenuSelection(
            fileName,
            Math.Max(0, ReadInt32(selection["fileCount"])),
            ReadBoolean(selection["folder"]),
            totalSize);
    }

    /// <summary>状态码 → 枚举（越界一律 <see cref="MiDropTaskState.Unknown"/>，对齐 <c>ParseTaskState</c>）。</summary>
    public static MiDropTaskState ParseTaskState(int value)
        => value is >= 0 and <= 12 ? (MiDropTaskState)value : MiDropTaskState.Unknown;

    /// <summary>任务类型码 → 枚举（<c>0</c> 发送 / <c>1</c> 接收 / 其它 <see cref="MiDropTaskType.None"/>）。</summary>
    public static MiDropTaskType ParseTaskType(int value) => value switch
    {
        0 => MiDropTaskType.Send,
        1 => MiDropTaskType.Receive,
        _ => MiDropTaskType.None,
    };

    /// <summary>
    /// 互传 RPC 的 <c>deviceId</c> 是 32 位整数，原生允许十进制或十六进制（<c>0x…</c> 或含 <c>A–F</c>）字符串。
    /// 对齐 <c>MiDropProtocol.TryParseRpcDeviceId</c>。
    /// </summary>
    public static bool TryParseRpcDeviceId(string? value, out uint deviceId)
    {
        deviceId = 0;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.Trim();
        var hasPrefix = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        var looksHex = hasPrefix || text.Any(static ch => ch is >= 'A' and <= 'F' or >= 'a' and <= 'f');
        if (hasPrefix)
        {
            text = text[2..];
        }

        return uint.TryParse(
            text,
            looksHex ? NumberStyles.AllowHexSpecifier : NumberStyles.None,
            CultureInfo.InvariantCulture,
            out deviceId);
    }

    /// <summary>设备 → RPC <c>deviceId</c>（原生 <c>GetRpcDeviceId</c>）。</summary>
    public static string GetRpcDeviceId(MiDropDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return device.Id.ToString(CultureInfo.InvariantCulture);
    }

    private static string FirstNotEmpty(params string[] values)
        => values.FirstOrDefault(static value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;

    private static string ReadText(JsonNode? node) => SmartShareJson.ReadString(node);

    private static int ReadInt32(JsonNode? node, int fallback = 0)
        => SmartShareJson.TryReadInt32(node, out var value) ? value : fallback;

    private static uint ReadUInt32(JsonNode? node)
        => SmartShareJson.TryReadUInt64(node, out var value) && value <= uint.MaxValue ? (uint)value : 0u;

    private static long ReadInt64(JsonNode? node)
    {
        if (SmartShareJson.TryReadUInt64(node, out var unsigned))
        {
            return (long)unsigned;
        }

        return SmartShareJson.TryReadInt32(node, out var signed) ? signed : 0L;
    }

    private static bool ReadBoolean(JsonNode? node)
        => SmartShareJson.TryReadBooleanNode(node, out var value) && value;
}
