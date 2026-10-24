using Xunit;
using MiHome.Channels;

namespace MiHome.Tests;

public class CloudMqttTests
{
    [Fact]
    public void PropertiesChanged_IsMappedToPropertyEvent()
    {
        const string payload =
            "{\"id\":1,\"method\":\"properties_changed\",\"params\":{\"siid\":2,\"piid\":1,\"value\":true}}";

        var ok = CloudMqttChannel.TryParseNotification(
            "device/123456/up/properties_changed/2/1",
            payload,
            out var notification);

        Assert.True(ok);
        Assert.NotNull(notification);
        Assert.Equal("123456", notification!.Did);
        Assert.Equal(DeviceEventKind.PropertyChanged, notification.Kind);
        Assert.Equal(2, notification.Siid);
        Assert.Equal(1, notification.Piid);
        Assert.Equal(true, notification.Value);
    }

    [Fact]
    public void EventOccured_IsMappedToEventWithArguments()
    {
        const string payload = "{\"params\":{\"siid\":3,\"eiid\":1,\"arguments\":[5,\"ring\"]}}";

        var ok = CloudMqttChannel.TryParseNotification(
            "device/abc/up/event_occured/3/1",
            payload,
            out var notification);

        Assert.True(ok);
        Assert.Equal(DeviceEventKind.Event, notification!.Kind);
        Assert.Equal(1, notification.Piid);
        Assert.Equal(new object?[] { 5L, "ring" }, notification.Arguments!.ToArray());
    }

    [Fact]
    public void StateTopic_CarriesOnlineFlagAndTimestamp()
    {
        const string payload =
            "{\"device_id\":\"123456\",\"device_name\":\"插座\",\"event\":\"online\"," +
            "\"model\":\"cuco.plug.v3\",\"timestamp\":1709001070828,\"uid\":1}";

        Assert.True(CloudMqttChannel.TryParseNotification("device/123456/state", payload, out var online));
        Assert.Equal(DeviceEventKind.Online, online!.Kind);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1709001070828), online.Timestamp);

        Assert.True(CloudMqttChannel.TryParseNotification(
            "device/123456/state",
            "{\"event\":\"offline\"}",
            out var offline));
        Assert.Equal(DeviceEventKind.Offline, offline!.Kind);
    }

    [Theory]
    [InlineData("device/123/up/unknown_type/1/1", "{\"params\":{\"siid\":1,\"piid\":1,\"value\":1}}")]
    [InlineData("device/123/up/properties_changed/1/1", "not-json")]
    [InlineData("device/123/up/properties_changed/1/1", "{\"id\":1}")]
    [InlineData("other/123/up/properties_changed/1/1", "{\"params\":{\"siid\":1,\"piid\":1,\"value\":1}}")]
    public void UnrecognizedMessages_AreIgnored(string topic, string payload)
        => Assert.False(CloudMqttChannel.TryParseNotification(topic, payload, out _));

    [Fact]
    public void NumericValue_KeepsIntegralType()
    {
        Assert.True(CloudMqttChannel.TryParseNotification(
            "device/1/up/properties_changed/2/2",
            "{\"params\":{\"siid\":2,\"piid\":2,\"value\":60}}",
            out var notification));

        Assert.Equal(60L, notification!.Value);
    }

    [Fact]
    public void EventStream_DeliversToAllSubscribers_AndStopsAfterDispose()
    {
        var stream = new EventStream<int>();
        var first = new List<int>();
        var second = new List<int>();

        using (stream.Subscribe(new CallbackObserver<int>(first.Add)))
        {
            var subscription = stream.Subscribe(new CallbackObserver<int>(second.Add));

            stream.Publish(1);
            Assert.Equal(2, stream.ObserverCount);

            subscription.Dispose();
            stream.Publish(2);
        }

        stream.Publish(3);

        Assert.Equal(new[] { 1, 2 }, first);
        Assert.Equal(new[] { 1 }, second);
        Assert.Equal(0, stream.ObserverCount);
    }

    [Fact]
    public void EventStream_IsolatesFailingSubscriber()
    {
        var stream = new EventStream<int>();
        var received = new List<int>();
        Exception? reported = null;
        stream.ObserverError = ex => reported = ex;

        stream.Subscribe(new CallbackObserver<int>(_ => throw new InvalidOperationException("boom")));
        stream.Subscribe(new CallbackObserver<int>(received.Add));

        stream.Publish(7);

        Assert.Equal(new[] { 7 }, received);
        Assert.IsType<InvalidOperationException>(reported);
    }

    [Fact]
    public async Task Router_ExposesEventSourceAndSubscribesOnce()
    {
        var source = new FakeEventSource();
        var router = new MiChannelRouter().AddEventSource(source);

        Assert.Same(source.Stream, router.Events("did-1"));

        var stream = await router.EventsAsync("did-1");
        Assert.Same(source.Stream, stream);
        Assert.Equal(1, source.SubscribeCalls);

        await router.EventsAsync("did-1");
        Assert.Equal(2, source.SubscribeCalls);
    }

    [Fact]
    public void Router_RejectsDuplicateEventSourceKind()
    {
        var router = new MiChannelRouter().AddEventSource(new FakeEventSource());

        Assert.Throws<ArgumentException>(() => router.AddEventSource(new FakeEventSource()));
    }

    [Fact]
    public void Router_WithoutEventSource_ReturnsNullEvents()
    {
        var router = new MiChannelRouter();

        Assert.Null(router.Events("did-1"));
    }

    private sealed class FakeEventSource : IDeviceEventSource
    {
        public EventStream<DeviceEvent> Stream { get; } = new();

        public ChannelKind Kind => ChannelKind.CloudMqtt;

        public string Name => "假事件源";

        public IObservable<DeviceEvent> Events => Stream;

        public int SubscribeCalls { get; private set; }

        public bool Supports(string did) => true;

        public Task SubscribeAsync(string did, CancellationToken cancellationToken = default)
        {
            SubscribeCalls++;
            return Task.CompletedTask;
        }
    }
}
