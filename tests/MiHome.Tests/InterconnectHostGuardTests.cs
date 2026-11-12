using MiHome.Interconnect.Hosting;
using Xunit;

namespace MiHome.Tests;

public sealed class InterconnectHostGuardTests
{
    // 旧随包布局下的宿主路径（2026-11-12 起产物里已不存在），只作为「另一份 MiPcContinuity.exe」的样本。
    private const string OtherHost =
        @"F:\Code\Dotnet\MiHome\artifacts\publish\bin\mihome-windows-local-x64-bin\bin\native-interconnect\win32\MiPcContinuity.exe";

    private const string OfficialHost =
        @"C:\Program Files\MI\HyperConnect\2.0.3.566\resources\native-interconnect\win32\MiPcContinuity.exe";

    [Fact]
    public void DescribeConflict_NoRunningHost_ReturnsNull()
    {
        var reason = NativeHostGuard.DescribeConflict(OtherHost, [], officialClientRunning: false);

        Assert.Null(reason);
    }

    [Fact]
    public void DescribeConflict_OfficialClientRunning_ExplainsSingletonAndExit()
    {
        var reason = NativeHostGuard.DescribeConflict(
            OtherHost,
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
        var reason = NativeHostGuard.DescribeConflict(OtherHost, [], officialClientRunning: true);

        Assert.NotNull(reason);
        Assert.Contains("HyperConnect", reason);
        Assert.Contains("退出", reason);
    }

    [Fact]
    public void DescribeConflict_OfficialInstallPath_NoLongerTreatedAsClient()
    {
        // 2026-11-12 起宿主就是系统安装的那一份：路径含 \HyperConnect\ 不再代表官方客户端在跑，
        // 只看 hyperConnect.exe 进程。否则系统安装版会被误判成「客户端占用」而永远连不上。
        var reason = NativeHostGuard.DescribeConflict(
            OfficialHost,
            [new NativeHostGuard.RunningHost(4321, OfficialHost)],
            officialClientRunning: false);

        Assert.NotNull(reason); // 同路径残留仍占着全局单实例
        Assert.Contains("4321", reason);
        Assert.Contains("单实例", reason);
        Assert.DoesNotContain("桌面客户端", reason);
    }

    [Fact]
    public void DescribeConflict_OtherInstallPath_ListsPidAndExecutablePath()
    {
        var reason = NativeHostGuard.DescribeConflict(
            OfficialHost,
            [new NativeHostGuard.RunningHost(1234, OtherHost)],
            officialClientRunning: false);

        Assert.NotNull(reason);
        Assert.Contains("1234", reason);
        Assert.Contains("native-interconnect", reason); // 路径写进文案，方便判断是哪一份占着
    }

    [Fact]
    public void DescribeConflict_LeftoverSameExecutable_ListsPidAndServiceHint()
    {
        var reason = NativeHostGuard.DescribeConflict(
            OtherHost,
            [new NativeHostGuard.RunningHost(2468, OtherHost)],
            officialClientRunning: false);

        Assert.NotNull(reason);
        Assert.Contains("2468", reason);
        Assert.Contains("MiPcContinuityService", reason);
    }

    [Fact]
    public void IsSameExecutable_IgnoresCaseAndRelativeSegments()
    {
        Assert.True(NativeHostGuard.IsSameExecutable(OtherHost, OtherHost.ToLowerInvariant()));
        Assert.True(NativeHostGuard.IsSameExecutable(
            OtherHost,
            @"F:\Code\Dotnet\MiHome\artifacts\publish\bin\..\bin\mihome-windows-local-x64-bin\bin\native-interconnect\win32\MiPcContinuity.exe"));
        Assert.False(NativeHostGuard.IsSameExecutable(OtherHost, OfficialHost));
        Assert.False(NativeHostGuard.IsSameExecutable(null, OfficialHost));
    }
}
