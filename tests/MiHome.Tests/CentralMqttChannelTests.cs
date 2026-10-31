using MiHome.Central;
using MiHome.Channels;
using MiHome.Cloud.Models;
using MiHome.Tests.Support;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 中枢网关通道的端到端测试：进程内假网关跑真实 TLS + MQTT 5 + MIPS 帧。
/// </summary>
/// <remarks>
/// 这些测试覆盖的正是真机上最容易出错的链路——mTLS 双向认证、请求/应答按消息 ID 关联、
/// 设备列表增量刷新、通知推送到事件流、以及掉线后的自动重连与补订阅。
/// </remarks>
public class CentralMqttChannelTests
{
    private const string DidA = "did-central-a";
    private const string DidB = "did-central-b";

    [Fact]
    public async Task ConnectAsync_NegotiatesMtlsAndSubscribesBroadcastTopics()
    {
        using var pki = TestPki.Create();
        await using var gateway = new FakeCentralGateway(pki);
        gateway.Devices.Add(new FakeDevice(DidA, "客厅灯"));
        gateway.Devices.Add(new FakeDevice(DidB, "卧室灯", Online: false));

        await using var channel = CreateChannel(pki, gateway);
        await channel.ConnectAsync();

        Assert.True(channel.IsConnected);
        Assert.Equal($"127.0.0.1:{gateway.Port}", channel.Endpoint);

        // 客户端证书被网关收到，说明 mTLS 真的跑通了
        Assert.NotNull(gateway.ClientCertificateSubject);
        Assert.Contains("mips.test.0000", gateway.ClientCertificateSubject);

        Assert.Contains(MipsTopics.SelfWildcard(FakeCentralGateway.VirtualDid), gateway.Subscriptions);
        Assert.Contains(MipsTopics.DevListChange, gateway.Subscriptions);

        var devices = await channel.RefreshDeviceListAsync();

        Assert.Equal(2, devices.Count);
        Assert.True(channel.CanHandle(DidA));
        Assert.True(channel.CanHandle(DidB));
        Assert.False(channel.CanHandle("did-unknown"));

        var offline = Assert.Single(devices, device => device.Did == DidB);
        Assert.False(offline.Online);
        Assert.Equal("卧室灯", offline.Name);
        Assert.Equal("test.model", offline.Model);

        // 设备列表拉到后自动补订阅属性 / 事件通知
        Assert.True(await gateway.WaitForSubscriptionAsync(s => s.Contains(MipsTopics.PropertyFilter(DidB))));
        Assert.True(await gateway.WaitForSubscriptionAsync(s => s.Contains(MipsTopics.EventFilter(DidA))));
        Assert.True(await gateway.WaitForSubscriptionAsync(
            s => s.Contains(MipsTopics.DeviceNotifyWildcard(DidA))));
    }

    [Fact]
    public async Task GetPropertiesAsync_ReadsValueThroughProxyGet()
    {
        using var pki = TestPki.Create();
        await using var gateway = new FakeCentralGateway(pki) { PropertyValue = 42 };
        gateway.Devices.Add(new FakeDevice(DidA, "客厅灯"));

        await using var channel = CreateChannel(pki, gateway);
        var results = await channel.GetPropertiesAsync(new[] { new PropertyRequest(DidA, 2, 1) });

        var result = Assert.Single(results);
        Assert.Equal(0, result.Code);
        Assert.Equal(DidA, result.Did);
        Assert.Equal(42L, result.ValueElement!.Value.GetInt64());

        var request = Assert.Single(gateway.Requests);
        Assert.Equal("master/proxy/get", request.Topic);
        Assert.Equal(DidA, request.Payload["did"]!.GetValue<string>());
        Assert.Equal(2, request.Payload["siid"]!.GetValue<int>());
        Assert.Equal(1, request.Payload["piid"]!.GetValue<int>());
    }

    [Fact]
    public async Task SetPropertiesAsync_UsesRpcReqWithSetPropertiesMethod()
    {
        using var pki = TestPki.Create();
        await using var gateway = new FakeCentralGateway(pki);

        await using var channel = CreateChannel(pki, gateway);
        var results = await channel.SetPropertiesAsync(new[] { new PropertyWrite(DidA, 2, 1, true) });

        Assert.Equal(0, Assert.Single(results).Code);

        var request = Assert.Single(gateway.Requests);
        Assert.Equal("master/proxy/rpcReq", request.Topic);
        Assert.Equal("set_properties", request.Payload["rpc"]!["method"]!.GetValue<string>());
        Assert.True(request.Payload["rpc"]!["params"]![0]!["value"]!.GetValue<bool>());
    }

