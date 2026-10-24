using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Central;
using MiHome.Cloud.Mqtt;

namespace MiHome.Tests.Support;

/// <summary>假网关收到的一条局域网请求。</summary>
/// <param name="Topic">MQTT 主题（形如 <c>master/proxy/get</c>）。</param>
/// <param name="Frame">解析后的 MIPS 帧。</param>
internal sealed record GatewayRequest(string Topic, MipsMessage Frame)
{
    /// <summary>请求后缀，去掉 <c>master/</c> 前缀。</summary>
    public string Suffix => Topic.StartsWith("master/", StringComparison.Ordinal) ? Topic["master/".Length..] : Topic;

    /// <summary>请求体里的 JSON。</summary>
    public JsonObject Payload => (JsonObject)JsonNode.Parse(Frame.Payload)!;
}

/// <summary>假网关下挂的一台设备。</summary>
/// <param name="Did">设备 did。</param>
/// <param name="Name">设备名称。</param>
/// <param name="Online">是否在线。</param>
internal sealed record FakeDevice(string Did, string Name, bool Online = true);

/// <summary>
/// 进程内的假中枢网关：TLS + MQTT 5 + MIPS 帧，行为对齐真网关的请求/回包路径。
/// </summary>
/// <remarks>
/// <para>
/// 它替身的是「mTLS 握手 + 订阅确认 + 请求经 <c>master/proxy/*</c> 发出、应答回到
/// <c>{虚拟did}/reply</c> 并用消息 ID 关联」这一整条链路，所以用它做的测试覆盖的正是
/// 真机上最容易出错的部分，而不只是 JSON 解析。
/// </para>
/// <para>
/// 只实现通道用到的报文：CONNECT / SUBSCRIBE / PUBLISH / PUBACK / PUBREL / PUBCOMP / PINGREQ / DISCONNECT。
/// 下行统一用 QoS 0，避免测试里去维护 broker 侧的确认状态机。
/// </para>
/// </remarks>
internal sealed class FakeCentralGateway : IAsyncDisposable
{
    /// <summary>测试里固定的虚拟 did（客户端身份）。</summary>
    public const string VirtualDid = "900000000001";

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;
    private readonly X509Certificate2 _serverCertificate;
    private readonly object _gate = new();
    private readonly List<string> _subscriptions = new();
    private readonly List<GatewayRequest> _requests = new();
    private readonly List<GatewaySession> _sessions = new();

    private volatile string? _clientSubject;
    private int _connections;

