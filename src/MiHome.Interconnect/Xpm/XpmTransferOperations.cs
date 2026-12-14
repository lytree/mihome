using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;

namespace MiHome.Interconnect.Xpm;

public sealed partial class XpmInterconnectCaller
{
    private async Task<JsonNode?> FileTransferStatusAsync(CancellationToken cancellationToken)
    {
        var statuses = await client.InvokeAsync(TaskStatusGet, null, null, cancellationToken)
            .ConfigureAwait(false);

        JsonNode? progresses = null;
        if (!_progressUnavailable && statuses?["statuses"] is JsonArray { Count: > 0 })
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

    private readonly Dictionary<string, long> _lastSeen = new(StringComparer.Ordinal);
    private const int MaxTasks = 4096;

    private void TrackTask(string id)
    {
        lock (_lastSeen)
        {
            _lastSeen[id] = Environment.TickCount64;
            if (_lastSeen.Count > MaxTasks)
                ForgetTask(_lastSeen.MinBy(pair => pair.Value).Key);
        }
    }

    private void ForgetTask(string id)
    {
        _lastSeen.Remove(id);
        _taskDevice.TryRemove(id, out _);
        _taskDirection.TryRemove(id, out _);
        ForgetPending(id);
    }


    /// <summary>记录 task 快照（<c>taskArrived</c> / <c>taskCreated</c> / 状态快照里的 task）。</summary>
    public void RememberTask(JsonNode? task, bool assumeReceive = false)
    {
        var taskId = Text(task?["taskId"]);
        if (string.IsNullOrEmpty(taskId))
        {
            return;
        }

        TrackTask(taskId);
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

        // 短暂缺失的任务仍可能收到延迟事件。
        lock (_lastSeen)
        {
            var cutoff = Environment.TickCount64 - 120_000;
            foreach (var id in _lastSeen.Where(p => p.Value < cutoff).Select(p => p.Key).ToArray())
                ForgetTask(id);
        }

        foreach (var item in statuses)
        {
            var taskId = Text(item?["taskId"]);
            if (string.IsNullOrEmpty(taskId))
            {
                continue;
            }

            TrackTask(taskId);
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

        TrackTask(taskId);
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
}
