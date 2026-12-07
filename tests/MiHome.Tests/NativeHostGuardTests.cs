using MiHome.Interconnect.Hosting;
using Xunit;

namespace MiHome.Tests;

public sealed class NativeHostGuardTests
{
    private const string InstalledHost =
        @"C:\Program Files\MI\HyperConnect\2.0.5.610\resources\native-interconnect\win32\MiPcContinuity.exe";

    private const string AnotherHost =
        @"D:\tools\native-interconnect\win32\MiPcContinuity.exe";

    [Fact]
    public void DescribeConflict_NoRunningHost_ReturnsNull()
    {
        var reason = NativeHostGuard.DescribeConflict(InstalledHost, [], officialClientRunning: false);

        Assert.Null(reason);
    }

    [Fact]
    public void DescribeConflict_OfficialClientRunning_ExplainsSingletonAndExit()
    {
        var reason = NativeHostGuard.DescribeConflict(
            InstalledHost,
            [new NativeHostGuard.RunningHost(31160, InstalledHost)],
            officialClientRunning: true);

        Assert.NotNull(reason);
        Assert.Contains("HyperConnect", reason);
        Assert.Contains("单实例", reason);
        Assert.Contains("退出", reason);
        Assert.Contains("31160", reason);
    }

    [Fact]
    public void DescribeConflict_OfficialClientRunningWithoutHostYet_StillBlocks()
    {
        // 客户端刚起、宿主还没拉起：谁先占住单实例另一个就废了，所以也要拦住
        var reason = NativeHostGuard.DescribeConflict(InstalledHost, [], officialClientRunning: true);

        Assert.NotNull(reason);
        Assert.Contains("HyperConnect", reason);
        Assert.Contains("退出", reason);
    }

    [Fact]
    public void DescribeConflict_HostFromInstallDirectoryIsNotTreatedAsOfficialClient()
    {
        // 本端宿主本来就在 HyperConnect 安装目录里：只按路径判定会把所有宿主都当成官方客户端的，
        // 所以「客户端没在跑」时这里必须走「其它宿主占位」这条文案，并带上目标路径。
        var reason = NativeHostGuard.DescribeConflict(
            InstalledHost,
            [new NativeHostGuard.RunningHost(1234, InstalledHost)],
            officialClientRunning: false);

        Assert.NotNull(reason);
        Assert.Contains("1234", reason);
        Assert.Contains("MiPcContinuityService", reason);
        Assert.Contains(InstalledHost, reason);
    }

    [Fact]
    public void DescribeConflict_LeftoverFromAnotherCopy_ListsPidAndServiceHint()
    {
        var reason = NativeHostGuard.DescribeConflict(
            InstalledHost,
            [new NativeHostGuard.RunningHost(2468, AnotherHost)],
            officialClientRunning: false);

        Assert.NotNull(reason);
        Assert.Contains("2468", reason);
        Assert.Contains("MiPcContinuityService", reason);
    }

    [Fact]
    public void IsSameExecutable_IgnoresCaseAndRelativeSegments()
    {
        Assert.True(NativeHostGuard.IsSameExecutable(InstalledHost, InstalledHost.ToLowerInvariant()));
        Assert.True(NativeHostGuard.IsSameExecutable(
            InstalledHost,
            @"C:\Program Files\MI\HyperConnect\2.0.5.610\resources\native-interconnect\..\native-interconnect\win32\MiPcContinuity.exe"));
        Assert.False(NativeHostGuard.IsSameExecutable(InstalledHost, AnotherHost));
        Assert.False(NativeHostGuard.IsSameExecutable(null, AnotherHost));
    }
}
