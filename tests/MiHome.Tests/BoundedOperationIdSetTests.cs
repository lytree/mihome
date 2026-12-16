using MiHome.Desktop.Services;
using Xunit;

namespace MiHome.Tests;

public sealed class BoundedOperationIdSetTests
{
    [Fact]
    public void Add_EvictsOldestId_WhenCapacityExceeded()
    {
        var ids = new BoundedOperationIdSet(3);

        Assert.True(ids.Add("op-1"));
        Assert.True(ids.Add("op-2"));
        Assert.True(ids.Add("op-3"));
        Assert.True(ids.Add("op-4"));

        Assert.Equal(3, ids.Count);
        Assert.False(ids.Contains("op-1"));
        Assert.True(ids.Contains("op-2"));
        Assert.True(ids.Contains("op-3"));
        Assert.True(ids.Contains("op-4"));
    }

    [Fact]
    public void Add_DuplicateDoesNotChangeOrderOrEnqueueTwice()
    {
        var ids = new BoundedOperationIdSet(2);
        ids.Add("op-1");
        ids.Add("op-2");

        Assert.False(ids.Add("op-1"));
        Assert.True(ids.Contains("op-1"));

        ids.Add("op-3");

        // 重复的 op-1 没有第二个队列项；只淘汰最早的一个成员 op-1。
        Assert.False(ids.Contains("op-1"));
        Assert.True(ids.Contains("op-2"));
        Assert.True(ids.Contains("op-3"));
        Assert.Equal(2, ids.Count);
    }

    [Fact]
    public void Add_IgnoresEmptyIds()
    {
        var ids = new BoundedOperationIdSet(2);

        Assert.False(ids.Add(null));
        Assert.False(ids.Add(string.Empty));
        Assert.False(ids.Add("  "));
        Assert.False(ids.Contains(null));
        Assert.Equal(0, ids.Count);
    }
}
