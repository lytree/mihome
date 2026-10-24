using System.Net.Sockets;
using System.Text.Json;
using MiHome.Central;
using MiHome.Cloud.Mqtt;
using MiHome.Cloud.Models;
using MiHome.Scenes;

namespace MiHome.Channels;

/// <summary>中枢网关局域网通道的参数。</summary>
public sealed class CentralMipsOptions
{
    /// <summary>小米账号 uid，用于证书 CN 与文件名。</summary>
    public required string Uid { get; init; }

    /// <summary>云服务区域；中枢网关目前仅中国大陆（<c>cn</c>）支持。</summary>
    public string CloudServer { get; init; } = "cn";

    /// <summary>虚拟 did；为 <c>null</c> 时从凭据文件读取或首次生成后持久化。</summary>
    public string? VirtualDid { get; init; }

    /// <summary>凭据文件路径，用于持久化虚拟 did。</summary>
    public string? AuthFilePath { get; init; }

    /// <summary>证书目录，默认 <c>%LOCALAPPDATA%\mihome\cert</c>。</summary>
    public string? CertDirectory { get; init; }

    /// <summary>自定义 CA 证书文件；为 <c>null</c> 时用内置小米 CA。</summary>
    public string? CaFilePath { get; init; }

    /// <summary>网关地址；为 <c>null</c> 时自动 mDNS 发现。</summary>
    public string? Host { get; init; }

    /// <summary>网关 MQTT 端口，默认 8883。</summary>
    public int Port { get; init; } = 8883;

    /// <summary>家庭 group id；自动发现时用于挑选网关。</summary>
    public string? GroupId { get; init; }

    /// <summary>跳过网关服务器证书校验（仅调试用）。</summary>
    public bool AllowUntrustedServerCertificate { get; init; }

    /// <summary>心跳间隔（秒）。</summary>
    public ushort KeepAliveSeconds { get; init; } = 60;

    /// <summary>单次 RPC 的超时。</summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>断线重连间隔。</summary>
    public TimeSpan ReconnectDelay { get; init; } = TimeSpan.FromSeconds(6);

    /// <summary>mDNS 发现时长。</summary>
    public TimeSpan DiscoveryTimeout { get; init; } = TimeSpan.FromSeconds(5);
}

/// <summary>
/// 中枢网关局域网 MQTT 通道：本地毫秒级控制 + 实时事件，断网可用。
/// </summary>
/// <remarks>
/// <para>
/// 与云通道的关键差异：局域网使用标准 MQTT 5.0，但载荷是 <see cref="Central.MipsMessage"/> 定义的
/// TLV 帧；认证不是用户名密码，而是 <b>mTLS 客户端证书</b>（证书由云端用 CSR 签发）。
/// </para>
/// <para>
/// 请求发到 <c>master/proxy/*</c>，帧里带 <c>ret_topic = {虚拟did}/reply</c> 与消息 ID；
/// 网关把应答发回该主题并用同一个 ID 关联。本类据此把请求-响应映射成 <see cref="Task"/>。
/// </para>
/// <para>
/// 同一台网关既承载读写也承载推送，所以本类<b>同时</b>实现 <see cref="IDeviceChannel"/> 与
/// <see cref="IDeviceEventSource"/>，分别注册到路由器的 <c>Add</c> 与 <c>AddEventSource</c>。
/// </para>
/// </remarks>
public sealed class CentralMqttChannel : IDeviceChannel, IDeviceEventSource, IMijiaActionGroupEndpoint, IAsyncDisposable
{
    /// <summary>默认 MQTT over TLS 端口。</summary>
    public const int DefaultPort = 8883;

    private readonly CentralMipsOptions _options;
    private readonly Central.MipsCertificateStore _store;
    private readonly EventStream<DeviceEvent> _events = new();
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private readonly Dictionary<uint, TaskCompletionSource<string>> _pending = new();
    private readonly Dictionary<string, MipsDeviceInfo> _devices = new(StringComparer.Ordinal);
    private readonly HashSet<string> _subscribed = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    private MqttClient? _client;
    private CancellationTokenSource? _cts;
    private Task? _pump;
    private string? _endpoint;

