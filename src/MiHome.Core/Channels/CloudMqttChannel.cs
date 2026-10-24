using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Cloud;
using MiHome.Cloud.Mqtt;

namespace MiHome.Channels;

/// <summary>
/// 米家云 MQTT 事件通道：订阅设备属性变化、事件与上下线，把轮询变成推送。
/// </summary>
/// <remarks>
/// <para>
/// 连接参数：<c>{region}-ha.mqtt.io.mi.com:8883</c>，MQTT 5.0，QoS 1，TLS（系统根证书，无客户端证书）；
/// 用户名是 OAuth <c>client_id</c>，密码是 OAuth <c>access_token</c>，客户端标识是 <c>mihome-net.{uuid}</c>。
/// </para>
/// <para>
/// 订阅的主题（每台设备三条）：
/// <list type="bullet">
/// <item><c>device/{did}/up/properties_changed/#</c> —— 属性变化</item>
/// <item><c>device/{did}/up/event_occured/#</c> —— 设备事件（注意官方主题里 <c>occured</c> 少一个 r）</item>
/// <item><c>device/{did}/state/#</c> —— 上线 / 下线</item>
/// </list>
/// 属性载荷形如 <c>{"params":{"siid":2,"piid":1,"value":true}}</c>；
/// 上下线载荷形如 <c>{"device_id":"…","event":"online","model":"…","timestamp":1709001070828}</c>。
/// </para>
/// <para>该通道只推送，不承载读写；读写仍由 <see cref="CloudHttpChannel"/> 等服务。</para>
/// </remarks>
public sealed class CloudMqttChannel : IDeviceEventSource, IAsyncDisposable
{
    private readonly MiOAuthClient _oauth;
    private readonly EventStream<DeviceEvent> _events = new();
    private readonly HashSet<string> _subscribed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _active = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _connectLock = new(1, 1);

    private MqttClient? _client;
    private CancellationTokenSource? _cts;
    private Task? _pump;

    /// <summary>创建云 MQTT 通道。</summary>
    /// <param name="oauth">已授权的 OAuth 客户端（未授权时会在首次订阅时报错）。</param>
    public CloudMqttChannel(MiOAuthClient oauth) =>
        _oauth = oauth ?? throw new ArgumentNullException(nameof(oauth));

    /// <summary>断线重连间隔，默认 5 秒。</summary>
    public TimeSpan ReconnectDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>心跳间隔（秒），默认 60。</summary>
    public ushort KeepAliveSeconds { get; set; } = 60;

    /// <summary>调试日志。</summary>
    public Action<string>? Log { get; set; }

    /// <inheritdoc />
    public ChannelKind Kind => ChannelKind.CloudMqtt;

    /// <inheritdoc />
    public string Name => "米家云 MQTT";

    /// <inheritdoc />
    public IObservable<DeviceEvent> Events => _events;

    /// <summary>是否已连上 broker。</summary>
    public bool IsConnected => _client?.IsConnected ?? false;

    /// <summary>已订阅的设备 did。</summary>
    public IReadOnlyCollection<string> SubscribedDevices
    {
        get
        {
            lock (_subscribed)
            {
                return _subscribed.ToArray();
            }
        }
    }

    /// <inheritdoc />
    public bool Supports(string did) => !string.IsNullOrWhiteSpace(did);

    /// <summary>
    /// 订阅设备事件（幂等）。首次调用会建立连接并启动后台重连循环。
    /// </summary>
    public async Task SubscribeAsync(string did, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(did))
        {
            throw new ArgumentException("设备 did 不能为空", nameof(did));
        }

        lock (_subscribed)
        {
            _subscribed.Add(did);
        }

        await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
        StartPump();

