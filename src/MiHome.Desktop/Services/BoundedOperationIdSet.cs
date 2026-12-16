using System;
using System.Collections.Generic;

namespace MiHome.Desktop.Services;

/// <summary>
/// 按加入顺序淘汰的有界 operationId 集合。
/// <para>
/// 接收应答 / 完成通知的去重需要记住历史 ID，但应用级服务不能随传输次数无限累积。
/// 容量只作为异常长期运行的兜底，不根据状态快照主动删除：某些后端会返回不完整的
/// 任务列表，过早遗忘仍停留在 waiting 的 ID 会导致重复弹接收确认。
/// </para>
/// </summary>
internal sealed class BoundedOperationIdSet
{
    private readonly int _capacity;
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly Queue<string> _order = new();

    public BoundedOperationIdSet(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
    }

    public int Count => _ids.Count;

    public bool Contains(string? id) => id is not null && _ids.Contains(id);

    /// <summary>首次加入返回 <see langword="true"/>；重复 ID 不改变其淘汰顺序。</summary>
    public bool Add(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || !_ids.Add(id))
        {
            return false;
        }

        _order.Enqueue(id);
        while (_ids.Count > _capacity && _order.Count > 0)
        {
            var oldest = _order.Dequeue();

            // 重复 ID 没有再次入队，因此队列中的旧项与集合成员一一对应。
            _ids.Remove(oldest);
        }

        return true;
    }
}