    /// <summary>创建中枢网关通道。</summary>
    /// <param name="options">通道参数。</param>
    /// <param name="store">证书存储；为 <c>null</c> 时按参数创建。</param>
    public CentralMqttChannel(CentralMipsOptions options, Central.MipsCertificateStore? store = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));

        if (string.IsNullOrWhiteSpace(options.Uid))
        {
            throw new ArgumentException("必须提供账号 uid", nameof(options));
        }

        _store = store ?? new Central.MipsCertificateStore(options.CertDirectory, options.Uid, options.CloudServer);
        VirtualDid = options.VirtualDid ?? Central.MipsIdentity.GetOrCreateVirtualDid(options.AuthFilePath);
        GroupId = options.GroupId ?? Central.MipsIdentity.GetGroupId(options.AuthFilePath);
    }

    /// <inheritdoc />
    public ChannelKind Kind => ChannelKind.CentralMqtt;

    /// <inheritdoc />
    public string Name => "中枢网关 MQTT";

    /// <inheritdoc />
    public IObservable<DeviceEvent> Events => _events;

    /// <summary>
    /// 取网关本地保存的米家场景（动作组）id 列表。这些场景断网也能执行。
    /// </summary>
    public async Task<IReadOnlyList<string>> GetActionGroupsAsync(CancellationToken cancellationToken = default)
    {
        await ConnectAsync(cancellationToken).ConfigureAwait(false);

        var payload = await RequestAsync(
                MipsTopics.ProxyActionGroupList,
                Central.MipsRpc.GetActionGroupList(),
                cancellationToken)
            .ConfigureAwait(false);

        if (!Central.MipsRpc.TryReadActionGroupList(payload, out var ids))
        {
            throw new Central.MipsException($"场景列表回复无法解析：{payload}");
        }

        return ids;
    }

    /// <summary>
    /// 在网关本地执行米家场景。回复里的 <c>code</c> 为 0 或 1 都算成功
    /// （1 表示已受理但结果未知）。
    /// </summary>
    public async Task<Central.MipsReply> ExecActionGroupAsync(
        string actionGroupId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionGroupId);

        await ConnectAsync(cancellationToken).ConfigureAwait(false);

        var payload = await RequestAsync(
                MipsTopics.ProxyExecActionGroup,
                Central.MipsRpc.ExecActionGroup(actionGroupId),
                cancellationToken)
            .ConfigureAwait(false);

        return Central.MipsReply.Parse(payload);
    }

    /// <summary>本客户端的虚拟 did。</summary>
    public string VirtualDid { get; }

    /// <summary>家庭 group id（可能为 <c>null</c>）。</summary>
    public string? GroupId { get; }

    /// <summary>调试日志。</summary>
    public Action<string>? Log { get; set; }

    /// <summary>是否已连上网关。</summary>
    public bool IsConnected => _client?.IsConnected ?? false;

    /// <summary>当前连接的网关地址。</summary>
    public string? Endpoint => _endpoint;

    /// <summary>网关下挂设备（<c>proxy/getDevList</c> 的结果）。</summary>
    public IReadOnlyList<MipsDeviceInfo> Devices
    {
        get
        {
            lock (_gate)
            {
                return _devices.Values.ToList();
            }
        }
    }

    /// <summary>设备列表发生变化（网关推送 <c>devListChange</c> 或主动刷新后）。</summary>
    public event Action<IReadOnlyList<MipsDeviceInfo>>? DeviceListChanged;

    /// <summary>证书存储（供 CLI 申请证书时复用）。</summary>
    public Central.MipsCertificateStore CertificateStore => _store;

    /// <inheritdoc />
    public bool Supports(string did) => CanHandle(did);

    /// <inheritdoc />
    public bool CanHandle(string did)
    {
        if (string.IsNullOrWhiteSpace(did))
        {
            return false;
        }

        lock (_gate)
        {
            return _devices.ContainsKey(did);
        }
    }

    /// <summary>手动登记一台设备（设备列表尚未拉取或需要显式指定时使用）。</summary>
    public void AddDevice(string did)
    {
        ArgumentException.ThrowIfNullOrEmpty(did);

        lock (_gate)
        {
            _devices[did] = new MipsDeviceInfo { Did = did };
        }
    }

    /// <summary>建立连接（幂等）：解析网关地址、加载证书、CONNECT、订阅并拉取设备列表。</summary>
    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        await _connectLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_client is { IsConnected: true })
            {
                return;
            }

            await CloseClientAsync().ConfigureAwait(false);

            var (host, port) = await ResolveEndpointAsync(cancellationToken).ConfigureAwait(false);
            var clientCertificate = _store.LoadClientCertificate();
            var roots = LoadTrustedRoots();

            var client = new MqttClient(new MqttClientOptions
            {
                Host = host,
                Port = port,
                ClientId = VirtualDid,
                KeepAliveSeconds = _options.KeepAliveSeconds,
                ClientCertificate = clientCertificate,
                TrustedRoots = roots,
                AllowUntrustedServerCertificate = _options.AllowUntrustedServerCertificate,
                PublishTimeout = _options.RequestTimeout,
            });

            client.MessageReceived += OnMessage;
            client.Disconnected += OnDisconnected;

            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);

            _client = client;
            _endpoint = $"{host}:{port}";
            Log?.Invoke($"中枢网关已连接：{_endpoint}（did={VirtualDid}）");

            await client.SubscribeAsync(MipsTopics.SelfWildcard(VirtualDid), MqttQos.AtLeastOnce, cancellationToken)
                .ConfigureAwait(false);
            await client.SubscribeAsync(MipsTopics.DevListChange, MqttQos.AtLeastOnce, cancellationToken)
                .ConfigureAwait(false);

            lock (_subscribed)
            {
                _subscribed.Clear();
            }

            // 重连后补订阅已登记的设备
            string[] devices;
            lock (_gate)
            {
                devices = _devices.Keys.ToArray();
            }

            foreach (var did in devices)
            {
                await SubscribeDeviceAsync(client, did, cancellationToken).ConfigureAwait(false);
            }

            StartPump();
        }
        catch (Exception ex) when (ex is not ChannelUnavailableException and not OperationCanceledException)
        {
            await CloseClientAsync().ConfigureAwait(false);
            throw new ChannelUnavailableException(Kind, $"连接中枢网关失败：{ex.Message}", ex);
        }
        finally
        {
            _connectLock.Release();
        }
    }

    /// <summary>
    /// 拉取网关下挂设备列表。列表会用于 <see cref="CanHandle"/> 判定，并自动订阅通知主题。
    /// </summary>
    public async Task<IReadOnlyList<MipsDeviceInfo>> RefreshDeviceListAsync(
        CancellationToken cancellationToken = default)
    {
        await ConnectAsync(cancellationToken).ConfigureAwait(false);

        var payload = await RequestAsync(
                MipsTopics.ProxyDevList,
                Central.MipsRpc.GetDeviceList(),
                cancellationToken)
            .ConfigureAwait(false);

        if (!Central.MipsRpc.TryReadDeviceList(payload, out var devices))
        {
            throw new Central.MipsException($"设备列表回复无法解析：{payload}");
        }

        ApplyDeviceList(devices, Array.Empty<string>());
        return devices;
    }

    /// <inheritdoc />
    public async Task SubscribeAsync(string did, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(did);

        AddDevice(did);
        await ConnectAsync(cancellationToken).ConfigureAwait(false);

        if (_client is { IsConnected: true } client)
        {
            await SubscribeDeviceAsync(client, did, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<List<PropertyResult>> GetPropertiesAsync(
        IReadOnlyList<PropertyRequest> requests,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        if (requests.Count == 0)
        {
            return new List<PropertyResult>();
        }

        await ConnectAsync(cancellationToken).ConfigureAwait(false);

        var tasks = requests.Select(request => ReadOneAsync(request, cancellationToken)).ToList();
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return results.ToList();
    }

    /// <inheritdoc />
    public async Task<List<ActionResult>> SetPropertiesAsync(
        IReadOnlyList<PropertyWrite> writes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writes);
        if (writes.Count == 0)
        {
            return new List<ActionResult>();
        }

        await ConnectAsync(cancellationToken).ConfigureAwait(false);

        var tasks = writes.Select(write => WriteOneAsync(write, cancellationToken)).ToList();
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return results.ToList();
    }

    /// <inheritdoc />
    public async Task<ActionResult> RunActionAsync(
        string did,
        int siid,
        int aiid,
        IReadOnlyList<object?>? arguments = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(did);

        await ConnectAsync(cancellationToken).ConfigureAwait(false);

        var payload = await RequestAsync(
                MipsTopics.ProxyRpc,
                Central.MipsRpc.RunAction(did, siid, aiid, arguments),
                cancellationToken)
            .ConfigureAwait(false);

        var reply = Central.MipsReply.Parse(payload);
        return new ActionResult
        {
            Did = did,
            Siid = siid,
            Aiid = aiid,
            Code = reply.Code,
            Message = reply.Message,
        };
    }

    private async Task<PropertyResult> ReadOneAsync(PropertyRequest request, CancellationToken cancellationToken)
    {
        var payload = await RequestAsync(
                MipsTopics.ProxyGet,
                Central.MipsRpc.GetProperty(request.Did, request.Siid, request.Piid),
                cancellationToken)
            .ConfigureAwait(false);

        var reply = Central.MipsReply.Parse(payload);
        object? value = null;
        var hasValue = Central.MipsReply.TryReadValue(payload, out value);

        return new PropertyResult
        {
            Did = request.Did,
            Siid = request.Siid,
            Piid = request.Piid,
            Code = reply.IsSuccess ? (hasValue ? 0 : -1) : reply.Code,
            ValueElement = hasValue
                ? JsonSerializer.SerializeToElement(value, value?.GetType() ?? typeof(object))
                : null,
        };
    }

    private async Task<ActionResult> WriteOneAsync(PropertyWrite write, CancellationToken cancellationToken)
    {
        var payload = await RequestAsync(
                MipsTopics.ProxyRpc,
                Central.MipsRpc.SetProperty(write.Did, write.Siid, write.Piid, write.Value),
                cancellationToken)
            .ConfigureAwait(false);

        var reply = Central.MipsReply.Parse(payload);
        return new ActionResult
        {
            Did = write.Did,
            Siid = write.Siid,
            Piid = write.Piid,
            Code = reply.Code,
            Message = reply.Message,
        };
    }

    private async Task<string> RequestAsync(string topicSuffix, string payload, CancellationToken cancellationToken)
    {
        var client = _client;
        if (client is not { IsConnected: true })
        {
            throw new ChannelUnavailableException(Kind, "中枢网关未连接");
        }

        var id = Central.MipsIds.Next();
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (_gate)
        {
            _pending[id] = completion;
        }

        try
        {
            var frame = Central.MipsMessage.Create(
                    payload,
                    id,
                    Central.MipsMessage.LocalFrom,
                    Central.MipsTopics.Reply(VirtualDid))
                .ToArray();

            await client.PublishAsync(
                    MipsTopics.Publish(topicSuffix),
                    frame,
                    MqttQos.AtLeastOnce,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return await completion.Task.WaitAsync(_options.RequestTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new ChannelUnavailableException(
                Kind,
                $"中枢网关未在 {_options.RequestTimeout.TotalSeconds:0.#} 秒内回复 {topicSuffix}");
        }
        catch (Exception ex) when (ex is MqttException or SocketException or IOException or ObjectDisposedException)
        {
            throw new ChannelUnavailableException(Kind, $"中枢网关请求失败：{ex.Message}", ex);
        }
        finally
        {
            lock (_gate)
            {
                _pending.Remove(id);
            }
        }
    }

    private void OnMessage(MqttPublish message)
    {
        var hasFrame = Central.MipsMessage.TryParse(message.Payload, out var frame);
        var payload = hasFrame && frame is not null ? frame.Payload : message.Text;

        if (hasFrame && frame is not null && Central.MipsTopics.IsReplyTopic(message.Topic, VirtualDid))
        {
            TaskCompletionSource<string>? completion;
            lock (_gate)
            {
                _pending.TryGetValue(frame.Id, out completion);
            }

            completion?.TrySetResult(payload);
            return;
        }

        if (message.Topic.EndsWith("/appMsg/devListChange", StringComparison.Ordinal)
            || string.Equals(message.Topic, Central.MipsTopics.DevListChange, StringComparison.Ordinal))
        {
            // 该主题的载荷是「发生变化的 did 列表」，不含设备详情，需要再查一次
            if (Central.MipsRpc.TryReadDeviceListChanges(payload, out var changed))
            {
                _ = RefreshChangedDevicesAsync(changed);
            }
            else if (Central.MipsRpc.TryReadDeviceList(payload, out var devices))
            {
                ApplyDeviceList(devices, Array.Empty<string>());
            }
            else
            {
                Log?.Invoke($"无法解析设备列表变更：{payload}");
            }

            return;
        }

        if (Central.MipsTopics.TryParseNotification(message.Topic, payload, out var notification)
            && notification is not null)
        {
            _events.Publish(notification);
        }
        else
        {
            Log?.Invoke($"忽略无法识别的消息：{message.Topic}");
        }
    }

    private void ApplyDeviceList(IReadOnlyList<MipsDeviceInfo> devices, IReadOnlyCollection<string> removed)
    {
        var added = new List<string>();
        var dropped = new List<string>();

        lock (_gate)
        {
            foreach (var device in devices)
            {
                if (!_devices.ContainsKey(device.Did))
                {
                    added.Add(device.Did);
                }

                _devices[device.Did] = device;
            }

            // 网关已经不再上报的 did：从可用列表里摘掉，避免继续往不存在的设备发请求
            foreach (var did in removed)
            {
                if (_devices.Remove(did))
                {
                    dropped.Add(did);
                }
            }
        }

        if (dropped.Count > 0)
        {
            lock (_subscribed)
            {
                foreach (var did in dropped)
                {
                    _subscribed.Remove(did);
                }
            }
        }

        foreach (var did in added)
        {
            if (_client is { IsConnected: true } client)
            {
                _ = SubscribeDeviceQuietlyAsync(client, did);
            }
        }

        if (added.Count == 0 && dropped.Count == 0 && devices.Count == 0)
        {
            return;
        }

        var snapshot = Devices;
        Log?.Invoke($"网关设备列表：{snapshot.Count} 台（新增 {added.Count}，移除 {dropped.Count}）");
        DeviceListChanged?.Invoke(snapshot);
    }

    /// <summary>
    /// 设备列表变更后按 did 增量拉取详情：带 filter 请求，并把「请求了但没返回」的 did 判为移除。
    /// </summary>
    private async Task RefreshChangedDevicesAsync(IReadOnlyList<string> dids)
    {
        if (dids.Count == 0)
        {
            return;
        }

        try
        {
            var payload = await RequestAsync(
                    MipsTopics.ProxyDevList,
                    Central.MipsRpc.GetDeviceList(dids),
                    CancellationToken.None)
                .ConfigureAwait(false);

            if (!Central.MipsRpc.TryReadDeviceList(payload, out var devices))
            {
                Log?.Invoke($"设备列表变更的回复无法解析：{payload}");
                return;
            }

            // 网关若忽略 filter 而返回全量，returned 会覆盖所有 did，此时不会误删
            var returned = devices.Select(d => d.Did).ToHashSet(StringComparer.Ordinal);
            var removed = dids.Where(did => !returned.Contains(did)).ToList();

            ApplyDeviceList(devices, removed);
        }
        catch (ChannelUnavailableException ex)
        {
            Log?.Invoke($"设备列表增量刷新失败：{ex.Message}");
        }
        catch (ObjectDisposedException)
        {
            // 通道已释放
        }
    }

    private async Task SubscribeDeviceQuietlyAsync(MqttClient client, string did)
    {
        try
        {
            await SubscribeDeviceAsync(client, did, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is MqttException or IOException or SocketException or ObjectDisposedException or OperationCanceledException)
        {
            Log?.Invoke($"订阅 {did} 失败：{ex.Message}");
        }
    }

    private async Task SubscribeDeviceAsync(MqttClient client, string did, CancellationToken cancellationToken)
    {
        lock (_subscribed)
        {
            if (!_subscribed.Add(did))
            {
                return;
            }
        }

        try
        {
            await client.SubscribeAsync(Central.MipsTopics.PropertyFilter(did), MqttQos.AtLeastOnce, cancellationToken)
                .ConfigureAwait(false);
            await client.SubscribeAsync(Central.MipsTopics.EventFilter(did), MqttQos.AtLeastOnce, cancellationToken)
                .ConfigureAwait(false);
            await client.SubscribeAsync(Central.MipsTopics.DeviceNotifyWildcard(did), MqttQos.AtLeastOnce, cancellationToken)
                .ConfigureAwait(false);

            Log?.Invoke($"已订阅 {did} 的属性 / 事件通知");
        }
        catch
        {
            lock (_subscribed)
            {
                _subscribed.Remove(did);
            }

            throw;
        }
    }

    private async Task<(string Host, int Port)> ResolveEndpointAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(_options.Host))
        {
            return (_options.Host!, _options.Port);
        }

        var services = await Central.MipsDiscovery.DiscoverAsync(_options.DiscoveryTimeout, cancellationToken)
            .ConfigureAwait(false);

        var match = services.FirstOrDefault(s => s.IsUsable
                                                 && (GroupId is null
                                                     || string.Equals(s.GroupId, GroupId, StringComparison.Ordinal)))
                    ?? services.FirstOrDefault(s => s.IsUsable);

        if (match is null)
        {
            throw new ChannelUnavailableException(
                Kind,
                $"未发现可用的中枢网关（{services.Count} 个服务，均非主网关或不支持本地 MQTT）");
        }

        if (!string.Equals(match.GroupId, GroupId, StringComparison.Ordinal))
        {
            Central.MipsIdentity.SaveGroupId(match.GroupId, _options.AuthFilePath);
        }

        Log?.Invoke($"发现中枢网关：{match}");
        return (match.Address, match.Port);
    }

    private System.Security.Cryptography.X509Certificates.X509Certificate2Collection LoadTrustedRoots()
    {
        if (!string.IsNullOrWhiteSpace(_options.CaFilePath))
        {
            var collection = new System.Security.Cryptography.X509Certificates.X509Certificate2Collection();
            collection.ImportFromPemFile(_options.CaFilePath!);
            return collection;
        }

        _store.EnsureCaFile();
        return _store.LoadCaCertificates();
    }

    private void OnDisconnected(string reason)
    {
        Log?.Invoke($"中枢网关：{reason}");

        List<TaskCompletionSource<string>> pending;
        lock (_gate)
        {
            pending = _pending.Values.ToList();
            _pending.Clear();
        }

        foreach (var completion in pending)
        {
            completion.TrySetException(new ChannelUnavailableException(Kind, reason));
        }

        StartPump();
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

    private async Task PumpAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_options.ReconnectDelay, cancellationToken).ConfigureAwait(false);
                await ConnectAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Log?.Invoke($"中枢网关重连失败：{ex.Message}");
            }
        }
    }

    private async Task CloseClientAsync()
    {
        if (_client is null)
        {
            return;
        }

        _client.MessageReceived -= OnMessage;
        _client.Disconnected -= OnDisconnected;

        try
        {
            await _client.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or MqttException or ObjectDisposedException)
        {
            // 关闭阶段忽略
        }

        _client = null;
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

        await CloseClientAsync().ConfigureAwait(false);

        _events.Complete();
        _cts?.Dispose();
        _connectLock.Dispose();
    }
}
