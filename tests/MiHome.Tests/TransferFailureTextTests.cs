using MiHome.Interconnect.Client;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 原生失败码 → 界面文案。样本取自 2026-11-07 12:26:54 的真实日志：
/// <c>[FileAdapter] OnTransferFailed: error=402 normalizedError=LYRA_CHANNEL_RELEASE</c>，
/// 当时 <c>currentSize == totalSize</c>（902064719 字节全部发完）。
/// </summary>
public sealed class TransferFailureTextTests
{
    [Fact]
    public void Describe_ChannelRelease_NotFinished_ExplainsPeerReleasedChannel()
    {
        var text = TransferFailureText.Describe("LYRA_CHANNEL_RELEASE", 41_943_040, 902_064_719);

        Assert.Contains("对端", text);
        Assert.DoesNotContain("LYRA_CHANNEL_RELEASE", text);
    }

    [Fact]
    public void Describe_ChannelRelease_AllBytesSent_SaysAwaitingAck()
    {
        var text = TransferFailureText.Describe("LYRA_CHANNEL_RELEASE", 902_064_719, 902_064_719);

        Assert.StartsWith(TransferFailureText.SentAwaitingAck, text);
        Assert.DoesNotContain("LYRA_CHANNEL_RELEASE", text);
    }

    [Fact]
    public void Describe_AllBytesSent_NoReason_SaysAwaitingAck()
    {
        var text = TransferFailureText.Describe(null, 1_000, 1_000);

        Assert.Equal(TransferFailureText.SentAwaitingAck, text);
    }

    [Fact]
    public void Describe_NoReason_NotFinished_IsUnknown()
    {
        Assert.Equal(TransferFailureText.Unknown, TransferFailureText.Describe(null, 0, 1_000));
        Assert.Equal(TransferFailureText.Unknown, TransferFailureText.Describe("  ", 0, 0));
    }

    [Fact]
    public void Describe_UnknownCode_KeepsRawCodeForTroubleshooting()
    {
        Assert.Equal("SOME_NEW_CODE", TransferFailureText.Describe("SOME_NEW_CODE", 10, 1_000));
    }

    [Fact]
    public void Describe_UnknownCode_AllBytesSent_StatesAwaitingAckWithCode()
    {
        var text = TransferFailureText.Describe("SOME_NEW_CODE", 1_000, 1_000);

        Assert.StartsWith(TransferFailureText.SentAwaitingAck, text);
        Assert.Contains("SOME_NEW_CODE", text);
    }

    [Fact]
    public void Describe_UnknownLyraCode_FallsBackToChannelInterrupted()
    {
        Assert.Equal("传输通道异常断开", TransferFailureText.Describe("LYRA_SOMETHING_ELSE", 10, 1_000));
    }

    [Fact]
    public void Describe_KnownNativeReasons_Translated()
    {
        Assert.Equal("目标设备已不可达", TransferFailureText.Describe("Device not found", 0, 0));
        Assert.Equal("目标设备正在传输别的任务", TransferFailureText.Describe("FILE_TRANSFER_DEVICE_BUSY", 0, 0));
    }
}