    /// <summary>启动假网关。</summary>
    /// <param name="pki">服务器证书来源。</param>
    public FakeCentralGateway(TestPki pki)
    {
        ArgumentNullException.ThrowIfNull(pki);

        _serverCertificate = pki.ServerCertificate;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    /// <summary>监听端口。</summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>网关下挂设备，测试可直接增删。</summary>
    public List<FakeDevice> Devices { get; } = new();

    /// <summary>读属性的返回值。</summary>
    public object? PropertyValue { get; set; } = true;

    /// <summary>网关本地场景列表。</summary>
    public List<string> ActionGroups { get; } = new() { "ag-1", "ag-2" };

    /// <summary>
    /// 自定义应答；返回 <c>null</c> 表示「网关不回复」，用于制造超时。
    /// 为 <c>null</c> 时走内置应答。
    /// </summary>
    public Func<GatewayRequest, string?>? Handler { get; set; }

    /// <summary>网关看到的客户端证书主题；未提供证书时为 <c>null</c>。</summary>
    public string? ClientCertificateSubject => _clientSubject;

    /// <summary>累计接受的连接数（可用于验证断线重连）。</summary>
    public int ConnectionCount => Volatile.Read(ref _connections);

    /// <summary>订阅记录（含通配符过滤器）。</summary>
    public IReadOnlyList<string> Subscriptions
    {
        get
        {
            lock (_gate)
            {
                return _subscriptions.ToList();
            }
        }
    }

    /// <summary>收到的请求（按时间顺序）。</summary>
    public IReadOnlyList<GatewayRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return _requests.ToList();
            }
        }
    }

    /// <summary>向当前会话推送一条 MIPS 帧（包裹 JSON 载荷）。</summary>
    public async Task PushAsync(string topic, string payload)
    {
        var session = CurrentSession() ?? throw new InvalidOperationException("网关当前没有已连接的客户端");
        var frame = MipsMessage.Create(payload, MipsIds.Next(), from: "gateway").ToArray();
        await session.SendAsync(MqttProtocol.EncodePublish(topic, frame, MqttQos.AtMostOnce), CancellationToken.None)
            .ConfigureAwait(false);
    }

    /// <summary>推送设备列表变更（只带发生变化的 did，与真网关一致）。</summary>
    public Task PushDevListChangeAsync(params string[] dids)
    {
        var payload = new JsonObject
        {
            ["devList"] = new JsonArray(dids.Select(did => (JsonNode)JsonValue.Create(did)!).ToArray()),
        };

        return PushAsync(MipsTopics.DevListChange, payload.ToJsonString());
    }

    /// <summary>推送属性变化通知。</summary>
    public Task PushPropertyAsync(string did, int siid, int piid, object value)
    {
        var payload = new JsonObject
        {
            ["did"] = did,
            ["siid"] = siid,
            ["piid"] = piid,
            ["value"] = JsonSerializer.SerializeToNode(value),
            ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };

        var topic = $"master/appMsg/notify/iot/{did}/property/{siid}/{piid}";
        return PushAsync(topic, payload.ToJsonString());
    }

    /// <summary>推送事件通知。</summary>
    public Task PushEventAsync(string did, int siid, int eiid, params object[] arguments)
    {
        var payload = new JsonObject
        {
            ["did"] = did,
            ["siid"] = siid,
            ["eiid"] = eiid,
            ["arguments"] = new JsonArray(arguments.Select(a => JsonSerializer.SerializeToNode(a)!).ToArray()),
            ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };

        var topic = $"master/appMsg/notify/iot/{did}/event/{siid}/{eiid}";
        return PushAsync(topic, payload.ToJsonString());
    }

    /// <summary>粗暴断开当前连接（模拟网关掉线 / 网络中断）。</summary>
    public async Task DropConnectionAsync()
    {
        var session = CurrentSession();
        if (session is null)
        {
            return;
        }

        await session.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>等待订阅记录满足条件。</summary>
    public Task<bool> WaitForSubscriptionAsync(Func<IReadOnlyList<string>, bool> predicate, int timeoutMs = 3000)
        => WaitAsync(() => predicate(Subscriptions), timeoutMs);

    /// <summary>等待收到满足条件的请求。</summary>
    public Task<bool> WaitForRequestAsync(Func<IReadOnlyList<GatewayRequest>, bool> predicate, int timeoutMs = 3000)
        => WaitAsync(() => predicate(Requests), timeoutMs);

    private static async Task<bool> WaitAsync(Func<bool> predicate, int timeoutMs)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (predicate())
            {
                return true;
            }

            await Task.Delay(20).ConfigureAwait(false);
        }

        return predicate();
    }

    private GatewaySession? CurrentSession()
    {
        lock (_gate)
        {
            return _sessions.LastOrDefault(s => !s.Closed);
        }
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }

            _ = Task.Run(() => HandleClientAsync(client, cancellationToken), CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        GatewaySession? session = null;
        try
        {
            var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
            await ssl.AuthenticateAsServerAsync(
                    new SslServerAuthenticationOptions
                    {
                        ServerCertificate = _serverCertificate,
                        ClientCertificateRequired = true,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                        {
                            _clientSubject = certificate?.Subject;
                            return true;
                        },
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            session = new GatewaySession(ssl);
            lock (_gate)
            {
                _sessions.Add(session);
            }

            Interlocked.Increment(ref _connections);

            while (!cancellationToken.IsCancellationRequested && !session.Closed)
            {
                var (header, body) = await ReadPacketAsync(ssl, cancellationToken).ConfigureAwait(false);
                if (header == 0)
                {
                    return;
                }

                await DispatchAsync(session, header, body, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException
                                       or ObjectDisposedException or AuthenticationException)
        {
            // 测试结束或主动断开时的正常路径
        }
        finally
        {
            if (session is not null)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }

            client.Dispose();
        }
    }

    private async Task DispatchAsync(
        GatewaySession session,
        byte header,
        byte[] body,
        CancellationToken cancellationToken)
    {
        switch (header & 0xF0)
        {
            case 0x10: // CONNECT
                // MQTT 5 CONNACK：sessionPresent=0, reason=0, 属性长度 0
                await session.SendAsync(new byte[] { 0x20, 0x03, 0x00, 0x00, 0x00 }, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case 0x80: // SUBSCRIBE
            {
                var filters = ParseSubscribe(body, out var packetId);
                lock (_gate)
                {
                    _subscriptions.AddRange(filters);
                }

                var ack = new List<byte> { (byte)(packetId >> 8), (byte)(packetId & 0xFF), 0x00 };
                ack.AddRange(filters.Select(_ => (byte)0x00));
                await session.SendAsync(MqttProtocol.BuildPacket(MqttProtocol.SubAck, ack), cancellationToken)
                    .ConfigureAwait(false);
                break;
            }

            case 0x30: // PUBLISH
            {
                var publish = MqttProtocol.ParsePublish(header, body);
                if (publish.Qos == MqttQos.AtLeastOnce)
                {
                    await session.SendAsync(MqttProtocol.EncodePubAck(publish.PacketId), cancellationToken)
                        .ConfigureAwait(false);
                }

                await HandlePublishAsync(session, publish, cancellationToken).ConfigureAwait(false);
                break;
            }

            case 0x60: // PUBREL
                await session.SendAsync(
                        MqttProtocol.EncodePubComp(MqttProtocol.ParseAckPacketId(body)),
                        cancellationToken)
                    .ConfigureAwait(false);
                break;

            case 0xC0: // PINGREQ
                await session.SendAsync(new byte[] { 0xD0, 0x00 }, cancellationToken).ConfigureAwait(false);
                break;

            case 0xE0: // DISCONNECT
                await session.DisposeAsync().ConfigureAwait(false);
                break;
        }
    }

    private async Task HandlePublishAsync(
        GatewaySession session,
        MqttPublish publish,
        CancellationToken cancellationToken)
    {
        // 客户端对我们下行帧的确认，不需要处理
        if (publish.Topic.EndsWith("/reply", StringComparison.Ordinal))
        {
            return;
        }

        if (!MipsMessage.TryParse(publish.Payload, out var frame) || frame is null)
        {
            return;
        }

        var request = new GatewayRequest(publish.Topic, frame);
        lock (_gate)
        {
            _requests.Add(request);
        }

        var reply = Handler is null ? DefaultRespond(request) : Handler(request);
        if (reply is null)
        {
            return;
        }

        var retTopic = frame.RetTopic ?? MipsTopics.Reply(VirtualDid);
        var replyFrame = MipsMessage.Create(reply, frame.Id, from: "gateway").ToArray();
        await session.SendAsync(
                MqttProtocol.EncodePublish(retTopic, replyFrame, MqttQos.AtMostOnce),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>内置应答：覆盖通道会发的全部请求。</summary>
    private string DefaultRespond(GatewayRequest request) => request.Suffix switch
    {
        MipsTopics.ProxyDevList => BuildDeviceListReply(request),
        MipsTopics.ProxyGet => new JsonObject { ["code"] = 0, ["value"] = JsonSerializer.SerializeToNode(PropertyValue) }
            .ToJsonString(),
        MipsTopics.ProxyRpc => new JsonObject { ["code"] = 0 }.ToJsonString(),
        MipsTopics.ProxyActionGroupList => new JsonObject
        {
            ["code"] = 0,
            ["result"] = new JsonArray(ActionGroups.Select(id => (JsonNode)JsonValue.Create(id)!).ToArray()),
        }.ToJsonString(),
        MipsTopics.ProxyExecActionGroup => new JsonObject { ["code"] = 0 }.ToJsonString(),
        _ => new JsonObject { ["code"] = -1, ["message"] = "unsupported" }.ToJsonString(),
    };

    private string BuildDeviceListReply(GatewayRequest request)
    {
        // 带 filter 时只返回「仍然存在」的 did，缺失即代表该设备已被移除
        var requested = ReadFilter(request.Frame.Payload);
        var list = new JsonObject();

        foreach (var device in Devices)
        {
            if (requested is not null && !requested.Contains(device.Did))
            {
                continue;
            }

            list[device.Did] = new JsonObject
            {
                ["name"] = device.Name,
                ["model"] = "test.model",
                ["urn"] = "urn:miot-spec-v2:device:test:0000A000:test:1",
                ["online"] = device.Online,
                ["specV2Access"] = 1,
                ["pushAvailable"] = true,
            };
        }

        return new JsonObject { ["code"] = 0, ["devList"] = list }.ToJsonString();
    }

    private static HashSet<string>? ReadFilter(string payload)
    {
        if (JsonNode.Parse(payload) is not JsonObject root
            || root["filter"] is not JsonObject filter
            || filter["did"] is not JsonArray dids)
        {
            return null;
        }

        return dids.Select(did => did?.GetValue<string>())
            .Where(did => !string.IsNullOrEmpty(did))
            .Select(did => did!)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static List<string> ParseSubscribe(byte[] body, out ushort packetId)
    {
        var offset = 0;
        packetId = (ushort)((body[offset] << 8) | body[offset + 1]);
        offset += 2;

        var propertyLength = MqttProtocol.ReadVariableLength(body, ref offset);
        offset += propertyLength;

        var filters = new List<string>();
        while (offset < body.Length)
        {
            filters.Add(MqttProtocol.ReadString(body, ref offset));
            offset++; // qos 字节
        }

        return filters;
    }

    private static async Task<(byte Header, byte[] Body)> ReadPacketAsync(Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[1];
        if (!await ReadExactlyAsync(stream, header, cancellationToken).ConfigureAwait(false))
        {
            return (0, Array.Empty<byte>());
        }

        var multiplier = 1;
        var remaining = 0;
        var buffer = new byte[1];
        for (var i = 0; i < 4; i++)
        {
            if (!await ReadExactlyAsync(stream, buffer, cancellationToken).ConfigureAwait(false))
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
        if (remaining > 0 && !await ReadExactlyAsync(stream, body, cancellationToken).ConfigureAwait(false))
        {
            return (0, Array.Empty<byte>());
        }

        return (header[0], body);
    }

    private static async Task<bool> ReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            offset += read;
        }

        return true;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();

        GatewaySession[] sessions;
        lock (_gate)
        {
            sessions = _sessions.ToArray();
            _sessions.Clear();
        }

        foreach (var session in sessions)
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }

        try
        {
            await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or AggregateException)
        {
            // 忽略
        }

        _cts.Dispose();
    }

    /// <summary>一条 TLS 连接。写操作串行化，避免下推与应答交错。</summary>
    private sealed class GatewaySession : IAsyncDisposable
    {
        private readonly SslStream _stream;
        private readonly SemaphoreSlim _writeLock = new(1, 1);

        public GatewaySession(SslStream stream) => _stream = stream;

        public bool Closed { get; private set; }

        public async Task SendAsync(byte[] packet, CancellationToken cancellationToken)
        {
            if (Closed)
            {
                return;
            }

            await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await _stream.WriteAsync(packet, cancellationToken).ConfigureAwait(false);
                await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException)
            {
                Closed = true;
            }
            finally
            {
                _writeLock.Release();
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Closed)
            {
                return;
            }

            Closed = true;
            try
            {
                await _stream.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or SocketException)
            {
                // 关闭阶段忽略
            }

            _writeLock.Dispose();
        }
    }
}
