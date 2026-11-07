using System.Linq;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;

namespace MiHome.Interconnect.Client;

/// <summary>
/// 文件互传编解码（HC 主口径）：真实 <c>FileAdapter</c> 形状 + 旧形状兼容。
/// <para>只按 HC 契约解析，不做任何跨后端字段兼容。</para>
/// </summary>
public static class FileTransferCodec
{
    /// <summary><c>getFileTransferStatus</c>：真实 <c>{count,transfers[]}</c> 或旧 <c>{running,status,progress}</c>。</summary>
    public static FileTransferStatus? DecodeStatus(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return null;
        }

        if (obj["transfers"] is JsonArray array)
        {
            var items = new List<FileTransferItem>();
            var count = JsonHelpers.Int(obj["count"]);
            int? maxCount = null;
            foreach (var item in array)
            {
                if (item is not JsonObject entry)
                {
                    continue;
                }

                var fileCount = JsonHelpers.Int(entry["fileCount"]);
                if (fileCount is > 0)
                {
                    maxCount = Math.Max(maxCount ?? 0, fileCount.Value);
                }

                items.Add(new FileTransferItem
                {
                    OperationId = JsonHelpers.String(entry["operationId"]) ??
                        JsonHelpers.String(entry["taskId"]),
                    DeviceId = JsonHelpers.String(entry["deviceId"]),
                    Direction = NormalizeToken(JsonHelpers.String(entry["direction"]), "send"),
                    Status = NormalizeToken(JsonHelpers.String(entry["status"]), "idle"),
                    Progress = JsonHelpers.Double(entry["progress"]),
                    CurrentSize = JsonHelpers.Long(entry["currentSize"]),
                    TotalSize = JsonHelpers.Long(entry["totalSize"]),
                    FileCount = fileCount,
                    FileType = JsonHelpers.String(entry["fileType"]),
                    FileName = JsonHelpers.String(entry["fileName"]),
                    ThumbnailData = JsonHelpers.String(entry["thumbnailData"]) ?? string.Empty,
                    Message = JsonHelpers.String(entry["message"]) ?? JsonHelpers.String(entry["error"]),
                });
            }

            return new FileTransferStatus
            {
                Count = count ?? items.Count,
                Transfers = items,
                Status = items.Count > 0 ? items[0].Status : "idle",
                Running = items.Any(i => i.IsActive),
                Progress = items.FirstOrDefault(i => i.IsActive)?.Progress,
            };
        }

