using System.Text.Json;
using MiHome.Channels;
using MiHome.Cloud.Models;
using MiHome.Local;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 通道路由的优先级、降级、冷却与固定行为。
/// </summary>
public class ChannelRouterTests
{
    private const string Did = "123456";

    private sealed class FakeChannel : IDeviceChannel
    {
        private readonly Exception? _failure;

        public FakeChannel(ChannelKind kind, Exception? failure = null, string? handles = Did)
        {
            Kind = kind;
            _failure = failure;
            if (handles is not null)
            {
                Handles.Add(handles);
            }
        }

        public ChannelKind Kind { get; }

        public string Name => Kind.ToString();

        public HashSet<string> Handles { get; } = new(StringComparer.Ordinal);

        public int Calls { get; private set; }

        public IObservable<DeviceEvent>? Events => null;

        public bool CanHandle(string did) => Handles.Contains(did);

        public Task<List<PropertyResult>> GetPropertiesAsync(
            IReadOnlyList<PropertyRequest> requests,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            ThrowIfNeeded();

            var results = requests
                .Select(r => new PropertyResult
                {
                    Did = r.Did,
                    Siid = r.Siid,
                    Piid = r.Piid,
                    Code = 0,
                    ValueElement = JsonSerializer.SerializeToElement(r.Piid * 10),
                })
                .ToList();
            return Task.FromResult(results);
        }

        public Task<List<ActionResult>> SetPropertiesAsync(
            IReadOnlyList<PropertyWrite> writes,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            ThrowIfNeeded();

            return Task.FromResult(writes
                .Select(w => new ActionResult { Did = w.Did, Siid = w.Siid, Piid = w.Piid, Code = 0 })
                .ToList());
        }

        public Task<ActionResult> RunActionAsync(
            string did,
            int siid,
            int aiid,
            IReadOnlyList<object?>? arguments = null,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            ThrowIfNeeded();
            return Task.FromResult(new ActionResult { Did = did, Siid = siid, Aiid = aiid, Code = 0 });
        }

        private void ThrowIfNeeded()
        {
            if (_failure is not null)
            {
                throw _failure;
            }
        }
    }

    private static PropertyRequest[] SingleRequest() => new[] { new PropertyRequest(Did, 2, 1) };

    private static MiioException Offline() => new("设备无响应") { IsOffline = true };

    [Fact]
    public void Channels_AreOrderedByPriority()
    {
        var router = new MiChannelRouter()
            .Add(new FakeChannel(ChannelKind.CloudHttp))
            .Add(new FakeChannel(ChannelKind.LanMiio));

        Assert.Equal(new[] { ChannelKind.LanMiio, ChannelKind.CloudHttp }, router.Channels.Select(c => c.Kind));
    }

    [Fact]
    public async Task Router_PrefersLanOverCloud()
    {
        var lan = new FakeChannel(ChannelKind.LanMiio);
        var cloud = new FakeChannel(ChannelKind.CloudHttp);
        var router = new MiChannelRouter().Add(lan).Add(cloud);

        var results = await router.GetPropertiesAsync(SingleRequest());

        Assert.Equal(10L, results[0].Value);
        Assert.Equal(1, lan.Calls);
        Assert.Equal(0, cloud.Calls);
        Assert.Equal(ChannelKind.LanMiio, router.LastChannel(Did));
    }

    [Fact]
    public async Task Router_FallsBackWhenLanIsOffline()
    {
        var lan = new FakeChannel(ChannelKind.LanMiio, Offline());
        var cloud = new FakeChannel(ChannelKind.CloudHttp);
        var router = new MiChannelRouter().Add(lan).Add(cloud);

        var results = await router.GetPropertiesAsync(SingleRequest());

        Assert.Equal(10L, results[0].Value);
        Assert.Equal(1, lan.Calls);
        Assert.Equal(1, cloud.Calls);
        Assert.Equal(ChannelKind.CloudHttp, router.LastChannel(Did));
    }

    [Fact]
    public async Task Router_SkipsFailingChannelDuringCooldown()
    {
        var lan = new FakeChannel(ChannelKind.LanMiio, Offline());
        var cloud = new FakeChannel(ChannelKind.CloudHttp);
        var router = new MiChannelRouter().Add(lan).Add(cloud);

        await router.GetPropertiesAsync(SingleRequest());
        await router.GetPropertiesAsync(SingleRequest());

        Assert.Equal(1, lan.Calls);
        Assert.Equal(2, cloud.Calls);
    }

