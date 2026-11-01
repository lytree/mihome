using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;

namespace MiHome.Interconnect.Client;

/// <summary>
/// 文件互传的 JSON 编解码（全部形状来自原生 <c>MiPcContinuity.exe</c> 1.2.0.34 的实测探针）：
/// <list type="bullet">
/// <item><c>getFileTransferStatus</c> → <c>{"count":N,"transfers":[{...}]}</c>（不是契约文档里的 <c>{running,status,progress}</c>）。</item>
/// <item><c>transferProgress</c> → 额外带 <c>fileCount/fileName/fileType/thumbnailData/message</c>。</item>
/// <item><c>transferArrived</c> / 热点事件 → 宽容解析（<c>files</c> 可能是数组、单个对象或字符串）。</item>
/// <item><c>respondToTransfer</c> 只认 <c>accept</c> 字段（传 <c>accepted</c> 会报 "Missing required params: operationId or accept"）。</item>
/// </list>
/// </summary>
public static class FileTransferCodec
{
    private const string SendDirection = "send";

    private const string RunningStatus = "running";

    /// <summary>解码 <c>getFileTransferStatus</c>：兼容真实 <c>{count,transfers}</c> 与旧 <c>{running,status,progress}</c>。</summary>
    public static FileTransferStatus? DecodeStatus(JsonNode? node)
    {
        if (node is not JsonObject root)
        {
            return null;
        }

        if (root["transfers"] is JsonArray array)
        {
            var transfers = new List<FileTransferItem>(array.Count);
            foreach (var entry in array)
            {
                transfers.Add(TryDeserialize<FileTransferItem>(entry) ?? new FileTransferItem());
            }

            var count = TryInt(root["count"]) ?? transfers.Count;
            return new FileTransferStatus { Count = count, Transfers = transfers };
        }

        return TryDeserialize<FileTransferStatus>(root);
    }

    /// <summary>解码单条 <c>transferProgress</c>（未归一化，交给 <c>TransferProgressNormalizer</c>）。</summary>
    public static TransferProgress? DecodeProgress(JsonNode? node)
    {
        if (node is not JsonObject root)
        {
            return null;
        }

        var progress = TryDeserialize<TransferProgress>(root);
        if (progress is null)
        {
            return null;
        }

        // 原生有的版本只给 taskId：作为 operationId 的候选，交给归一化器映射成规范 id
        if (string.IsNullOrEmpty(progress.OperationId) && Str(root["taskId"]) is { } taskId)
        {
            progress = progress with { OperationId = taskId };
        }

        // 失败时原生把原因写在 error，状态列表里则是 message；两者都缺会造成 UI 只显示"失败"
        if (string.IsNullOrEmpty(progress.Error) && !string.IsNullOrEmpty(progress.Message))
        {
            progress = progress with { Error = progress.Message };
        }

        if (progress.Direction is null)
        {
            progress = progress with { Direction = SendDirection };
        }

        if (progress.Status is null)
        {
            progress = progress with { Status = RunningStatus };
        }

        return progress;
    }

    /// <summary>解码 <c>transferArrived</c>（必须带 operationId/taskId，否则忽略该事件）。</summary>
    public static TransferArrival? DecodeArrival(JsonNode? node)
    {
        if (node is not JsonObject root)
        {
            return null;
        }

        var operationId = Str(root["operationId"]) ?? Str(root["taskId"]);
        if (operationId is null)
        {
            return null;
        }

        var files = DecodeFiles(root["files"]);
        var fileName = Str(root["fileName"]);
        var fileCount = TryInt(root["fileCount"]) ?? files?.Count ?? (fileName is null ? 0 : 1);

        return new TransferArrival
        {
            OperationId = operationId,
            DeviceId = Str(root["deviceId"]),
            FileName = fileName,
            FileCount = fileCount,
            Files = files,
        };
    }

    /// <summary>解码热点事件（<c>role</c> 而非 <c>direction</c>）。</summary>
    public static HotspotTransferEvent? DecodeHotspot(JsonNode? node)
    {
        if (node is not JsonObject root)
        {
            return null;
        }

        var operationId = Str(root["operationId"]);
        if (operationId is null)
        {
            return null;
        }

        bool? success = bool.TryParse(Str(root["success"]), out var parsed) ? parsed : null;

        return new HotspotTransferEvent
        {
            OperationId = operationId,
            DeviceId = Str(root["deviceId"]),
            Role = Str(root["role"]),
            Success = success,
            Error = Str(root["error"]),
        };
    }