    [Fact]
    public async Task RunActionAsync_SendsActionAndReturnsCode()
    {
        using var pki = TestPki.Create();
        await using var gateway = new FakeCentralGateway(pki);

        await using var channel = CreateChannel(pki, gateway);
        var result = await channel.RunActionAsync(DidA, 2, 1, new object?[] { "arg" });

        Assert.Equal(0, result.Code);
        Assert.Equal(DidA, result.Did);

        var request = Assert.Single(gateway.Requests);
        Assert.Equal("action", request.Payload["rpc"]!["method"]!.GetValue<string>());
        Assert.Equal("arg", request.Payload["rpc"]!["params"]!["in"]![0]!.GetValue<string>());
    }

    [Fact]
    public async Task DevListChange_AddsNewDeviceWithDetailsAndSubscription()
    {
        using var pki = TestPki.Create();
        await using var gateway = new FakeCentralGateway(pki);
        gateway.Devices.Add(new FakeDevice(DidA, "客厅灯"));

        await using var channel = CreateChannel(pki, gateway);
        await channel.RefreshDeviceListAsync();
        Assert.False(channel.CanHandle(DidB));

        gateway.Devices.Add(new FakeDevice(DidB, "卧室灯"));
        await gateway.PushDevListChangeAsync(DidB);

        // 通道应带着 filter 再查一次详情，而不是当成整表替换
        Assert.True(await gateway.WaitForRequestAsync(
            r => r.Any(x => x.Suffix == MipsTopics.ProxyDevList && x.Frame.Payload.Contains("filter"))));

        await WaitUntilAsync(() => channel.CanHandle(DidB));
        Assert.True(channel.CanHandle(DidA));
        Assert.Equal("卧室灯", channel.Devices.Single(d => d.Did == DidB).Name);
        Assert.True(await gateway.WaitForSubscriptionAsync(s => s.Contains(MipsTopics.PropertyFilter(DidB))));
    }

    [Fact]
    public async Task DevListChange_RemovesDeviceWhenGatewayStopsReturningIt()
    {
        using var pki = TestPki.Create();
        await using var gateway = new FakeCentralGateway(pki);
        gateway.Devices.Add(new FakeDevice(DidA, "客厅灯"));
        gateway.Devices.Add(new FakeDevice(DidB, "卧室灯"));

        await using var channel = CreateChannel(pki, gateway);
        await channel.RefreshDeviceListAsync();
        Assert.True(channel.CanHandle(DidB));

        gateway.Devices.RemoveAll(device => device.Did == DidB);
        await gateway.PushDevListChangeAsync(DidB);

        await WaitUntilAsync(() => !channel.CanHandle(DidB));
        Assert.True(channel.CanHandle(DidA));
        Assert.Single(channel.Devices);
    }

    [Fact]
    public async Task Notification_PushedByGateway_ReachesEventStream()
    {
        using var pki = TestPki.Create();
        await using var gateway = new FakeCentralGateway(pki);
        gateway.Devices.Add(new FakeDevice(DidA, "客厅灯"));

        await using var channel = CreateChannel(pki, gateway);
        var collector = new EventCollector();
        using var subscription = channel.Events.Subscribe(collector);

        await channel.ConnectAsync();

        await gateway.PushPropertyAsync(DidA, 2, 1, false);
        var propertyEvent = await collector.NextAsync();

        Assert.Equal(DidA, propertyEvent.Did);
        Assert.Equal(DeviceEventKind.PropertyChanged, propertyEvent.Kind);
        Assert.Equal(2, propertyEvent.Siid);
        Assert.Equal(1, propertyEvent.Piid);
        Assert.Equal(false, propertyEvent.Value);

        await gateway.PushEventAsync(DidA, 3, 1, "pressed");
        var buttonEvent = await collector.NextAsync();

        Assert.Equal(DeviceEventKind.Event, buttonEvent.Kind);
        Assert.Equal(3, buttonEvent.Siid);
        Assert.Equal(1, buttonEvent.Piid);
        Assert.Equal("pressed", Assert.Single(buttonEvent.Arguments!));
    }

