using System;
using System.Collections.Generic;

namespace MiHome.Desktop.Controls;

/// <summary>
/// 只以弱引用保存 UI 元素的登记表。调用方负责在访问期间同步；
/// 每达到一次新增阈值就清理失效引用，避免长期不切换主题时包装对象无限累积。
/// </summary>
internal sealed class WeakReferenceRegistry<T> where T : class
{
    private readonly List<WeakReference<T>> _references = [];
    private readonly int _pruneInterval;
    private int _additionsSincePrune;

    public WeakReferenceRegistry(int pruneInterval = 256)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pruneInterval);
        _pruneInterval = pruneInterval;
    }

    public int ReferenceCount => _references.Count;

    public void Add(T target)
    {
        _references.Add(new WeakReference<T>(target));
        if (++_additionsSincePrune >= _pruneInterval)
        {
            PruneDead();
        }
    }

    /// <summary>取出当前仍存活的目标，并移除所有失效引用（主题切换时使用）。</summary>
    public List<T> CollectAliveAndPrune()
    {
        var alive = new List<T>(_references.Count);
        foreach (var reference in _references)
        {
            if (reference.TryGetTarget(out var target))
            {
                alive.Add(target);
            }
        }

        PruneDead();
        return alive;
    }

    private void PruneDead()
    {
        _references.RemoveAll(reference => !reference.TryGetTarget(out _));
        _additionsSincePrune = 0;
    }
}
