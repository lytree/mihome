using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using Xunit;

namespace MiHome.Tests;

public sealed class InterconnectHeartbeatTests
{
    [Fact]
    public void PingResult_ParsesHostTimestampAndEchoedClientTs()
    {
        var result = PingResult.FromJson(
            new JsonObject { ["ts"] = 1_760_000_000_123, ["clientTs"] = 1_760_000_000_000 },
            clientTs: 1_760_000_000_000,
            roundTripMs: 12);

        Assert.Equal(1_760_000_000_123, result.HostTimestamp);
        Assert.True(result.HasHostTimestamp);
        Assert.Equal(12, result.RoundTripMs);
    }

    [Fact]
    public void PingResult_WithoutHostTs_StillCountsAsReply()
    {
        var result = PingResult.FromJson(new JsonObject { ["clientTs"] = 42 }, clientTs: 42, roundTripMs: 3);

        Assert.False(result.HasHostTimestamp);
        Assert.Equal(42, result.ClientTimestamp);
    }

    [Fact]
    public async Task ProbeOnce_Success_MarksHealthy()
    {
        await using var heartbeat = new InterconnectHeartbeat(_ => Task.CompletedTask);

        await heartbeat.ProbeOnceAsync();

        Assert.Equal(LinkHealth.Healthy, heartbeat.State.Health);
        Assert.Equal(0, heartbeat.State.ConsecutiveFailures);
        Assert.NotNull(heartbeat.State.LastSuccessAt);
        Assert.Equal("链路正常", heartbeat.State.StatusText);
    }

    [Fact]
    public async Task ProbeOnce_Failures_GoDegradedThenLost()
    {
        await using var heartbeat = new InterconnectHeartbeat(
            _ => throw new InterconnectException(InterconnectErrors.NativeRpcTimeout, "ping 超时"),
            failureThreshold: 3);

        await heartbeat.ProbeOnceAsync();
        Assert.Equal(LinkHealth.Degraded, heartbeat.State.Health);
        Assert.Contains("抖动", heartbeat.State.StatusText);

        await heartbeat.ProbeOnceAsync();
        Assert.Equal(LinkHealth.Degraded, heartbeat.State.Health);
        Assert.Equal(2, heartbeat.State.ConsecutiveFailures);

        await heartbeat.ProbeOnceAsync();
        Assert.Equal(LinkHealth.Lost, heartbeat.State.Health);
        Assert.True(heartbeat.State.IsLost);
        // InterconnectException.Message 带 [CODE] 前缀，这里只关心原因文本
        Assert.Contains("ping 超时", heartbeat.State.LastError);
    }

    [Fact]
    public async Task ProbeOnce_Recovery_ResetsFailures()
    {
        var fail = true;
        await using var heartbeat = new InterconnectHeartbeat(
            _ => fail
                ? throw new InterconnectException(InterconnectErrors.NativeRpcTimeout, "超时")
                : Task.CompletedTask,
            failureThreshold: 2);

        await heartbeat.ProbeOnceAsync();
        await heartbeat.ProbeOnceAsync();
        Assert.Equal(LinkHealth.Lost, heartbeat.State.Health);

        fail = false;
        await heartbeat.ProbeOnceAsync();
        Assert.Equal(LinkHealth.Healthy, heartbeat.State.Health);
        Assert.Equal(0, heartbeat.State.ConsecutiveFailures);
        Assert.Null(heartbeat.State.LastError);
    }

    [Fact]
    public async Task ProbeOnce_ProbeTimeout_CountsAsFailure()
    {
        await using var heartbeat = new InterconnectHeartbeat(
            async token => await Task.Delay(TimeSpan.FromSeconds(30), token),
            probeTimeout: TimeSpan.FromMilliseconds(50),
            failureThreshold: 1);

        await heartbeat.ProbeOnceAsync();

        Assert.Equal(LinkHealth.Lost, heartbeat.State.Health);
        Assert.Equal(1, heartbeat.State.ConsecutiveFailures);
    }

    [Fact]
    public async Task Changed_FiresOnHealthTransitionsOnly()
    {
        var healthy = false;
        var seen = new List<LinkHealth>();
        await using var heartbeat = new InterconnectHeartbeat(
            _ => healthy
                ? Task.CompletedTask
                : throw new InterconnectException(InterconnectErrors.NativeRpcTimeout, "超时"),
            failureThreshold: 2);

        heartbeat.Changed += snapshot => seen.Add(snapshot.Health);

        await heartbeat.ProbeOnceAsync();   // Degraded
        await heartbeat.ProbeOnceAsync();   // Lost
        healthy = true;
        await heartbeat.ProbeOnceAsync();   // Healthy

        Assert.Equal([LinkHealth.Degraded, LinkHealth.Lost, LinkHealth.Healthy], seen);
    }

    [Fact]
    public async Task Start_ProbesImmediatelyWithoutWaitingForInterval()
    {
        var probes = 0;
        await using var heartbeat = new InterconnectHeartbeat(
            _ =>
            {
                Interlocked.Increment(ref probes);
                return Task.CompletedTask;
            },
            interval: TimeSpan.FromSeconds(30));

        heartbeat.Start();

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (heartbeat.State.Health != LinkHealth.Healthy && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.Equal(LinkHealth.Healthy, heartbeat.State.Health);
        Assert.True(Volatile.Read(ref probes) >= 1);
    }
}