    [Fact]
    public async Task Router_RetriesChannelAfterCooldownExpires()
    {
        var lan = new FakeChannel(ChannelKind.LanMiio, Offline());
        var cloud = new FakeChannel(ChannelKind.CloudHttp);
        var router = new MiChannelRouter { FailoverCooldown = TimeSpan.Zero }.Add(lan).Add(cloud);

        await router.GetPropertiesAsync(SingleRequest());
        await router.GetPropertiesAsync(SingleRequest());

        Assert.Equal(2, lan.Calls);
        Assert.Equal(2, cloud.Calls);
    }

    [Fact]
    public async Task Router_DoesNotFailoverOnBusinessError()
    {
        var lan = new FakeChannel(ChannelKind.LanMiio, new InvalidOperationException("属性不支持"));
        var cloud = new FakeChannel(ChannelKind.CloudHttp);
        var router = new MiChannelRouter().Add(lan).Add(cloud);

        await Assert.ThrowsAsync<InvalidOperationException>(() => router.GetPropertiesAsync(SingleRequest()));

        Assert.Equal(1, lan.Calls);
        Assert.Equal(0, cloud.Calls);
    }

    [Fact]
    public async Task Router_ThrowsWhenNoChannelHandlesDevice()
    {
        var lan = new FakeChannel(ChannelKind.LanMiio, handles: "other");
        var router = new MiChannelRouter().Add(lan);

        await Assert.ThrowsAsync<ChannelUnavailableException>(() => router.GetPropertiesAsync(SingleRequest()));
        Assert.Equal(0, lan.Calls);
    }

    [Fact]
    public async Task Router_PinOverridesPriority()
    {
        var lan = new FakeChannel(ChannelKind.LanMiio);
        var cloud = new FakeChannel(ChannelKind.CloudHttp);
        var router = new MiChannelRouter().Add(lan).Add(cloud).Pin(Did, ChannelKind.CloudHttp);

        await router.GetPropertiesAsync(SingleRequest());

        Assert.Equal(0, lan.Calls);
        Assert.Equal(1, cloud.Calls);
    }

    [Fact]
    public async Task Router_ThrowsWhenAllChannelsFail()
    {
        var lan = new FakeChannel(ChannelKind.LanMiio, Offline());
        var cloud = new FakeChannel(ChannelKind.CloudHttp, Offline());
        var router = new MiChannelRouter().Add(lan).Add(cloud);

        await Assert.ThrowsAsync<ChannelUnavailableException>(() => router.GetPropertiesAsync(SingleRequest()));
    }

    [Fact]
    public async Task Router_KeepsRequestOrderAcrossDevices()
    {
        var cloud = new FakeChannel(ChannelKind.CloudHttp);
        cloud.Handles.Add("second");
        var router = new MiChannelRouter().Add(cloud);

        var requests = new[]
        {
            new PropertyRequest("second", 2, 2),
            new PropertyRequest(Did, 2, 1),
            new PropertyRequest("second", 2, 1),
        };

        var results = await router.GetPropertiesAsync(requests);

        Assert.Equal(requests.Length, results.Count);
        Assert.Equal(new[] { "second", Did, "second" }, results.Select(r => r.Did));
        Assert.Equal(new[] { 2, 1, 1 }, results.Select(r => r.Piid));
    }

    [Fact]
    public void LanChannel_CanHandleOnlyConfiguredDevices()
    {
        var channel = new LanMiioChannel()
            .Add(Did, "192.168.1.50", "00112233445566778899aabbccddeeff");

        Assert.True(channel.CanHandle(Did));
        Assert.False(channel.CanHandle("other"));
        Assert.Equal(MiioProtocol.DefaultPort, channel.GetClient(Did)!.Port);
    }

    [Fact]
    public void LanChannel_ReadsLocalIpAndTokenFromDeviceInfo()
    {
        var device = JsonSerializer.Deserialize<DeviceInfo>(
            """{"did":"123456","model":"yeelink.light.lamp4","localip":"192.168.1.9","token":"00112233445566778899aabbccddeeff"}""")!;

        Assert.Equal("192.168.1.9", LanMiioChannel.GetLocalIp(device));
        Assert.Equal("00112233445566778899aabbccddeeff", LanMiioChannel.GetToken(device));
    }

    [Fact]
    public void CloudChannel_HandlesEveryDevice()
    {
        using var api = new MiHome.Cloud.MijiaApiClient(new MiHome.Cloud.MijiaApiOptions
        {
            AuthFilePath = Path.Combine(Path.GetTempPath(), $"mihome-test-{Guid.NewGuid():N}", "auth.json"),
        });

        var channel = new CloudHttpChannel(api);

        Assert.True(channel.CanHandle("anything"));
        Assert.Null(channel.Events);
    }
}
