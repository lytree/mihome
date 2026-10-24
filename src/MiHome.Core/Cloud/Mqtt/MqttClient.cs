using System.Collections.Concurrent;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace MiHome.Cloud.Mqtt;

/// <summary>MQTT 客户端连接参数。</summary>
public sealed class MqttClientOptions
{
    /// <summary>broker 主机。</summary>
    public required string Host { get; init; }

    /// <summary>端口，默认 8883（TLS）。</summary>
    public int Port { get; init; } = 8883;

    /// <summary>客户端标识。</summary>
    public required string ClientId { get; init; }

    /// <summary>用户名。</summary>
    public string? Username { get; init; }

    /// <summary>密码。</summary>
    public string? Password { get; init; }

    /// <summary>心跳间隔（秒），0 表示关闭心跳。</summary>
    public ushort KeepAliveSeconds { get; init; } = 60;

    /// <summary>是否使用 TLS。</summary>
    public bool UseTls { get; init; } = true;

    /// <summary>连接与 TLS 握手的超时。</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>等待 SUBACK 的超时。</summary>
    public TimeSpan SubscribeTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>等待 PUBACK / PUBREC / PUBCOMP 的超时。</summary>
    public TimeSpan PublishTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>TLS 客户端证书（mTLS，中枢网关必需）。</summary>
    public X509Certificate2? ClientCertificate { get; init; }

    /// <summary>自定义信任根。设置后不再依赖系统根证书，用于校验局域网自签 CA。</summary>
    public X509Certificate2Collection? TrustedRoots { get; init; }

    /// <summary>TLS SNI 与证书校验使用的主机名，默认取 <see cref="Host"/>。</summary>
    public string? TargetHost { get; init; }

    /// <summary>
    /// 跳过服务器证书校验（仅用于局域网调试；生产环境应提供 <see cref="TrustedRoots"/>）。
    /// </summary>
    public bool AllowUntrustedServerCertificate { get; init; }
}

/// <summary>
/// 极简 MQTT 5.0 客户端：实现连接、订阅、发布、收消息与心跳，不依赖第三方库。
/// </summary>
/// <remarks>
/// 出站支持 QoS 0/1/2（QoS 2 走完 PUBREC / PUBREL / PUBCOMP 四段握手）；入站 QoS 1/2 会按协议回
/// PUBACK / PUBREC，并在收到 PUBREL 后回 PUBCOMP，避免 broker 反复投递。
/// 断线重连由上层（<see cref="Channels.CloudMqttChannel"/>、<see cref="Channels.CentralMqttChannel"/>）负责，
/// 本类只负责如实上报断开。
/// </remarks>
public sealed class MqttClient : IAsyncDisposable
{
    private readonly MqttClientOptions _options;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<ushort, TaskCompletionSource<byte>> _pendingSubAcks = new();
    private readonly ConcurrentDictionary<ushort, TaskCompletionSource<byte>> _pendingAcks = new();
    private readonly ConcurrentDictionary<ushort, TaskCompletionSource<byte>> _pendingPubRecs = new();

    private TcpClient? _tcp;
    private Stream? _stream;
    private CancellationTokenSource? _cts;
    private Task? _receiveTask;
    private Task? _pingTask;
    private TaskCompletionSource<MqttConnAck>? _connAck;
    private int _packetId;
    private int _disconnected;

    public MqttClient(MqttClientOptions options) =>
        _options = options ?? throw new ArgumentNullException(nameof(options));

    /// <summary>收到 PUBLISH 报文。</summary>
    public event Action<MqttPublish>? MessageReceived;

    /// <summary>连接断开（参数为原因描述）。</summary>
    public event Action<string>? Disconnected;

    /// <summary>当前是否已连接。</summary>
    public bool IsConnected { get; private set; }

    /// <summary>连接参数。</summary>
    public MqttClientOptions Options => _options;

    /// <summary>建立连接并完成 CONNACK 握手。</summary>
    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (IsConnected)
        {
            return;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.ConnectTimeout);

