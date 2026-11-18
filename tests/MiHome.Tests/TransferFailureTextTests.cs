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

    /// <summary>
    /// 2026-11-17 23:32:05 实测：<c>task.status.get</c> 给 <c>error=404</c>、<c>state=6</c>，
    /// 原生日志是 <c>OnChannelCreateFailed … err_code=33006 "kcp trans timeout"</c>（一个字节都没发）。
    /// </summary>
    [Fact]
    public void Describe_Midrop404_ExplainsChannelNotEstablished()
    {
        var text = TransferFailureText.Describe("404", 0, 3_385_620);

        Assert.Contains("传输通道", text);
        Assert.DoesNotContain("404", text);
        Assert.NotEqual(TransferFailureText.Unknown, text);
    }

    [Fact]
    public void Describe_Midrop402_MatchesChannelReleaseWording()
    {
        Assert.Equal(
            TransferFailureText.Describe("LYRA_CHANNEL_RELEASE", 10, 1_000),
            TransferFailureText.Describe("402", 10, 1_000));
    }

    [Fact]
    public void Describe_UnknownNumericCode_LabelsItsOrigin()
    {
        Assert.Equal("传输失败（原生错误码 500）", TransferFailureText.Describe("500", 10, 1_000));
    }

    /// <summary>
    /// 2026-11-18 22:58:49 实测（PC → Xiaomi 15 / Pad 9 Pro Max）：<c>task.status.get</c> 给
    /// <c>error=302</c>、<c>state=6</c>、一个字节都没发；宿主日志是
    /// <c>OnChannelCreateFailed err_code=3</c>，lyra 侧 <c>15015 "logical conn connection remote reject"</c>
    /// —— 对端主动拒绝了逻辑连接，所以文案要能说清「对方设备正忙」而不是只贴数字。
    /// </summary>
    [Fact]
    public void Describe_Midrop302_ExplainsPeerRejectedConnection()
    {
        var text = TransferFailureText.Describe("302", 0, 3_388_544);

        Assert.Contains("对方设备", text);
        Assert.DoesNotContain("302", text);
        Assert.NotEqual(TransferFailureText.Unknown, text);
    }

    [Fact]
    public void Describe_MidropFileCodes_Translated()
    {
        Assert.Contains("存储空间", TransferFailureText.Describe("1", 0, 1_000));
        Assert.Contains("无法读取文件", TransferFailureText.Describe("3", 0, 1_000));
        Assert.Contains("网络连接异常", TransferFailureText.Describe("403", 0, 1_000));
    }
}