        // 连接可能早于本次调用建立（EnsureConnected 直接返回），这里补订阅新增的设备；
        // SubscribeTopicsAsync 内部按 did 去重，重复调用不会重复下发 SUBSCRIBE。
        if (_client is { IsConnected: true } client)
        {
            await SubscribeTopicsAsync(client, did, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>取消订阅（连接保留）。</summary>
    public void Unsubscribe(string did)
    {
        lock (_subscribed)
        {
            _subscribed.Remove(did);
        }

        lock (_active)
        {
            _active.Remove(did);
        }
    }

    /// <summary>
    /// 解析一条 MQTT 通知。主题与载荷不匹配时返回 <c>false</c>。
    /// </summary>
    public static bool TryParseNotification(string topic, string payload, out DeviceEvent? result)
    {
        result = null;

        var parts = topic.Split('/');
        if (parts.Length < 3 || !string.Equals(parts[0], "device", StringComparison.Ordinal))
        {
            return false;
        }

        var did = parts[1];
        if (string.IsNullOrEmpty(did))
        {
            return false;
        }

        JsonObject? root;
        try
        {
            root = JsonNode.Parse(payload) as JsonObject;
        }
        catch (JsonException)
        {
            return false;
        }

        if (root is null)
        {
            return false;
        }

        switch (parts[2])
        {
            case "up" when parts.Length >= 4:
                return TryParseUpMessage(did, parts, root, out result);

            case "state":
            {
                var name = root["event"]?.ToString();
                result = new DeviceEvent
                {
                    Did = did,
                    Kind = string.Equals(name, "online", StringComparison.OrdinalIgnoreCase)
                        ? DeviceEventKind.Online
                        : DeviceEventKind.Offline,
                    Timestamp = ReadTimestamp(root),
                };
                return true;
            }

            default:
                return false;
        }
    }

    private static bool TryParseUpMessage(string did, string[] parts, JsonObject root, out DeviceEvent? result)
    {
        result = null;

        if (root["params"] is not JsonObject parameters)
        {
            return false;
        }

        var siid = ReadInt(parameters["siid"]) ?? (parts.Length > 4 ? ReadInt(parts[4]) : null) ?? 0;
        var timestamp = ReadTimestamp(root);

        switch (parts[3])
        {
            case "properties_changed":
            {
                var piid = ReadInt(parameters["piid"]) ?? (parts.Length > 5 ? ReadInt(parts[5]) : null);
                if (piid is null)
                {
                    return false;
                }

                result = new DeviceEvent
                {
                    Did = did,
                    Kind = DeviceEventKind.PropertyChanged,
                    Siid = siid,
                    Piid = piid.Value,
                    Value = Unwrap(parameters["value"]),
                    Timestamp = timestamp,
                };
                return true;
            }

            case "event_occured":
            {
                var eiid = ReadInt(parameters["eiid"]) ?? (parts.Length > 5 ? ReadInt(parts[5]) : null);
                if (eiid is null)
                {
                    return false;
                }

                var arguments = (parameters["arguments"] as JsonArray)?
                    .Select(Unwrap)
                    .ToList();

                result = new DeviceEvent
                {
                    Did = did,
                    Kind = DeviceEventKind.Event,
                    Siid = siid,
                    Piid = eiid.Value,
                    Arguments = arguments,
                    Timestamp = timestamp,
                };
                return true;
            }

            default:
                return false;
        }
    }

    private static int? ReadInt(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<int>(out var number))
        {
            return number;
        }

        return value.TryGetValue<string>(out var text) && int.TryParse(text, out var parsed) ? parsed : null;
    }

    private static DateTimeOffset ReadTimestamp(JsonObject root)
    {
        if (root["timestamp"] is JsonValue value)
        {
            if (value.TryGetValue<long>(out var ms) && ms > 0)
            {
                return DateTimeOffset.FromUnixTimeMilliseconds(ms);
            }

            if (value.TryGetValue<string>(out var text)
                && long.TryParse(text, out var parsed)
                && parsed > 0)
            {
                return DateTimeOffset.FromUnixTimeMilliseconds(parsed);
            }
        }

        return DateTimeOffset.UtcNow;
    }

    private static object? Unwrap(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return node?.ToJsonString();
        }

        return value.GetValueKind() switch
        {
            JsonValueKind.String => value.GetValue<string>(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => value.TryGetValue<long>(out var integer)
                ? integer
                : value.TryGetValue<double>(out var real) ? real : value.ToJsonString(),
            JsonValueKind.Null => null,
            _ => value.ToJsonString(),
        };
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        await _connectLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_client is { IsConnected: true })
            {
                return;
            }

            if (_client is not null)
            {
                await _client.DisposeAsync().ConfigureAwait(false);
                _client = null;
            }

            var token = await _oauth.GetTokenAsync(cancellationToken).ConfigureAwait(false);
            var options = _oauth.Options;

            var client = new MqttClient(new MqttClientOptions
            {
                Host = options.BrokerHost,
                Port = options.BrokerPort,
                ClientId = _oauth.DeviceId,
                Username = options.ClientId,
                Password = token.AccessToken,
                KeepAliveSeconds = KeepAliveSeconds,
            });

            client.MessageReceived += OnMessage;
            client.Disconnected += reason => Log?.Invoke($"云 MQTT：{reason}");

            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            _client = client;
            Log?.Invoke($"云 MQTT 已连接：{options.BrokerHost}:{options.BrokerPort}");

            // 新连接上还没有任何订阅，清空去重表后统一补订阅
            lock (_active)
            {
                _active.Clear();
            }

            string[] devices;
            lock (_subscribed)
            {
                devices = _subscribed.ToArray();
            }

            foreach (var did in devices)
            {
                try
                {
                    await SubscribeTopicsAsync(client, did, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is MqttException or OperationCanceledException or IOException)
                {
                    // 单台设备订阅失败不应影响其它设备；下一轮保活会重试
                    Log?.Invoke($"订阅 {did} 失败：{ex.Message}");
                }
            }
        }
        finally
        {
            _connectLock.Release();
        }
    }

