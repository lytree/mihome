using Xunit;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MiHome.Cloud.Mqtt;

namespace MiHome.Tests;

public class MqttClientPublishTests
{
    [Fact]
    public async Task Publish_Qos1_WaitsForPubAck()
    {
        await using var broker = await FakeBroker.StartAsync();
        await using var client = await ConnectAsync(broker.Port);

        await client.PublishAsync("master/proxy/get", Encoding.UTF8.GetBytes("hi"), MqttQos.AtLeastOnce);

        var received = Assert.Single(broker.Publishes);
        Assert.Equal("master/proxy/get", received.Topic);
        Assert.Equal("hi", Encoding.UTF8.GetString(received.Payload));
        Assert.Equal(MqttQos.AtLeastOnce, received.Qos);
        Assert.True(broker.PubAckSeen);
    }

    [Fact]
    public async Task Publish_Qos2_RunsFullHandshake()
    {
        await using var broker = await FakeBroker.StartAsync();
        await using var client = await ConnectAsync(broker.Port);

        await client.PublishAsync("master/proxy/rpcReq", Encoding.UTF8.GetBytes("{}"), MqttQos.ExactlyOnce);

        Assert.Single(broker.Publishes);
        Assert.True(broker.PubAckSeen, "应收到 PUBREC");
        Assert.True(broker.PubRelSeen, "客户端应回 PUBREL");
        Assert.True(broker.PubCompSent, "应回 PUBCOMP 收尾");
    }

    [Fact]
    public async Task Publish_Qos0_DoesNotWaitForAck()
    {
        await using var broker = await FakeBroker.StartAsync();
        await using var client = await ConnectAsync(broker.Port);

        await client.PublishAsync("t", Encoding.UTF8.GetBytes("x"), MqttQos.AtMostOnce);

        await broker.WaitForPublishAsync();
        Assert.Equal(MqttQos.AtMostOnce, broker.Publishes[0].Qos);
    }

    [Fact]
    public async Task Publish_WithoutConnection_Throws()
    {
        await using var client = new MqttClient(new MqttClientOptions
        {
            Host = "127.0.0.1",
            ClientId = "test",
            UseTls = false,
        });

        var error = await Assert.ThrowsAsync<MqttException>(
            () => client.PublishAsync("t", new byte[] { 1 }, MqttQos.AtLeastOnce));

        Assert.Contains("尚未连接", error.Message);
    }

    private static async Task<MqttClient> ConnectAsync(int port)
    {
        var client = new MqttClient(new MqttClientOptions
        {
            Host = "127.0.0.1",
            Port = port,
            ClientId = "mihome-test",
            UseTls = false,
            KeepAliveSeconds = 0,
        });

        await client.ConnectAsync();
        return client;
    }

    /// <summary>只实现本测试需要的报文：CONNECT / PUBLISH / PUBREL / PING。</summary>
    private sealed class FakeBroker : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private TcpClient? _client;

        private FakeBroker(TcpListener listener)
        {
            _listener = listener;
            _loop = Task.Run(() => AcceptAsync(_cts.Token));
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public List<(string Topic, byte[] Payload, MqttQos Qos)> Publishes { get; } = new();

        public bool PubAckSeen { get; private set; }

        public bool PubRelSeen { get; private set; }

        public bool PubCompSent { get; private set; }

        public static Task<FakeBroker> StartAsync()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return Task.FromResult(new FakeBroker(listener));
        }

        public async Task WaitForPublishAsync()
        {
            // 原来只等 2 秒，慢一点的 runner 上会偶发超时；条件成立即返回，不吃固定开销
            for (var i = 0; i < 250 && Publishes.Count == 0; i++)
            {
                await Task.Delay(20);
            }
        }

