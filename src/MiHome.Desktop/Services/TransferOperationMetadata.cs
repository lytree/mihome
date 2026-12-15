using System;
using System.Collections.Generic;

namespace MiHome.Desktop.Services;

/// <summary>
/// 传输任务的按 operationId 元数据：首次出现时间与本次发送的本地文件路径。
/// <para>
/// 失败记录及其后续错误码补全仍可能读取这些值，因此由调用方在「任务卡片 + 失败历史」
/// 都不再使用该 ID 时释放。容量只兜底「回执后一直没有任务事件」的孤儿记录。
/// </para>
/// </summary>
internal sealed class TransferOperationMetadata
{
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly int _capacity;
    private long _nextVersion;

    public TransferOperationMetadata(int capacity = 2048)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
    }

    public int Count => _entries.Count;

    public void MarkStarted(string operationId, DateTimeOffset startedAt)
    {
        if (string.IsNullOrWhiteSpace(operationId))
        {
            return;
        }

        if (_entries.TryGetValue(operationId, out var entry))
        {
            if (entry.StartedAt is null)
            {
                _entries[operationId] = entry with { StartedAt = startedAt };
            }

            return;
        }

        Add(operationId, new Entry(startedAt, null));
    }

    public void RememberSendPaths(string operationId, IReadOnlyList<string> paths)
    {
        if (string.IsNullOrWhiteSpace(operationId))
        {
            return;
        }

        if (_entries.TryGetValue(operationId, out var entry))
        {
            _entries[operationId] = entry with { SendPaths = paths };
            return;
        }

        Add(operationId, new Entry(null, paths));
    }

    public bool TryGetStartedAt(string operationId, out DateTimeOffset startedAt)
    {
        if (_entries.TryGetValue(operationId, out var entry) && entry.StartedAt is { } value)
        {
            startedAt = value;
            return true;
        }

        startedAt = default;
        return false;
    }

    public IReadOnlyList<string>? FindSendPaths(string operationId)
        => _entries.TryGetValue(operationId, out var entry) ? entry.SendPaths : null;

    public void Release(string operationId) => _entries.Remove(operationId);

    public void ReleaseIfUnused(string operationId, bool referencedByTask, bool referencedByHistory)
    {
        if (!referencedByTask && !referencedByHistory)
        {
            Release(operationId);
        }
    }

    private void Add(string operationId, Entry entry)
    {
        _entries.Add(operationId, entry with { Version = ++_nextVersion });

        // Dictionary 删除后重新插入可能复用空槽，枚举顺序不代表最近加入顺序；
        // 用单调版本号明确淘汰最早加入的条目（只在容量兜底时扫描）。
        while (_entries.Count > _capacity)
        {
            string? oldestId = null;
            var oldestVersion = long.MaxValue;
            foreach (var (id, value) in _entries)
            {
                if (value.Version < oldestVersion)
                {
                    oldestId = id;
                    oldestVersion = value.Version;
                }
            }

            if (oldestId is null)
            {
                break;
            }

            _entries.Remove(oldestId);
        }
    }

    private sealed record Entry(DateTimeOffset? StartedAt, IReadOnlyList<string>? SendPaths)
    {
        public long Version { get; init; }
    }
}
