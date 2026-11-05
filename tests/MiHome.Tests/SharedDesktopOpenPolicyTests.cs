using MiHome.Interconnect.Client;
using Xunit;

namespace MiHome.Tests;

public sealed class SharedDesktopOpenPolicyTests
{
    [Fact]
    public void OpenInProgressReason_IsClassifiedAsInProgress_NotFailed()
    {
        var receipt = new NativeReceipt
        {
            Accepted = false,
            Reason = SharedDesktopOpenPolicy.OpenInProgressReason,
        };

        Assert.Equal(SharedDesktopOpenOutcome.InProgress, SharedDesktopOpenPolicy.Classify(receipt));
    }

    [Fact]
    public void AlreadyOpenReason_IsClassifiedAsAlreadyOpen()
    {
        var receipt = new NativeReceipt
        {
            Accepted = false,
            Reason = SharedDesktopOpenPolicy.AlreadyOpenReason,
        };

        Assert.Equal(SharedDesktopOpenOutcome.AlreadyOpen, SharedDesktopOpenPolicy.Classify(receipt));
    }

    [Fact]
    public void AlreadyOpenReason_IsAlreadyOpenEvenWhenAccepted()
    {
        var receipt = new NativeReceipt
        {
            Accepted = true,
            Reason = SharedDesktopOpenPolicy.AlreadyOpenReason,
        };

        Assert.Equal(SharedDesktopOpenOutcome.AlreadyOpen, SharedDesktopOpenPolicy.Classify(receipt));
    }

    [Fact]
    public void AcceptedReceipt_IsAccepted()
    {
        var receipt = new NativeReceipt
        {
            Accepted = true,
            Reason = "command-accepted",
        };

        Assert.Equal(SharedDesktopOpenOutcome.Accepted, SharedDesktopOpenPolicy.Classify(receipt));
    }

    [Fact]
    public void UnknownRejectionReason_IsFailed()
    {
        var receipt = new NativeReceipt
        {
            Accepted = false,
            Reason = "device-not-found",
        };

        Assert.Equal(SharedDesktopOpenOutcome.Failed, SharedDesktopOpenPolicy.Classify(receipt));
    }

    [Fact]
    public void TryBegin_RejectsSecondCallWhileFirstIsInFlight()
    {
        var policy = new SharedDesktopOpenPolicy();

        Assert.True(policy.TryBegin("00010001"));
        Assert.False(policy.TryBegin("00010001"));
        Assert.True(policy.IsInFlight);
    }

    [Fact]
    public void TryBegin_AllowsNewCallAfterEnd()
    {
        var policy = new SharedDesktopOpenPolicy();

        Assert.True(policy.TryBegin("00010001"));
        policy.End("00010001");
        Assert.False(policy.IsInFlight);
        Assert.True(policy.TryBegin("00010001"));
    }

    [Fact]
    public void End_WithDifferentDevice_KeepsInFlightState()
    {
        var policy = new SharedDesktopOpenPolicy();

        Assert.True(policy.TryBegin("00010001"));
        policy.End("00010002");

        Assert.True(policy.IsInFlight);
        Assert.False(policy.TryBegin("00010002"));
    }
}