    private async Task SubscribeTopicsAsync(MqttClient client, string did, CancellationToken cancellationToken)
    {
        lock (_active)
        {
            if (_active.Contains(did))
            {
                return;
            }
        }

        await client.SubscribeAsync($"device/{did}/up/properties_changed/#", MqttQos.AtLeastOnce, cancellationToken)
            .ConfigureAwait(false);
        await client.SubscribeAsync($"device/{did}/up/event_occured/#", MqttQos.AtLeastOnce, cancellationToken)
            .ConfigureAwait(false);
        await client.SubscribeAsync($"device/{did}/state/#", MqttQos.AtLeastOnce, cancellationToken)
            .ConfigureAwait(false);

        lock (_active)
        {
            _active.Add(did);
        }

        Log?.Invoke($"已订阅 {did} 的属性变化 / 事件 / 上下线");
    }

    private void OnMessage(MqttPublish message)
    {
        if (!TryParseNotification(message.Topic, message.Text, out var notification) || notification is null)
        {
            Log?.Invoke($"忽略无法识别的消息：{message.Topic}");
            return;
        }

        _events.Publish(notification);
    }

    private void StartPump()
    {
        if (_pump is not null && !_pump.IsCompleted)
        {
            return;
        }

        _cts ??= new CancellationTokenSource();
        var token = _cts.Token;
        _pump = Task.Run(() => PumpAsync(token), CancellationToken.None);
    }

    /// <summary>后台保活：连接断开后按 <see cref="ReconnectDelay"/> 重试，并在重连后补订阅。</summary>
    private async Task PumpAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(ReconnectDelay, cancellationToken).ConfigureAwait(false);
                await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                // 令牌失效、DNS 失败、broker 拒绝等都要继续重试，否则推送会永久停摆
                Log?.Invoke($"云 MQTT 重连失败：{ex.Message}");
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();

        if (_pump is not null)
        {
            try
            {
                await _pump.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or AggregateException)
            {
                // 后台任务未及时退出，忽略
            }
        }

        if (_client is not null)
        {
            await _client.DisposeAsync().ConfigureAwait(false);
            _client = null;
        }

        _events.Complete();
        _cts?.Dispose();
        _connectLock.Dispose();
    }
}
