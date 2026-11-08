using MiHome.Interconnect.Client;

namespace MiHome.Interconnect.Hosting;

/// <summary>
/// 进度归一化（HC 业务语义）：发送代次、deviceId 回填、totalSize 回填、原生 taskId ↔ operationId 映射、
/// 热点 operationId 双向映射。
/// </summary>
public sealed class TransferProgressNormalizer
{
    private readonly object _gate = new();
    private readonly Dictionary<string, string?> _deviceIdByOperationId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _nativeHotspotOpIdByCanonicalOpId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _canonicalOpIdByNativeHotspotOpId = new(StringComparer.Ordinal);

    private int _generation;
    private string? _lastSendDeviceId;
    private long? _lastSendTotalSize;
    private string? _lastSendOperationId;
    private string? _lastSendFileName;
    private int? _lastSendFileCount;

    /// <summary>开始一次发送：代次 +1，清空本次准备的上次记录。</summary>
    public int BeginSend(string? deviceId)
    {
        lock (_gate)
        {
            _generation++;
            _lastSendDeviceId = deviceId;
            _lastSendTotalSize = null;
            _lastSendOperationId = null;
            _lastSendFileName = null;
            _lastSendFileCount = null;
            return _generation;
        }
    }

    /// <summary>
    /// 发送前的文件总大小 / 文件名 / 数量；只有仍是同一代次才记账（避免并发发送串数据）。
    /// 原生状态与进度事件常常不带文件名，这里留作回填。
    /// </summary>
    public void RecordSendPreparation(int generation, long? totalSize, IReadOnlyList<string>? filePaths = null)
    {
        lock (_gate)
        {
            if (generation != _generation)
            {
                return;
            }

            _lastSendTotalSize = totalSize is > 0 ? totalSize : null;

            if (filePaths is { Count: > 0 })
            {
                _lastSendFileCount = filePaths.Count;
                // 原生可能给 Windows 盘符路径；两种分隔符都切，避免在非 Windows 上拿到整串路径
                var first = filePaths[0];
                var lastSeparator = first.LastIndexOfAny(['\\', '/']);
                _lastSendFileName = lastSeparator >= 0 ? first[(lastSeparator + 1)..] : first;
            }
        }
    }

