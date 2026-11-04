using MiHome.Interconnect.Hosting;
using Xunit;

namespace MiHome.Tests;

public sealed class InterconnectHostGuardTests
{
    private const string BundledHost =
        @"F:\Code\Dotnet\MiHome\artifacts\publish\bin\mihome-windows-local-x64-bin\bin\native-interconnect\win32\MiPcContinuity.exe";

    private const string OfficialHost =
        @"C:\Program Files\MI\HyperConnect\2.0.3.566\resources\native-interconnect\win32\MiPcContinuity.exe";

    [Fact]
    public void DescribeConflict_NoRunningHost_ReturnsNull()
    {
        var reason = NativeHostGuard.DescribeConflict(BundledHost, [], officialClientRunning: false);

        Assert.Null(reason);
    }

    [Fact]
    public void DescribeConflict_OfficialClientRunning_ExplainsSingletonAndExit()
    {
        var reason = NativeHostGuard.DescribeConflict(
            BundledHost,
            [new NativeHostGuard.RunningHost(31160, OfficialHost)],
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
        var reason = NativeHostGuard.DescribeConflict(BundledHost, [], officialClientRunning: true);

        Assert.NotNull(reason);
        Assert.Contains("HyperConnect", reason);
        Assert.Contains("退出", reason);
    }

    [Fact]
    public void DescribeConflict_OfficialInstallPath_DetectedEvenWithoutClientProcess()
    {
        // 客户端刚退出、宿主还没回收的窗口：靠路径也能认出是官方那条
        var reason = NativeHostGuard.DescribeConflict(
            BundledHost,
            [new NativeHostGuard.RunningHost(1234, OfficialHost)],
            officialClientRunning: false);

        Assert.NotNull(reason);
        Assert.Contains("HyperConnect", reason);
    }

    [Fact]
    public void DescribeConflict_LeftoverFromSameBundle_ListsPidAndServiceHint()
    {
        var reason = NativeHostGuard.DescribeConflict(
            BundledHost,
            [new NativeHostGuard.RunningHost(2468, BundledHost)],
            officialClientRunning: false);

        Assert.NotNull(reason);
        Assert.Contains("2468", reason);
        Assert.Contains("MiPcContinuityService", reason);
    }

    [Fact]
    public void IsSameExecutable_IgnoresCaseAndRelativeSegments()
    {
        Assert.True(NativeHostGuard.IsSameExecutable(BundledHost, BundledHost.ToLowerInvariant()));
        Assert.True(NativeHostGuard.IsSameExecutable(
            BundledHost,
            @"F:\Code\Dotnet\MiHome\artifacts\publish\bin\..\bin\mihome-windows-local-x64-bin\bin\native-interconnect\win32\MiPcContinuity.exe"));
        Assert.False(NativeHostGuard.IsSameExecutable(BundledHost, OfficialHost));
        Assert.False(NativeHostGuard.IsSameExecutable(null, OfficialHost));
    }
}
