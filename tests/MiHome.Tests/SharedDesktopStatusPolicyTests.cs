using MiHome.Interconnect.Client;
using Xunit;

namespace MiHome.Tests;

public sealed class SharedDesktopStatusPolicyTests
{
    [Theory]
    [InlineData("open")]
    [InlineData("opened")]
    [InlineData("active")]
    [InlineData("ACTIVE")]
    public void ConnectedStatuses_NormalizeToOpen(string status)
        => Assert.Equal("open", SharedDesktopStatusPolicy.Normalize(status));

    [Theory]
    [InlineData("opening", "opening")]
    [InlineData("connecting", "opening")]
    [InlineData("interrupted", "interrupted")]
    [InlineData("failed", "failed")]
    [InlineData("closed", "closed")]
    [InlineData(null, "closed")]
    [InlineData("", "closed")]
    public void KnownStatuses_NormalizeToUiStates(string? status, string expected)
        => Assert.Equal(expected, SharedDesktopStatusPolicy.Normalize(status));

    [Fact]
    public void UnknownStatus_PassesThroughLowercased()
        => Assert.Equal("suspended", SharedDesktopStatusPolicy.Normalize("Suspended"));

    [Theory]
    [InlineData("open-recent-app-command-accepted")]
    [InlineData("failed to open recent app")]
    [InlineData("Open-Recent-App-Command-Accepted")]
    public void RecentAppReasons_AreDetected(string reason)
        => Assert.True(SharedDesktopStatusPolicy.IsRecentAppReason(reason));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("window-active")]
    [InlineData("mirror-closed")]
    [InlineData("main-window-closed")]
    public void DesktopLifecycleReasons_AreNotRecentAppReasons(string? reason)
        => Assert.False(SharedDesktopStatusPolicy.IsRecentAppReason(reason));

    [Theory]
    [InlineData("opening", null)]
    [InlineData("opening", "")]
    [InlineData("opening", "  ")]
    [InlineData("connecting", null)]
    [InlineData("OPENING", null)]
    public void OpeningWithoutReason_IsQueryJitter(string? status, string? reason)
        => Assert.True(SharedDesktopStatusPolicy.IsEmptyOpening(status, reason));

    [Theory]
    [InlineData("opening", "command-accepted")]
    [InlineData("opening", "open-recent-app-command-accepted")]
    [InlineData("active", null)]
    [InlineData("closed", null)]
    [InlineData("failed", null)]
    [InlineData(null, null)]
    public void RealTransitions_AreNotEmptyOpening(string? status, string? reason)
        => Assert.False(SharedDesktopStatusPolicy.IsEmptyOpening(status, reason));
}