    /// <summary>
    /// 规则 4（前半）：原生提示"需要确认热点"时先挂一条 <c>running</c>/0% 的进度，
    /// 否则 UI 会停在"等待中"（对应渲染层 <c>TRANSFER_HOTSPOT_CONFIRM_REQUIRED</c> 处理）。
    /// </summary>
    public static TransferProgress? ComposeHotspotPending(HotspotTransferEvent? hotspot)
        => hotspot is { OperationId: not null, DeviceId: not null }
            && string.Equals(hotspot.Role, SendDirection, StringComparison.Ordinal)
                ? new TransferProgress
                {
                    OperationId = hotspot.OperationId,
                    DeviceId = hotspot.DeviceId,
                    Direction = SendDirection,
                    Status = RunningStatus,
                    Progress = 0,
                }
                : null;

    /// <summary>
    /// 规则 4（后半）：<c>role:send</c> 且 <c>success:false</c> 时**额外合成**一条失败进度，
    /// 否则 UI 会一直停在"传输中"（对应 <c>InterconnectService.ts</c> 的合成逻辑）。
    /// </summary>
    public static TransferProgress? ComposeHotspotFailure(HotspotTransferEvent? hotspot)
        => hotspot is { OperationId: not null, Success: false }
            && string.Equals(hotspot.Role, SendDirection, StringComparison.Ordinal)
                ? new TransferProgress
                {
                    OperationId = hotspot.OperationId,
                    DeviceId = hotspot.DeviceId,
                    Direction = SendDirection,
                    Status = "failed",
                    Progress = 0,
                    Error = hotspot.Error,
                }
                : null;

    /// <summary>
    /// 构建 <c>sendFileTransfer</c> 参数：deviceId 会规范化为原生接受的 8 位十六进制，
    /// 文件内容不随参数传输（原生自己从磁盘读，实测日志 "Added file: ..."）。
    /// </summary>
    public static JsonObject BuildSendPayload(string? deviceId, IReadOnlyList<string> filePaths)
    {
        var payload = new JsonObject
        {
            ["deviceId"] = DeviceIdCodec.Normalize(deviceId),
            ["filePaths"] = new JsonArray(filePaths.Select(path => (JsonNode)path).ToArray()),
        };

        return payload;
    }

    /// <summary>
    /// 构建 <c>respondToTransfer</c> 参数。原生实测**只认 <c>accept</c>**
    /// （传 <c>accepted</c> 会返回 "Missing required params: operationId or accept"）。
    /// </summary>
    public static JsonObject BuildRespondPayload(string? operationId, bool accept, string? deviceId = null)
    {
        if (string.IsNullOrWhiteSpace(operationId))
        {
            throw new InterconnectException(
                InterconnectErrors.InvalidParams,
                "respondToTransfer requires operationId",
                new JsonObject { ["reason"] = "missing_operation_id" });
        }

        var payload = new JsonObject
        {
            ["operationId"] = operationId,
            ["accept"] = accept,
        };

        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            payload["deviceId"] = deviceId;
        }

        return payload;
    }

    private static IReadOnlyList<TransferFile>? DecodeFiles(JsonNode? node) => node switch
    {
        JsonArray array => array
            .Select(DecodeFile)
            .Where(file => file is not null)
            .Select(file => file!)
            .ToList(),
        JsonObject obj => [DecodeFile(obj) ?? new TransferFile()],
        JsonValue value when TryString(value) is { } name => [new TransferFile { FileName = name }],
        _ => null,
    };

    private static TransferFile? DecodeFile(JsonNode? node) => node switch
    {
        JsonObject obj => TryDeserialize<TransferFile>(obj),
        JsonValue value when TryString(value) is { } name => new TransferFile { FileName = name },
        _ => null,
    };

    private static T? TryDeserialize<T>(JsonNode? node)
    {
        if (node is null)
        {
            return default;
        }

        try
        {
            return node.Deserialize<T>(InterconnectJson.Options);
        }
        catch (JsonException)
        {
            // 原生在不同版本里字段类型会漂移（例如 progress 变成字符串），宁可当条忽略也不让整批失败
            return default;
        }
    }

    private static int? TryInt(JsonNode? node)
        => int.TryParse(node?.ToString(), out var value) ? value : null;

    private static string? TryString(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrEmpty(text)
            ? text
            : null;

    private static string? Str(JsonNode? node)
    {
        var value = node?.ToString();
        return string.IsNullOrEmpty(value) ? null : value;
    }
}