    /// <summary>原生接受发送后的回执：只有仍是同一代次才记录 operationId 与该设备。</summary>
    public void RecordSendAccepted(int generation, string? deviceId, string? operationId)
    {
        lock (_gate)
        {
            if (generation != _generation)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(operationId))
            {
                _lastSendOperationId = operationId;
                _deviceIdByOperationId[operationId] = deviceId ?? _lastSendDeviceId;
            }

            if (deviceId is not null)
            {
                _lastSendDeviceId = deviceId;
            }
        }
    }

    public void TrackDevice(string operationId, string? deviceId)
    {
        lock (_gate)
        {
            _deviceIdByOperationId[operationId] = deviceId;
        }
    }

    /// <summary>按 HC 规则补齐进度事件；字段都齐时不重建对象。</summary>
    public TransferProgress Normalize(TransferProgress progress)
    {
        if (!string.Equals(progress.Direction, "send", StringComparison.OrdinalIgnoreCase))
        {
            return progress;
        }

        lock (_gate)
        {
            var operationId = progress.OperationId;
            var nativeTaskId = progress.NativeTaskId;
            var deviceId = MiHome.Interconnect.Protocol.DeviceIdCodec.Normalize(progress.DeviceId) ?? progress.DeviceId;
            var totalSize = progress.TotalSize;
            var fileName = progress.FileName;
            var fileCount = progress.FileCount;

            if (deviceId is null && operationId is not null &&
                _deviceIdByOperationId.TryGetValue(operationId, out var tracked))
            {
                deviceId = tracked;
            }

            deviceId ??= _lastSendDeviceId;
            deviceId = MiHome.Interconnect.Protocol.DeviceIdCodec.Normalize(deviceId) ?? deviceId;

            if (operationId is not null && nativeTaskId is not null &&
                !string.Equals(operationId, nativeTaskId, StringComparison.Ordinal) &&
                _lastSendOperationId is not null &&
                MiHome.Interconnect.Protocol.DeviceIdCodec.AreEquivalent(deviceId, _lastSendDeviceId))
            {
                // 原生 taskId 与回执 operationId 不一致：统一到规范 operationId，原值保留在 nativeTaskId。
                operationId = _lastSendOperationId;
            }

            if (totalSize is null &&
                _lastSendTotalSize is > 0 &&
                MiHome.Interconnect.Protocol.DeviceIdCodec.AreEquivalent(deviceId, _lastSendDeviceId))
            {
                totalSize = _lastSendTotalSize;
            }

            // 原生状态 / 进度事件常常不带文件名与文件数，用发送前的路径回填。
            if (_lastSendDeviceId is not null &&
                MiHome.Interconnect.Protocol.DeviceIdCodec.AreEquivalent(deviceId, _lastSendDeviceId))
            {
                if (string.IsNullOrWhiteSpace(fileName))
                {
                    fileName = _lastSendFileName;
                }

                fileCount ??= _lastSendFileCount;
            }

            if (deviceId == progress.DeviceId &&
                totalSize == progress.TotalSize &&
                operationId == progress.OperationId &&
                nativeTaskId == progress.NativeTaskId &&
                fileName == progress.FileName &&
                fileCount == progress.FileCount)
            {
                return progress;
            }

            return progress.With(
                operationId: operationId,
                deviceId: deviceId,
                totalSize: totalSize,
                nativeTaskId: nativeTaskId,
                fileName: fileName,
                fileCount: fileCount);
        }
    }

    /// <summary>对 <c>getFileTransferStatus.transfers[]</c> 做同样的回填（快照里通常没有文件名）。</summary>
    public FileTransferItem NormalizeItem(FileTransferItem item)
    {
        lock (_gate)
        {
            var deviceId = MiHome.Interconnect.Protocol.DeviceIdCodec.Normalize(item.DeviceId) ?? item.DeviceId;
            var fileName = item.FileName;
            var fileCount = item.FileCount;

            if (_lastSendDeviceId is not null &&
                MiHome.Interconnect.Protocol.DeviceIdCodec.AreEquivalent(deviceId, _lastSendDeviceId))
            {
                if (string.IsNullOrWhiteSpace(fileName))
                {
                    fileName = _lastSendFileName;
                }

                fileCount ??= _lastSendFileCount;
            }

            if (deviceId == item.DeviceId && fileName == item.FileName && fileCount == item.FileCount)
            {
                return item;
            }

            return new FileTransferItem
            {
                OperationId = item.OperationId,
                DeviceId = deviceId,
                Direction = item.Direction,
                Status = item.Status,
                Progress = item.Progress,
                CurrentSize = item.CurrentSize,
                TotalSize = item.TotalSize,
                FileCount = fileCount,
                FileType = item.FileType,
                FileName = fileName,
                ThumbnailData = item.ThumbnailData,
                Message = item.Message,
            };
        }
    }

    /// <summary>登记热点事件的规范 ID ↔ 原生 ID 映射。</summary>
    public void RegisterHotspotOperation(string nativeOperationId, string canonicalOperationId)
    {
        lock (_gate)
        {
            _nativeHotspotOpIdByCanonicalOpId[canonicalOperationId] = nativeOperationId;
            _canonicalOpIdByNativeHotspotOpId[nativeOperationId] = canonicalOperationId;
        }
    }

    public string ToNativeHotspotId(string canonicalOperationId)
    {
        lock (_gate)
        {
            return _nativeHotspotOpIdByCanonicalOpId.TryGetValue(canonicalOperationId, out var native)
                ? native
                : canonicalOperationId;
        }
    }

    public string ToCanonicalHotspotId(string nativeOperationId)
    {
        lock (_gate)
        {
            return _canonicalOpIdByNativeHotspotOpId.TryGetValue(nativeOperationId, out var canonical)
                ? canonical
                : nativeOperationId;
        }
    }

    /// <summary>把热点事件里的 operationId 换成对外规范 ID（事件其它字段不动）。</summary>
    public HotspotTransferEvent NormalizeHotspot(HotspotTransferEvent hotspot)
    {
        lock (_gate)
        {
            if (!_canonicalOpIdByNativeHotspotOpId.TryGetValue(hotspot.OperationId, out var canonical))
            {
                return hotspot;
            }

            return new HotspotTransferEvent
            {
                OperationId = canonical,
                DeviceId = hotspot.DeviceId,
                Role = hotspot.Role,
                Success = hotspot.Success,
                Error = hotspot.Error,
            };
        }
    }
}
