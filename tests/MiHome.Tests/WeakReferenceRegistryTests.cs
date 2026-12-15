using System.Runtime.CompilerServices;
using MiHome.Desktop.Controls;
using Xunit;

namespace MiHome.Tests;

public sealed class WeakReferenceRegistryTests
{
    [Fact]
    public void Add_PrunesDeadReferencesAtInterval()
    {
        var registry = new WeakReferenceRegistry<object>(pruneInterval: 8);

        for (var i = 0; i < 7; i++)
        {
            AddCollectedTarget(registry);
        }

        CollectGarbage();
        Assert.Equal(7, registry.ReferenceCount);

        // 第 8 次新增触发压缩；前 7 个目标均已不可达，只有刚加入的目标仍存活。
        AddCollectedTarget(registry);

        Assert.Equal(1, registry.ReferenceCount);
    }

    [Fact]
    public void CollectAliveAndPrune_ReturnsOnlyLiveTargets()
    {
        var registry = new WeakReferenceRegistry<object>();
        var alive = new object();
        registry.Add(alive);
        AddCollectedTarget(registry);
        CollectGarbage();

        var targets = registry.CollectAliveAndPrune();

        Assert.Same(alive, Assert.Single(targets));
        Assert.Equal(1, registry.ReferenceCount);
        GC.KeepAlive(alive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddCollectedTarget(WeakReferenceRegistry<object> registry)
        => registry.Add(new object());

    private static void CollectGarbage()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
