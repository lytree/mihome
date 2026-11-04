using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using Xunit;

namespace MiHome.Tests;

/// <summary>跨设备剪贴板开关的纯逻辑：能力位 / 回读不一致 / -32601 / 状态落盘往返。</summary>
public class ClipboardSyncPolicyTests
{
    [Fact]
    public void Disconnected_IsRejected()
    {
        var check = ClipboardSyncPolicy.Evaluate(Valid() with { IsConnected = false });

        Assert.Equal(ClipboardSyncBlock.Disconnected, check.Block);
        Assert.Contains("未连接", check.Message);
    }

    [Fact]
    public void NoTargetDevice_IsRejected()
    {
        var check = ClipboardSyncPolicy.Evaluate(Valid() with
        {
            HasTargetDevice = false,
            TargetExists = false,
            TargetOnline = false,
            SupportsClipboard = false,
        });

        Assert.Equal(ClipboardSyncBlock.NoTargetDevice, check.Block);
        Assert.Contains("目标设备", check.Message);
    }

    [Fact]
    public void TargetUnavailable_IsRejected()
    {
        var check = ClipboardSyncPolicy.Evaluate(Valid() with { TargetExists = false });

        Assert.Equal(ClipboardSyncBlock.TargetUnavailable, check.Block);
        Assert.Contains("不可用", check.Message);
    }

    [Fact]
    public void TargetOffline_IsRejected()
    {
        var check = ClipboardSyncPolicy.Evaluate(Valid() with { TargetOnline = false });

        Assert.Equal(ClipboardSyncBlock.TargetOffline, check.Block);
        Assert.Contains("离线", check.Message);
    }

    [Fact]
    public void CapabilityMissing_IsRejected()
    {
        var check = ClipboardSyncPolicy.Evaluate(Valid() with { SupportsClipboard = false });

        Assert.Equal(ClipboardSyncBlock.CapabilityUnsupported, check.Block);
        Assert.Contains("clipboard", check.Message);
        Assert.Contains("「平板」", check.Message);
    }

    [Fact]
    public void CapabilityBitmap_AllowsWhenEverythingIsReady()
    {
        var check = ClipboardSyncPolicy.Evaluate(Valid());

        Assert.True(check.Allowed);
        Assert.Equal(ClipboardSyncBlock.None, check.Block);
    }

    [Fact]
    public void MethodNotFound_IsDescribedAsReadableReason()
    {
        var exception = new InterconnectException(InterconnectErrors.MethodNotFound, "Method not found");

        Assert.Contains("-32601", ClipboardSyncPolicy.DescribeFailure(exception));
    }

    [Fact]
    public void Timeout_IsDescribedAsReadableReason()
    {
        Assert.Contains("超时", ClipboardSyncPolicy.DescribeFailure(new TimeoutException("late")));
    }

    [Fact]
    public void ReadBackMismatch_DoesNotReportEnabled()
    {
        var confirmation = ClipboardSyncPolicy.Confirm(requested: true, readBack: false);

        Assert.False(confirmation.Effective);
        Assert.Contains("不置为开启", confirmation.Message);
    }

    [Fact]
    public void ReadBackMissing_DoesNotReportEnabled()
    {
        var confirmation = ClipboardSyncPolicy.Confirm(requested: true, readBack: null);

        Assert.False(confirmation.Effective);
        Assert.Contains("未回读", confirmation.Message);
    }

    [Fact]
    public void ReadBackMatch_ConfirmsRequestedState()
    {
        var enabled = ClipboardSyncPolicy.Confirm(requested: true, readBack: true);
        var disabled = ClipboardSyncPolicy.Confirm(requested: false, readBack: false);

        Assert.True(enabled.Effective);
        Assert.False(disabled.Effective);
        Assert.Contains("回读一致", enabled.Message);
    }

    [Fact]
    public void DisableNotApplied_ReportsStillEnabled()
    {
        var confirmation = ClipboardSyncPolicy.Confirm(requested: false, readBack: true);

        Assert.True(confirmation.Effective);
        Assert.Contains("仍为开启", confirmation.Message);
    }

    [Fact]
    public void PersistedState_RoundTrips()
    {
        var original = new ClipboardSyncState(true, "10001", "平板");

        var restored = ClipboardSyncState.FromJson(original.ToJson());

        Assert.Equal(original, restored);
        Assert.Contains("\"enabled\":true", original.ToJson());
    }

    [Fact]
    public void PersistedState_HandlesMissingFieldsAndInvalidJson()
    {
        Assert.Equal(ClipboardSyncState.Empty, ClipboardSyncState.FromJson(null));
        Assert.Equal(ClipboardSyncState.Empty, ClipboardSyncState.FromJson("not-json"));
        Assert.Equal(
            new ClipboardSyncState(false, null, null),
            ClipboardSyncState.FromJson("{\"enabled\":false}"));
    }

    private static ClipboardSyncContext Valid() => new()
    {
        IsConnected = true,
        HasTargetDevice = true,
        TargetExists = true,
        TargetOnline = true,
        SupportsClipboard = true,
        TargetName = "平板",
    };
}