        private async Task AcceptAsync(CancellationToken cancellationToken)
        {
            try
            {
                _client = await _listener.AcceptTcpClientAsync(cancellationToken);
                var stream = _client.GetStream();

                while (!cancellationToken.IsCancellationRequested)
                {
                    var (header, body) = await ReadPacketAsync(stream, cancellationToken);
                    if (header == 0)
                    {
                        continue;
                    }

                    switch (header & 0xF0)
                    {
                        case 0x10: // CONNECT
                            await SendAsync(stream, new byte[] { 0x20, 0x03, 0x00, 0x00, 0x00 }, cancellationToken);
                            break;

                        case 0x30: // PUBLISH
                        {
                            var qos = (MqttQos)((header >> 1) & 0x03);
                            var (topic, payload, packetId) = ParsePublishBody(body, qos);
                            Publishes.Add((topic, payload, qos));

                            if (qos == MqttQos.AtLeastOnce)
                            {
                                // 先置标志再写回包：客户端收到 PUBACK 就会返回，
                                // 反过来的话断言可能抢在赋值之前执行（曾经偶发失败）
                                PubAckSeen = true;
                                await SendAsync(stream, PubAck(0x40, packetId), cancellationToken);
                            }
                            else if (qos == MqttQos.ExactlyOnce)
                            {
                                PubAckSeen = true;
                                await SendAsync(stream, PubAck(0x50, packetId), cancellationToken);
                            }

                            break;
                        }

                        case 0x60: // PUBREL
                            PubRelSeen = true;
                            PubCompSent = true;
                            await SendAsync(stream, PubAck(0x70, (ushort)((body[0] << 8) | body[1])), cancellationToken);
                            break;

                        case 0xC0: // PINGREQ
                            await SendAsync(stream, new byte[] { 0xD0, 0x00 }, cancellationToken);
                            break;
                    }
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
            {
                // 测试结束时的正常关闭
            }
        }

        private static (string Topic, byte[] Payload, ushort PacketId) ParsePublishBody(byte[] body, MqttQos qos)
        {
            var offset = 0;
            var length = (body[offset] << 8) | body[offset + 1];
            offset += 2;
            var topic = Encoding.UTF8.GetString(body, offset, length);
            offset += length;

            ushort packetId = 0;
            if (qos != MqttQos.AtMostOnce)
            {
                packetId = (ushort)((body[offset] << 8) | body[offset + 1]);
                offset += 2;
            }

            // 跳过属性长度与其内容（这里恒为 0）
            offset += 1;
            return (topic, body[offset..], packetId);
        }

        private static byte[] PubAck(byte header, ushort packetId)
            => new[] { header, (byte)0x02, (byte)(packetId >> 8), (byte)(packetId & 0xFF) };

        private static async Task SendAsync(Stream stream, byte[] packet, CancellationToken cancellationToken)
        {
            await stream.WriteAsync(packet, cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }

        private static async Task<(byte Header, byte[] Body)> ReadPacketAsync(
            Stream stream,
            CancellationToken cancellationToken)
        {
            var header = new byte[1];
            if (!await ReadExactlyAsync(stream, header, cancellationToken))
            {
                return (0, Array.Empty<byte>());
            }

            var multiplier = 1;
            var remaining = 0;
            var buffer = new byte[1];
            for (var i = 0; i < 4; i++)
            {
                if (!await ReadExactlyAsync(stream, buffer, cancellationToken))
                {
                    return (0, Array.Empty<byte>());
                }

                remaining += (buffer[0] & 0x7F) * multiplier;
                if ((buffer[0] & 0x80) == 0)
                {
                    break;
                }

                multiplier *= 128;
            }

            var body = new byte[remaining];
            if (remaining > 0 && !await ReadExactlyAsync(stream, body, cancellationToken))
            {
                return (0, Array.Empty<byte>());
            }

            return (header[0], body);
        }

        private static async Task<bool> ReadExactlyAsync(
            Stream stream,
            byte[] buffer,
            CancellationToken cancellationToken)
        {
            var offset = 0;
            while (offset < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(offset), cancellationToken);
                if (read == 0)
                {
                    return false;
                }

                offset += read;
            }

            return true;
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _client?.Dispose();
            _listener.Stop();

            try
            {
                await _loop.WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or AggregateException)
            {
                // 忽略
            }

            _cts.Dispose();
        }
    }
}