        // 旧形状（Mock / 早期版本）：宽容读取，避免整批失败。
        return new FileTransferStatus
        {
            Running = JsonHelpers.Bool(obj["running"]),
            Status = NormalizeToken(JsonHelpers.String(obj["status"]), "idle"),
            Progress = JsonHelpers.Double(obj["progress"]),
            Count = 0,
            Transfers = [],
        };
    }

    /// <summary><c>transferProgress</c>：<c>taskId</c> 作 operationId 候选，<c>message</c> 并入 error。</summary>
    public static TransferProgress? DecodeProgress(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return null;
        }

        var taskId = JsonHelpers.String(obj["taskId"]);
        var operationId = JsonHelpers.String(obj["operationId"]) ?? taskId;
        if (string.IsNullOrWhiteSpace(operationId) && string.IsNullOrWhiteSpace(taskId))
        {
            return null;
        }

        return new TransferProgress
        {
            OperationId = operationId,
            NativeTaskId = taskId,
            DeviceId = JsonHelpers.String(obj["deviceId"]),
            Direction = NormalizeToken(JsonHelpers.String(obj["direction"]), "send"),
            Status = NormalizeToken(JsonHelpers.String(obj["status"]), "running"),
            Progress = JsonHelpers.Double(obj["progress"]),
            CurrentSize = JsonHelpers.Long(obj["currentSize"]),
            TotalSize = JsonHelpers.Long(obj["totalSize"]),
            FileCount = JsonHelpers.Int(obj["fileCount"]),
            FileName = JsonHelpers.String(obj["fileName"]),
            FileType = JsonHelpers.String(obj["fileType"]),
            ThumbnailData = JsonHelpers.String(obj["thumbnailData"]) ?? string.Empty,
            Error = JsonHelpers.String(obj["error"]) ?? JsonHelpers.String(obj["message"]),
            Message = JsonHelpers.String(obj["message"]),
        };
    }

    /// <summary><c>transferArrived</c>：<c>files</c> 支持数组 / 单对象 / 字符串。</summary>
    public static TransferArrival? DecodeArrival(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return null;
        }

        var operationId = JsonHelpers.String(obj["operationId"]) ?? JsonHelpers.String(obj["taskId"]);
        if (string.IsNullOrWhiteSpace(operationId))
        {
            return null;
        }

        var files = DecodeFiles(obj["files"]);
        var explicitCount = JsonHelpers.Int(obj["fileCount"]);
        var count = explicitCount ?? files.Count;
        var fileName = JsonHelpers.String(obj["fileName"]) ?? files.FirstOrDefault()?.FileName;
        if (count <= 0 && !string.IsNullOrWhiteSpace(fileName))
        {
            count = 1;
        }

        return new TransferArrival
        {
            OperationId = operationId,
            DeviceId = JsonHelpers.String(obj["deviceId"]),
            FileName = fileName,
            FileCount = count,
            Files = files,
        };
    }

    /// <summary>热点确认/连接结果（用 <c>role</c> 而不是 <c>direction</c>）。</summary>
    public static HotspotTransferEvent? DecodeHotspot(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return null;
        }

        var operationId = JsonHelpers.String(obj["operationId"]) ?? JsonHelpers.String(obj["taskId"]);
        if (string.IsNullOrWhiteSpace(operationId))
        {
            return null;
        }

        return new HotspotTransferEvent
        {
            OperationId = operationId,
            DeviceId = JsonHelpers.String(obj["deviceId"]),
            Role = JsonHelpers.String(obj["role"]),
            Success = obj.ContainsKey("success") ? JsonHelpers.Bool(obj["success"]) : null,
            Error = JsonHelpers.String(obj["error"]) ?? JsonHelpers.String(obj["message"]),
        };
    }

    /// <summary>规则 4：<c>role:"send"</c> 且 op/device 齐全时，先补一条 running 占位。</summary>
    public static TransferProgress? ComposeHotspotPending(HotspotTransferEvent? hotspot)
    {
        if (hotspot is null || hotspot.Role != "send" ||
            string.IsNullOrWhiteSpace(hotspot.OperationId) ||
            string.IsNullOrWhiteSpace(hotspot.DeviceId))
        {
            return null;
        }

        return new TransferProgress
        {
            OperationId = hotspot.OperationId,
            DeviceId = hotspot.DeviceId,
            Direction = "send",
            Status = "running",
            Progress = 0,
            TotalSize = 0,
            Error = null,
        };
    }

    /// <summary>规则 4：<c>role:"send"</c> 且 <c>success:false</c> 合成为 failed。</summary>
    public static TransferProgress? ComposeHotspotFailure(HotspotTransferEvent? hotspot)
    {
        if (hotspot is null || hotspot.Role != "send" || hotspot.Success != false)
        {
            return null;
        }

        return new TransferProgress
        {
            OperationId = hotspot.OperationId,
            DeviceId = hotspot.DeviceId,
            Direction = "send",
            Status = "failed",
            Progress = 0,
            Error = string.IsNullOrWhiteSpace(hotspot.Error) ? "热点连接失败" : hotspot.Error,
        };
    }

    /// <summary><c>sendFileTransfer</c> 参数：只发 <c>{deviceId, filePaths}</c>，文件由原生自己读盘。</summary>
    public static JsonObject BuildSendPayload(string? deviceId, IReadOnlyList<string> filePaths)
    {
        var normalized = DeviceIdCodec.Normalize(deviceId);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new InterconnectException(
                InterconnectErrors.InvalidParams,
                "sendFileTransfer requires deviceId",
                new JsonObject { ["reason"] = "missing_device_id" });
        }

        return new JsonObject
        {
            ["deviceId"] = normalized,
            ["filePaths"] = new JsonArray(filePaths.Select(p => (JsonNode)p).ToArray()),
        };
    }

    /// <summary><c>respondToTransfer</c> 参数：原生只认 <c>accept</c>（不是 <c>accepted</c>）。</summary>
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

        var normalized = DeviceIdCodec.Normalize(deviceId);
        if (!string.IsNullOrWhiteSpace(normalized))
        {
            payload["deviceId"] = normalized;
        }

        return payload;
    }

    private static string NormalizeToken(string? value, string fallback)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? fallback : trimmed.ToLowerInvariant();
    }

    private static IReadOnlyList<TransferFile> DecodeFiles(JsonNode? node)
    {
        if (node is JsonArray array)
        {
            var list = new List<TransferFile>();
            foreach (var item in array)
            {
                var file = DecodeFile(item);
                if (file is not null)
                {
                    list.Add(file);
                }
            }

            return list;
        }

        if (node is JsonObject)
        {
            var file = DecodeFile(node);
            return file is null ? [] : [file];
        }

        var name = JsonHelpers.String(node);
        return string.IsNullOrWhiteSpace(name) ? [] : [new TransferFile { FileName = name }];
    }

    private static TransferFile? DecodeFile(JsonNode? node)
    {
        if (node is JsonValue value)
        {
            var name = JsonHelpers.String(value);
            return string.IsNullOrWhiteSpace(name) ? null : new TransferFile { FileName = name };
        }

        if (node is not JsonObject obj)
        {
            return null;
        }

        var fileName = JsonHelpers.String(obj["fileName"]) ?? JsonHelpers.String(obj["name"]);
        return new TransferFile
        {
            FileName = fileName,
            FilePath = JsonHelpers.String(obj["filePath"]) ?? JsonHelpers.String(obj["path"]),
            FileSize = JsonHelpers.Long(obj["fileSize"]) ?? JsonHelpers.Long(obj["size"]),
            FileType = JsonHelpers.String(obj["fileType"]),
        };
    }
}
