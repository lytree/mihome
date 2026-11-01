using System.IO;
using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.SmartShare;
using MiHome.Interconnect.SmartShare.Mock;
using MiHome.Interconnect.SmartShare.Thrift;
using MiHome.Interconnect.Transport;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// SmartShare 客户端与连接池的端到端测试（进程内 Mock 宿主，不需要真实电脑管家）：
/// <c>InvokeJson</c> 往返、宽松成功判定落地、错误码映射、超时、连接复用、后端启动与回调注册。
/// </summary>
public class SmartShareClientTests
{
    [Fact]
    public async Task InvokeAsync_SendsInvokeLiteralAndReturnsResult()
    {
        await using var host = new MockSmartShareHost();
        var options = new SmartShareClientOptions { TransportFactory = host.CreateTransportFactory() };
        await using var client = new SmartShareRpcClient(options);

        var result = await client.InvokeAsync(SmartShareMethods.Ping);

        Assert.NotNull(result);
        Assert.True(result!["ok"]!.GetValue<bool>());
        Assert.Equal(ThriftContract.BusinessInvokeMethod, host.ReceivedThriftMethods[0]);
        Assert.Equal(SmartShareMethods.Ping, host.ReceivedMethods[0]);
    }

    [Fact]
    public async Task InvokeAsync_TreatsCodeZeroAsSuccess()
    {
        await using var host = new MockSmartShareHost
        {
            Handler = (_, _) => new JsonObject { ["code"] = 0, ["state"] = "completed" },
        };

        await using var client = new SmartShareRpcClient(new SmartShareClientOptions
        {
            TransportFactory = host.CreateTransportFactory(),
        });

        var result = await client.InvokeAsync("smartshare.desktop.open");

        Assert.Equal("completed", result!["state"]!.ToString());
    }

    [Fact]
    public async Task InvokeAsync_MapsHostErrorToInterconnectException()
    {
        await using var host = new MockSmartShareHost
        {
            Handler = (_, _) => throw new MockRpcError(-1, "dispatch failed"),
        };

        await using var client = new SmartShareRpcClient(new SmartShareClientOptions
        {
            TransportFactory = host.CreateTransportFactory(),
        });

        var error = await Assert.ThrowsAsync<InterconnectException>(
            () => client.InvokeAsync("smartshare.deviceCenter.getDeviceList"));

        Assert.Equal("-1", error.Code);
        Assert.Contains("dispatch failed", error.Message, StringComparison.Ordinal);
        Assert.False(error.IsRetryable);
    }

    [Fact]
    public async Task InvokeAsync_ReportsTimeoutWhenHostSilent()
    {
        // 只建一对内存流、不启动宿主 → 写入成功但永无回包
        var pair = InMemoryDuplexStream.CreatePair();
        var factory = (ThriftTransportFactory)((_, _) => Task.FromResult<IThriftTransport>(new StreamThriftTransport(pair.Client)));

        await using var client = new SmartShareRpcClient(new SmartShareClientOptions
        {
            TransportFactory = factory,
            CallTimeoutOverrideMs = 200,
        });

        var error = await Assert.ThrowsAsync<InterconnectException>(() => client.InvokeAsync(SmartShareMethods.Ping));

        Assert.Equal(InterconnectErrors.NativeRpcTimeout, error.Code);
    }

    [Fact]
    public async Task Pool_ReusesSingleConnectionForSequentialCalls()
    {
        await using var host = new MockSmartShareHost();
        await using var client = new SmartShareRpcClient(new SmartShareClientOptions
        {
            TransportFactory = host.CreateTransportFactory(),
            PoolSize = 1,
        });

        for (var i = 0; i < 5; i++)
        {
            await client.InvokeAsync(SmartShareMethods.Ping);
        }

        Assert.Equal(1, host.ConnectionCount);
    }

    [Fact]
    public async Task Backend_ComesOnlineAndRegistersCallback()
    {
        await using var host = new MockSmartShareHost();
        await using var backend = new SmartShareBackend(new SmartShareBackendOptions
        {
            Client = new SmartShareClientOptions { TransportFactory = host.CreateTransportFactory() },
            ProcessId = 4321,
            ConnectTimeoutMs = 3_000,
        });

        var state = await backend.StartAsync();

        Assert.Equal(SmartShareBackendState.Online, state);
        Assert.Contains(SmartShareMethods.Ping, host.ReceivedMethods);
        Assert.Contains(SmartShareMethods.CallbackRegister, host.ReceivedMethods);
        Assert.StartsWith(@"\\.\pipe\xpm2_mi_smart_share_callback_thrift_pcm2_4321_", backend.CallbackEndpoint);
        Assert.Equal("XiaomiPCManager2-4321", backend.ClientId);
    }

    [Fact]
    public async Task Backend_GoesDegradedWhenCallbackRegistrationFails()
    {
        var pingCount = 0;
        await using var host = new MockSmartShareHost
        {
            Handler = (method, _) =>
            {
                if (method == SmartShareMethods.Ping)
                {
                    pingCount++;
                    return new JsonObject { ["ok"] = true };
                }

                throw new MockRpcError(-1, "callback register rejected");
            },
        };

        await using var backend = new SmartShareBackend(new SmartShareBackendOptions
        {
            Client = new SmartShareClientOptions { TransportFactory = host.CreateTransportFactory() },
            ConnectTimeoutMs = 3_000,
        });

        var state = await backend.StartAsync();

        Assert.Equal(SmartShareBackendState.Degraded, state);
        Assert.True(pingCount > 0);
        Assert.True(await backend.PingAsync());
    }
}