    [Fact]
    public async Task ActionGroupList_And_ExecActionGroup_WorkLocally()
    {
        using var pki = TestPki.Create();
        await using var gateway = new FakeCentralGateway(pki);
        gateway.ActionGroups.Clear();
        gateway.ActionGroups.AddRange(new[] { "1001", "1002" });

        await using var channel = CreateChannel(pki, gateway);

        var ids = await channel.GetActionGroupsAsync();
        Assert.Equal(new[] { "1001", "1002" }, ids);

        var reply = await channel.ExecActionGroupAsync("1001");
        Assert.True(reply.IsSuccess);

        var exec = gateway.Requests.Single(r => r.Suffix == MipsTopics.ProxyExecActionGroup);
        Assert.Equal("1001", exec.Payload["id"]!.GetValue<string>());
    }

    [Fact]
    public async Task Request_WithoutReply_ThrowsChannelUnavailable()
    {
        using var pki = TestPki.Create();
        await using var gateway = new FakeCentralGateway(pki) { Handler = _ => null };

        await using var channel = CreateChannel(pki, gateway, TimeSpan.FromMilliseconds(400));

        var error = await Assert.ThrowsAsync<ChannelUnavailableException>(
            () => channel.GetPropertiesAsync(new[] { new PropertyRequest(DidA, 2, 1) }));

        Assert.Equal(ChannelKind.CentralMqtt, error.Kind);
        Assert.Contains("未在", error.Message);
    }

    [Fact]
    public async Task Reconnect_AfterGatewayDrop_RestoresSubscriptions()
    {
        using var pki = TestPki.Create();
        await using var gateway = new FakeCentralGateway(pki);
        gateway.Devices.Add(new FakeDevice(DidA, "客厅灯"));

        await using var channel = CreateChannel(pki, gateway);
        await channel.RefreshDeviceListAsync();
        Assert.True(await gateway.WaitForSubscriptionAsync(s => s.Contains(MipsTopics.PropertyFilter(DidA))));

        var connectionsBefore = gateway.ConnectionCount;
        await gateway.DropConnectionAsync();

        await WaitUntilAsync(() => !channel.IsConnected);
        await WaitUntilAsync(() => gateway.ConnectionCount > connectionsBefore);
        await WaitUntilAsync(() => channel.IsConnected);

        // 重连后要把已知设备重新订阅一遍（网关侧按过滤器出现次数判断）
        Assert.True(await gateway.WaitForSubscriptionAsync(
            s => s.Count(filter => filter == MipsTopics.PropertyFilter(DidA)) >= 2,
            5000));

        var results = await channel.GetPropertiesAsync(new[] { new PropertyRequest(DidA, 2, 1) });
        Assert.Equal(0, Assert.Single(results).Code);
    }

    private static CentralMqttChannel CreateChannel(
        TestPki pki,
        FakeCentralGateway gateway,
        TimeSpan? requestTimeout = null)
        => new(new CentralMipsOptions
        {
            Uid = "10001",
            VirtualDid = FakeCentralGateway.VirtualDid,
            Host = "127.0.0.1",
            Port = gateway.Port,
            CaFilePath = pki.CaPemFile,
            CertDirectory = pki.ClientDirectory,
            AuthFilePath = Path.Combine(pki.ClientDirectory, "auth.json"),
            RequestTimeout = requestTimeout ?? TimeSpan.FromSeconds(5),
            ReconnectDelay = TimeSpan.FromMilliseconds(150),
            KeepAliveSeconds = 0,
            DiscoveryTimeout = TimeSpan.FromSeconds(1),
        });

    // 上限给得比「正常情况该多久」宽：CI 的 2 核 runner 上要跑 mTLS 握手 + MQTT，
    // 3 秒偶尔不够，红了就是假警报。条件永远不成立时照样会失败，只是等得久一点。
    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 15000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (predicate())
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.True(predicate(), $"等待条件超时（{timeoutMs}ms）");
    }

    /// <summary>把事件流落成可按顺序等待的列表。</summary>
    private sealed class EventCollector : IObserver<DeviceEvent>
    {
        private readonly List<DeviceEvent> _events = new();
        private readonly SemaphoreSlim _signal = new(0);

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(DeviceEvent value)
        {
            lock (_events)
            {
                _events.Add(value);
            }

            _signal.Release();
        }

        public async Task<DeviceEvent> NextAsync(int timeoutMs = 15000)
        {
            Assert.True(await _signal.WaitAsync(timeoutMs), "等待事件超时");

            lock (_events)
            {
                var next = _events[0];
                _events.RemoveAt(0);
                return next;
            }
        }
    }
}