        try
        {
            _tcp = new TcpClient { NoDelay = true };
            await _tcp.ConnectAsync(_options.Host, _options.Port, timeout.Token).ConfigureAwait(false);

            Stream stream = _tcp.GetStream();
            if (_options.UseTls)
            {
                var ssl = new SslStream(stream, leaveInnerStreamOpen: false);
                var tls = new SslClientAuthenticationOptions
                {
                    TargetHost = _options.TargetHost ?? _options.Host,
                    RemoteCertificateValidationCallback = ValidateServerCertificate,
                };

                if (_options.ClientCertificate is { } clientCertificate)
                {
                    tls.ClientCertificates = new X509CertificateCollection { clientCertificate };
                }

                await ssl.AuthenticateAsClientAsync(tls, timeout.Token).ConfigureAwait(false);
                stream = ssl;
            }

            _stream = stream;
            _disconnected = 0;
            _cts = new CancellationTokenSource();
            _connAck = new TaskCompletionSource<MqttConnAck>(TaskCreationOptions.RunContinuationsAsynchronously);
            _receiveTask = Task.Run(() => ReceiveLoopAsync(_cts.Token), CancellationToken.None);

            await SendAsync(
                    MqttProtocol.EncodeConnect(new MqttConnectOptions
                    {
                        ClientId = _options.ClientId,
                        Username = _options.Username,
                        Password = _options.Password,
                        KeepAliveSeconds = _options.KeepAliveSeconds,
                    }),
                    timeout.Token)
                .ConfigureAwait(false);

            var ack = await _connAck.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            if (ack.ReasonCode != 0)
            {
                throw new MqttException($"CONNACK 拒绝连接，原因码 0x{ack.ReasonCode:X2}{DescribeReason(ack.ReasonCode)}");
            }

            IsConnected = true;

            if (_options.KeepAliveSeconds > 0)
            {
                var interval = TimeSpan.FromSeconds(Math.Max(1, _options.KeepAliveSeconds / 2.0));
                _pingTask = Task.Run(() => PingLoopAsync(interval, _cts!.Token), CancellationToken.None);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await CloseTransportAsync().ConfigureAwait(false);
            throw new MqttException($"连接 {_options.Host}:{_options.Port} 超时");
        }
        catch
        {
            await CloseTransportAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>订阅主题并等待 SUBACK。</summary>
    public async Task SubscribeAsync(
        string topic,
        MqttQos qos = MqttQos.AtLeastOnce,
        CancellationToken cancellationToken = default)
    {
        if (!IsConnected || _stream is null)
        {
            throw new MqttException("尚未连接 broker");
        }

        var packetId = NextPacketId();
        var pending = new TaskCompletionSource<byte>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingSubAcks[packetId] = pending;

        try
        {
            await SendAsync(
                    MqttProtocol.EncodeSubscribe(packetId, new[] { (topic, qos) }),
                    cancellationToken)
                .ConfigureAwait(false);

            var reason = await pending.Task
                .WaitAsync(_options.SubscribeTimeout, cancellationToken)
                .ConfigureAwait(false);

            if (reason >= 0x80)
            {
                throw new MqttException($"订阅 {topic} 被拒绝，原因码 0x{reason:X2}{DescribeReason(reason)}");
            }
        }
        finally
        {
            _pendingSubAcks.TryRemove(packetId, out _);
        }
    }

    /// <summary>
    /// 发布消息。QoS 1 等待 PUBACK，QoS 2 走完 PUBREC / PUBREL / PUBCOMP 四段握手。
    /// </summary>
    public async Task PublishAsync(
        string topic,
        byte[] payload,
        MqttQos qos = MqttQos.AtLeastOnce,
        bool retain = false,
        CancellationToken cancellationToken = default)
    {
        if (!IsConnected || _stream is null)
        {
            throw new MqttException("尚未连接 broker");
        }

        if (qos == MqttQos.AtMostOnce)
        {
            await SendAsync(
                    MqttProtocol.EncodePublish(topic, payload, MqttQos.AtMostOnce, retain),
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var packetId = NextPacketId();
        var ack = new TaskCompletionSource<byte>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingAcks[packetId] = ack;

        try
        {
            await SendAsync(
                    MqttProtocol.EncodePublish(topic, payload, qos, retain, packetId: packetId),
                    cancellationToken)
                .ConfigureAwait(false);

            if (qos == MqttQos.AtLeastOnce)
            {
                await WaitAckAsync(ack, packetId, topic, cancellationToken).ConfigureAwait(false);
                return;
            }

            var pubRec = new TaskCompletionSource<byte>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingPubRecs[packetId] = pubRec;
            try
            {
                await WaitAckAsync(pubRec, packetId, topic, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _pendingPubRecs.TryRemove(packetId, out _);
            }

            await SendAsync(MqttProtocol.EncodePubRel(packetId), cancellationToken).ConfigureAwait(false);
            await WaitAckAsync(ack, packetId, topic, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _pendingAcks.TryRemove(packetId, out _);
            _pendingPubRecs.TryRemove(packetId, out _);
        }
    }

    private async Task WaitAckAsync(
        TaskCompletionSource<byte> ack,
        ushort packetId,
        string topic,
        CancellationToken cancellationToken)
    {
        byte reason;
        try
        {
            reason = await ack.Task.WaitAsync(_options.PublishTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new MqttException($"发布 {topic} 超时（报文 {packetId}）");
        }

        if (reason >= 0x80)
        {
            throw new MqttException($"发布 {topic} 被拒绝，原因码 0x{reason:X2}{DescribeReason(reason)}");
        }
    }

    /// <summary>发送 DISCONNECT 并关闭连接。</summary>
    public async Task DisconnectAsync()    {
        if (_stream is not null)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await SendAsync(MqttProtocol.EncodeDisconnect(), timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or MqttException or OperationCanceledException or ObjectDisposedException)
            {
                // 断开阶段不再关心失败原因
            }
        }

        IsConnected = false;
        MarkDisconnected(null);
        await CloseTransportAsync().ConfigureAwait(false);
    }

    private async Task SendAsync(byte[] packet, CancellationToken cancellationToken)
    {
        var stream = _stream ?? throw new MqttException("尚未连接 broker");

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(packet, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        var header = new byte[1];
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await _stream!.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
                var remaining = await ReadVariableLengthAsync(cancellationToken).ConfigureAwait(false);

                var body = new byte[remaining];
                if (remaining > 0)
                {
                    await _stream.ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
                }

                Dispatch(header[0], body);
            }
        }
        catch (OperationCanceledException)
        {
            // 主动关闭
        }
        catch (EndOfStreamException)
        {
            MarkDisconnected("broker 已关闭连接");
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            MarkDisconnected($"连接中断：{ex.Message}");
        }
    }

    private void Dispatch(byte header, byte[] body)
    {
        switch (header & 0xF0)
        {
            case MqttProtocol.ConnAck:
                _connAck?.TrySetResult(MqttProtocol.ParseConnAck(body));
                break;

            case MqttProtocol.Publish:
            {
                var message = MqttProtocol.ParsePublish(header, body);
                if (message.Qos == MqttQos.AtLeastOnce)
                {
                    _ = SendQuietlyAsync(MqttProtocol.EncodePubAck(message.PacketId));
                }
                else if (message.Qos == MqttQos.ExactlyOnce)
                {
                    _ = SendQuietlyAsync(MqttProtocol.EncodePubRec(message.PacketId));
                }

                MessageReceived?.Invoke(message);
                break;
            }

            case MqttProtocol.SubAck:
            {
                var ack = MqttProtocol.ParseSubAck(body);
                if (_pendingSubAcks.TryRemove(ack.PacketId, out var pending))
                {
                    pending.TrySetResult(ack.ReasonCodes.Length > 0 ? ack.ReasonCodes[0] : (byte)0);
                }

                break;
            }

            case MqttProtocol.Disconnect:
                MarkDisconnected(body.Length > 0 ? $"broker 主动断开，原因码 0x{body[0]:X2}{DescribeReason(body[0])}" : "broker 主动断开");
                break;

            case MqttProtocol.PubAck:
            case MqttProtocol.PubComp:
            {
                var id = MqttProtocol.ParseAckPacketId(body);
                if (_pendingAcks.TryRemove(id, out var pending))
                {
                    pending.TrySetResult(body.Length > 2 ? body[2] : (byte)0);
                }

                break;
            }

            case MqttProtocol.PubRec:
            {
                var id = MqttProtocol.ParseAckPacketId(body);
                if (_pendingPubRecs.TryGetValue(id, out var pending))
                {
                    pending.TrySetResult(body.Length > 2 ? body[2] : (byte)0);
                }

                break;
            }

            case MqttProtocol.PubRel:
            {
                // 入站 QoS 2 的第三段：回 PUBCOMP 收尾，否则 broker 会一直重发
                var id = MqttProtocol.ParseAckPacketId(body);
                _ = SendQuietlyAsync(MqttProtocol.EncodePubComp(id));
                break;
            }

            case MqttProtocol.PingResp:
                break;
        }
    }

    /// <summary>
    /// 校验服务器证书：优先用 <see cref="MqttClientOptions.TrustedRoots"/> 自定义信任链，
    /// 局域网地址与证书 CN 不一致时不因名称不匹配而失败（身份由 CA 背书）。
    /// </summary>
    private bool ValidateServerCertificate(
        object sender,
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors errors)
    {
        if (_options.AllowUntrustedServerCertificate)
        {
            return true;
        }

        if (errors == SslPolicyErrors.None)
        {
            return true;
        }

        if (_options.TrustedRoots is not { Count: > 0 } roots || certificate is null)
        {
            return false;
        }

        using var leaf = certificate as X509Certificate2 ?? new X509Certificate2(certificate);
        using var custom = new X509Chain();
        custom.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        custom.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        custom.ChainPolicy.CustomTrustStore.AddRange(roots);

        return custom.Build(leaf);
    }

    private async Task SendQuietlyAsync(byte[] packet)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await SendAsync(packet, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or MqttException or OperationCanceledException or ObjectDisposedException)
        {
            // 确认包发不出去时，接收循环很快也会发现连接已断
        }
    }

    private async Task PingLoopAsync(TimeSpan interval, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await SendAsync(MqttProtocol.EncodePingReq(), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // 正常退出
        }
        catch (Exception ex) when (ex is IOException or MqttException or ObjectDisposedException)
        {
            MarkDisconnected($"心跳发送失败：{ex.Message}");
        }
    }

    private async ValueTask<int> ReadVariableLengthAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[1];
        var multiplier = 1;
        var value = 0;

        for (var i = 0; i < 4; i++)
        {
            await _stream!.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
            value += (buffer[0] & 0x7F) * multiplier;

            if ((buffer[0] & 0x80) == 0)
            {
                return value;
            }

            multiplier *= 128;
        }

        throw new MqttException("变长整数超过 4 字节");
    }

    private void MarkDisconnected(string? reason)
    {
        if (Interlocked.Exchange(ref _disconnected, 1) == 1)
        {
            return;
        }

        IsConnected = false;

        foreach (var pending in _pendingSubAcks.Values)
        {
            pending.TrySetException(new MqttException(reason ?? "连接已断开"));
        }

        foreach (var pending in _pendingAcks.Values)
        {
            pending.TrySetException(new MqttException(reason ?? "连接已断开"));
        }

        foreach (var pending in _pendingPubRecs.Values)
        {
            pending.TrySetException(new MqttException(reason ?? "连接已断开"));
        }

        _pendingSubAcks.Clear();
        _pendingAcks.Clear();
        _pendingPubRecs.Clear();
        _connAck?.TrySetException(new MqttException(reason ?? "连接已断开"));

        if (reason is not null)
        {
            Disconnected?.Invoke(reason);
        }
    }

    private async Task CloseTransportAsync()
    {
        try
        {
            _cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 已释放
        }

        if (_stream is not null)
        {
            try
            {
                await _stream.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or SocketException)
            {
                // 关闭阶段的异常无意义
            }
        }

        _tcp?.Dispose();
        _stream = null;
        _tcp = null;
    }

    private ushort NextPacketId()
    {
        var id = Interlocked.Increment(ref _packetId);
        return (ushort)((id % ushort.MaxValue) + 1);
    }

    private static string DescribeReason(byte reason) => reason switch
    {
        0x00 => "（成功）",
        0x84 => "（协议版本不支持）",
        0x85 => "（客户端标识无效）",
        0x86 => "（用户名或密码错误）",
        0x87 => "（未授权）",
        0x88 => "（broker 不可用）",
        0x89 => "（服务忙）",
        0x8A => "（已禁用）",
        0x8C => "（认证方式不支持）",
        0x95 => "（报文过大）",
        0x97 => "（超出配额）",
        0x9C => "（不支持该功能）",
        _ => string.Empty,
    };

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (IsConnected)
        {
            await DisconnectAsync().ConfigureAwait(false);
        }
        else
        {
            MarkDisconnected(null);
            await CloseTransportAsync().ConfigureAwait(false);
        }

        if (_receiveTask is not null)
        {
            try
            {
                await _receiveTask.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or AggregateException)
            {
                // 接收循环未能及时退出，忽略
            }
        }

        _writeLock.Dispose();
        _cts?.Dispose();
    }
}
