using MiHome.Interconnect.Client;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 「HC 优先、smartshare 只补充」的口径：连接状态与账号态来源不允许被补充通道反向覆盖。
/// </summary>
public sealed class BackendPriorityTests
{
    [Fact]
    public void IsConnected_OnlyDependsOnHyperConnect()
    {
        var hcOnly = new BackendPriority.Snapshot(HyperConnectConnected: true, SmartShareReady: false);
        var none = new BackendPriority.Snapshot(HyperConnectConnected: false, SmartShareReady: true);

        Assert.True(BackendPriority.IsConnected(hcOnly));
        Assert.False(BackendPriority.IsConnected(none));
    }

    [Fact]
    public void DescribeConnection_HyperConnectConnected_IsNeverReportedAsDisconnected()
    {
        var snapshot = new BackendPriority.Snapshot(
            HyperConnectConnected: true,
            HyperConnectStatus: "已连接 HyperConnect 原生宿主（注册表 App Paths）",
            SmartShareReady: false,
            SmartShareError: "[NATIVE_HOST_NOT_FOUND] 互联管道不可用");

        var text = BackendPriority.DescribeConnection(snapshot);

        Assert.False(text.StartsWith("未连接", StringComparison.Ordinal));
        Assert.Contains("已连接 HyperConnect 原生宿主", text, StringComparison.Ordinal);
        // 补充通道只能在附加信息里出现，不能影响主结论
        Assert.Contains("补充通道：小米互传宿主不可用", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DescribeConnection_WithSmartShareReady_MentionsSupplementOnline()
    {
        var snapshot = new BackendPriority.Snapshot(
            HyperConnectConnected: true,
            HyperConnectStatus: "已连接 HyperConnect 原生宿主",
            SmartShareReady: true);

        var text = BackendPriority.DescribeConnection(snapshot);

        Assert.Contains("已连接 HyperConnect 原生宿主", text, StringComparison.Ordinal);
        Assert.Contains("补充通道：小米互传宿主在线", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DescribeConnection_HyperConnectUnavailable_ReportsDisconnectedWithReason()
    {
        var snapshot = new BackendPriority.Snapshot(
            HyperConnectConnected: false,
            HyperConnectStatus: "尚未连接 HyperConnect 原生宿主",
            HyperConnectError: "未找到 HyperConnect 原生宿主（MiPcContinuity.exe）",
            SmartShareReady: true);

        var text = BackendPriority.DescribeConnection(snapshot);

        Assert.StartsWith("未连接（", text, StringComparison.Ordinal);
        Assert.Contains("MiPcContinuity.exe", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DescribeConnection_SmartShareStillStarting_DoesNotClaimComputerManagerMissing()
    {
        var snapshot = new BackendPriority.Snapshot(
            HyperConnectConnected: true,
            HyperConnectStatus: "已连接 HyperConnect 原生宿主",
            SmartShareReady: false,
            SmartShareError: null);

        var text = BackendPriority.DescribeConnection(snapshot);

        Assert.Contains("已连接 HyperConnect 原生宿主", text, StringComparison.Ordinal);
        Assert.Contains("补充通道：小米互传宿主未就绪", text, StringComparison.Ordinal);
        Assert.DoesNotContain("未找到小米电脑管家", text, StringComparison.Ordinal);
    }

    [Fact]
    public void PickAccountSource_HyperConnectAvailable_WinsEvenIfSmartShareReady()
    {
        var source = BackendPriority.PickAccountSource(
            hyperConnectConnected: true,
            hyperConnectAccountAvailable: true,
            smartShareReady: true);

        Assert.Equal(BackendPriority.AccountSource.HyperConnect, source);
    }

    [Fact]
    public void PickAccountSource_HyperConnectConnectedButMethodMissing_FallsBackToSmartShare()
    {
        var source = BackendPriority.PickAccountSource(
            hyperConnectConnected: true,
            hyperConnectAccountAvailable: false,
            smartShareReady: true);

        Assert.Equal(BackendPriority.AccountSource.SmartShare, source);
    }

    [Fact]
    public void PickAccountSource_HyperConnectDisconnected_FallsBackToSmartShare()
    {
        var source = BackendPriority.PickAccountSource(
            hyperConnectConnected: false,
            hyperConnectAccountAvailable: false,
            smartShareReady: true);

        Assert.Equal(BackendPriority.AccountSource.SmartShare, source);
    }

    [Fact]
    public void PickAccountSource_NeitherAvailable_ReturnsNone()
    {
        var source = BackendPriority.PickAccountSource(
            hyperConnectConnected: false,
            hyperConnectAccountAvailable: false,
            smartShareReady: false);

        Assert.Equal(BackendPriority.AccountSource.None, source);
    }
}
