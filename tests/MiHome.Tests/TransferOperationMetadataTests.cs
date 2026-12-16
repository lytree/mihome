using MiHome.Desktop.Services;
using Xunit;

namespace MiHome.Tests;

public sealed class TransferOperationMetadataTests
{
    private static readonly DateTimeOffset StartedAt = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void StartedAtAndSendPaths_AreStoredTogetherWithoutOverwritingStart()
    {
        var metadata = new TransferOperationMetadata();
        var later = StartedAt.AddMinutes(1);

        metadata.MarkStarted("op-1", StartedAt);
        metadata.MarkStarted("op-1", later);
        metadata.RememberSendPaths("op-1", [@"C:\tmp\a.txt"]);

        Assert.True(metadata.TryGetStartedAt("op-1", out var startedAt));
        Assert.Equal(StartedAt, startedAt);
        Assert.Equal([@"C:\tmp\a.txt"], metadata.FindSendPaths("op-1"));
        Assert.Equal(1, metadata.Count);
    }

    [Fact]
    public void ReleaseIfUnused_KeepsEntryWhileTaskOrHistoryReferencesIt()
    {
        var metadata = new TransferOperationMetadata();
        metadata.MarkStarted("op-1", StartedAt);

        metadata.ReleaseIfUnused("op-1", referencedByTask: true, referencedByHistory: false);
        Assert.Equal(1, metadata.Count);

        metadata.ReleaseIfUnused("op-1", referencedByTask: false, referencedByHistory: true);
        Assert.Equal(1, metadata.Count);

        metadata.ReleaseIfUnused("op-1", referencedByTask: false, referencedByHistory: false);
        Assert.Equal(0, metadata.Count);
        Assert.False(metadata.TryGetStartedAt("op-1", out _));
        Assert.Null(metadata.FindSendPaths("op-1"));
    }

    [Fact]
    public void Capacity_EvictsOldestOrphanedOperation()
    {
        var metadata = new TransferOperationMetadata(capacity: 2);
        metadata.RememberSendPaths("op-1", ["a.txt"]);
        metadata.MarkStarted("op-2", StartedAt);
        metadata.MarkStarted("op-3", StartedAt);

        Assert.Equal(2, metadata.Count);
        Assert.Null(metadata.FindSendPaths("op-1"));
        Assert.True(metadata.TryGetStartedAt("op-2", out _));
        Assert.True(metadata.TryGetStartedAt("op-3", out _));
    }

    [Fact]
    public void ReReleasedAndReaddedId_MovesToEndWithoutEvictingItsNewEntry()
    {
        var metadata = new TransferOperationMetadata(capacity: 2);
        metadata.MarkStarted("op-1", StartedAt);
        metadata.MarkStarted("op-2", StartedAt);
        metadata.Release("op-1");
        metadata.MarkStarted("op-1", StartedAt);

        metadata.MarkStarted("op-3", StartedAt);

        Assert.Equal(2, metadata.Count);
        Assert.False(metadata.TryGetStartedAt("op-2", out _));
        Assert.True(metadata.TryGetStartedAt("op-1", out _));
        Assert.True(metadata.TryGetStartedAt("op-3", out _));
    }
}
