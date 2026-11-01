using MiHome.Interconnect.Client;

namespace MiHome.Interconnect.Hosting;

/// <summary>
/// 传输进度归一化（移植自 InterconnectService.ts 的 normalizeTransferProgressPayload /
/// normalizeHotspotOperationId）。原生宿主上报的 taskId、缺省 deviceId、缺省 totalSize
/// 都在这里补齐成 UI 可以直接消费的 operationId 视图。
/// </summary>
public sealed class TransferProgressNormalizer
{
    private readonly Dictionary<string, string> _deviceByOperationId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _canonicalByNativeHotspotId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _nativeHotspotByCanonicalId = new(StringComparer.Ordinal);

    private int _generation;
    private long? _lastSendTotalSize;
    private string? _lastSendDeviceId;
    private string? _lastSendOperationId;

    /// <summary>开始一次发送前调用：作废上一代发送上下文，返回本次代次。</summary>
    public int BeginSend(string deviceId)
    {
        _lastSendDeviceId = deviceId;
        _lastSendTotalSize = null;
        _lastSendOperationId = null;
        return ++_generation;
    }

    /// <summary>文件体积统计完成时调用；代次已过期则忽略（对应上游的 generation 判定）。</summary>
    public void RecordSendPreparation(int generation, long? totalSize)
    {
        if (generation == _generation)
        {
            _lastSendTotalSize = totalSize;
        }
    }

    /// <summary>原生接受发送任务后调用。</summary>
    public void RecordSendAccepted(int generation, string deviceId, string? operationId)
    {
        if (operationId is null || string.IsNullOrEmpty(operationId))
        {
            return;
        }

        _deviceByOperationId[operationId] = deviceId;
        if (generation == _generation)
        {
            _lastSendOperationId = operationId;
        }
    }

    /// <summary>把原生进度事件补齐成稳定视图（不修改入参）。</summary>
    public TransferProgress Normalize(TransferProgress raw)
    {
        var taskId = FirstNonEmpty(raw.OperationId, raw.NativeTaskId);
        var deviceId = string.IsNullOrEmpty(raw.DeviceId) ? null : raw.DeviceId;
        var isSend = string.Equals(raw.Direction, "send", StringComparison.Ordinal);
        var operationId = taskId;
        long? currentSize = raw.CurrentSize;
        long? totalSize = raw.TotalSize;

        if (taskId is not null && deviceId is null)
        {
            deviceId = _deviceByOperationId.GetValueOrDefault(taskId);
        }

        if (isSend && deviceId is null && _lastSendDeviceId is not null)
        {
            deviceId = _lastSendDeviceId;
        }

        // 发送场景下原生常只报 currentSize：用发送前统计的总体积兜底，并把无效 currentSize 归零
        if (isSend && deviceId == _lastSendDeviceId && _lastSendTotalSize is not null && totalSize is null)
        {
            totalSize = _lastSendTotalSize;
            if (currentSize is not > 0)
            {
                currentSize = 0;
            }
        }

        if (isSend && taskId is not null && deviceId is not null
            && deviceId == _lastSendDeviceId && _lastSendOperationId is not null
            && taskId != _lastSendOperationId)
        {
            // 原生任务的 id 与首次回执的 operationId 不一致：映射到 operationId，并把原生 id 保留在 nativeTaskId
            _deviceByOperationId[taskId] = deviceId;
            _deviceByOperationId[_lastSendOperationId] = deviceId;
            operationId = _lastSendOperationId;
        }
        else if (taskId is not null && deviceId is not null)
        {
            _deviceByOperationId[taskId] = deviceId;
        }

        var nativeTaskId = raw.NativeTaskId;
        if (operationId != taskId && taskId is not null)
        {
            nativeTaskId = taskId;
        }

        var unchanged = operationId == raw.OperationId
            && deviceId == raw.DeviceId
            && currentSize == raw.CurrentSize
            && totalSize == raw.TotalSize
            && raw.NativeTaskId is null;

        if (unchanged)
        {
            return raw;
        }

        return raw with
        {
            OperationId = operationId,
            NativeTaskId = nativeTaskId,
            DeviceId = deviceId,
            CurrentSize = currentSize,
            TotalSize = totalSize,
        };
    }

    /// <summary>
    /// 热点确认 / 热点连接结果里的 operationId 归一化：原生 id 与规范 operationId 双向映射。
    /// 返回归一化后的 (operationId, deviceId)。
    /// </summary>
    public (string? OperationId, string? DeviceId) NormalizeHotspot(
        string? operationId,
        string? deviceId,
        string? role)
    {
        var device = string.IsNullOrEmpty(deviceId) ? null : deviceId;
        var canonical = operationId is null
            ? null
            : _canonicalByNativeHotspotId.GetValueOrDefault(operationId) ?? operationId;

        if (operationId is not null && device is null)
        {
            device = _deviceByOperationId.GetValueOrDefault(operationId);
        }

        if (canonical is not null && canonical != operationId && device is null)
        {
            device = _deviceByOperationId.GetValueOrDefault(canonical);
        }

        if (string.Equals(role, "send", StringComparison.Ordinal) && _lastSendDeviceId is not null)
        {
            device ??= _lastSendDeviceId;
        }

        if (string.Equals(role, "send", StringComparison.Ordinal)
            && operationId is not null && _lastSendOperationId is not null
            && operationId != _lastSendOperationId)
        {
            _deviceByOperationId[operationId] = device ?? string.Empty;
            _deviceByOperationId[_lastSendOperationId] = device ?? string.Empty;
            canonical = _lastSendOperationId;
            _nativeHotspotByCanonicalId[canonical] = operationId;
            _canonicalByNativeHotspotId[operationId] = canonical;
        }
        else if (operationId is not null && device is not null)
        {
            _deviceByOperationId[operationId] = device;
        }

        return (canonical, device);
    }

    /// <summary>热点确认回执需要发回原生侧时，把规范 id 翻译回原生 id。</summary>
    public string? ToNativeHotspotId(string? operationId)
        => operationId is null ? null : _nativeHotspotByCanonicalId.GetValueOrDefault(operationId) ?? operationId;

    /// <summary>记录某个 operationId 属于哪台设备（收到 transferArrived 之类事件时用）。</summary>
    public void TrackDevice(string? operationId, string? deviceId)
    {
        if (operationId is not null && deviceId is not null && !string.IsNullOrEmpty(operationId))
        {
            _deviceByOperationId[operationId] = deviceId;
        }
    }

    private static string? FirstNonEmpty(string? first, string? second)
    {
        if (!string.IsNullOrEmpty(first))
        {
            return first;
        }

        return string.IsNullOrEmpty(second) ? null : second;
    }
}
