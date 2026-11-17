using MiHome.Interconnect.Client;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 「待确认的接收请求」判定：只有对端发起（direction=receive）且停在 waiting/pending 的任务才算。
/// <para>
/// 回归背景（2026-11-17 实测）：本端发起的发送任务同样会经过 state 0/1/2（映射成 waiting），
/// 只看状态就弹接收确认，发送方会看到「xxx 请求发送 N 个文件」并被自己的确认弄成 failed，
/// 表现为「文件互传把文件传给了自己」。
/// </para>
/// </summary>
public sealed class TransferIncomingPolicyTests
{
    [Theory]
    [InlineData("receive", "waiting", true)]
    [InlineData("receive", "pending", true)]
    [InlineData("receive", "Pending", true)]
    [InlineData("Receive", "WAITING", true)]
    [InlineData("receive", "running", false)]
    [InlineData("receive", "failed", false)]
    [InlineData("send", "waiting", false)]
    [InlineData("send", "pending", false)]
    [InlineData("", "waiting", false)]
    [InlineData(null, "waiting", false)]
    [InlineData("receive", null, false)]
    public void IsIncomingWaiting_RequiresReceiveDirection(string? direction, string? status, bool expected)
        => Assert.Equal(expected, TransferIncomingPolicy.IsIncomingWaiting(direction, status));

    [Fact]
    public void IsIncomingWaiting_OutgoingWaitingTask_IsNotAPrompt()
    {
        // 这就是「发给自己」的那条：本端发送，任务停在 waiting 等对端接手。
        var progress = new TransferProgress
        {
            OperationId = "54085",
            DeviceId = "D367017C",
            Direction = "send",
            Status = "waiting",
            FileCount = 1,
            FileName = "qbank.apk",
        };

        Assert.False(TransferIncomingPolicy.IsIncomingWaiting(progress));
    }

    [Fact]
    public void IsIncomingWaiting_IncomingWaitingTask_IsAPrompt()
    {
        var progress = new TransferProgress
        {
            OperationId = "70001",
            DeviceId = "D367017C",
            Direction = "receive",
            Status = "waiting",
            FileCount = 2,
        };

        Assert.True(TransferIncomingPolicy.IsIncomingWaiting(progress));
    }

    [Fact]
    public void IsIncomingWaiting_NullProgress_Throws()
        => Assert.Throws<ArgumentNullException>(() => TransferIncomingPolicy.IsIncomingWaiting((TransferProgress)null!));
}
