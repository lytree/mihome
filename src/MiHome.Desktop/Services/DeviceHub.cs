using System.Collections.Concurrent;
using System.Net.Sockets;
using MiHome.Central;
using MiHome.Channels;
using MiHome.Cloud;
using MiHome.Cloud.Models;
using MiHome.Devices;
using MiHome.Scenes;
using MiHome.Spec;

namespace MiHome.Desktop.Services;

/// <summary>设备属性变化事件。</summary>
public sealed class DeviceValueEventArgs : EventArgs
{
    /// <summary>设备 did。</summary>
    public required string Did { get; init; }

    /// <summary>属性所属服务 iid。</summary>
    public required int Siid { get; init; }

    /// <summary>属性 iid。</summary>
    public required int Piid { get; init; }

    /// <summary>新值。</summary>
    public object? Value { get; init; }
}

/// <summary>设备主动上报的事件或故障告警。</summary>
public sealed class DeviceEventNotice : EventArgs
{
    /// <summary>设备 did。</summary>
    public required string Did { get; init; }

    /// <summary>设备显示名。</summary>
    public required string DeviceName { get; init; }

    /// <summary>标题：事件 / 告警。</summary>
    public required string Title { get; init; }

    /// <summary>正文：事件或故障的描述。</summary>
    public required string Body { get; init; }
}

/// <summary>
/// 桌面端的设备中枢：把云客户端、通道路由、MIoT-Spec 缓存与场景服务缝合成一个供界面使用的门面。
/// </summary>
/// <remarks>
/// <para>桌面窗口只需要这几条路径：登录态、设备目录、读值、写值、动作、场景；
/// 不装配历史采样、规则引擎与 Webhook 通知。</para>
/// <para>事件可能来自后台线程（云 MQTT / 局域网友好通道），订阅方负责切回 UI 线程。</para>
/// </remarks>
public sealed class DeviceHub : IDisposable
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly SemaphoreSlim _readGate = new(4, 4);
    private readonly Dictionary<string, MiotSpec> _specs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _specErrors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MijiaDevice> _facades = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, object?>> _values = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _channels = new(StringComparer.Ordinal);
    private readonly List<DeviceInfo> _devices = new();
    private readonly List<HomeInfo> _homes = new();
    private readonly List<IDisposable> _subscriptions = new();

    private MiotSpecClient? _specClient;
    private MiChannelRouter? _router;
    private LanMiioChannel? _lan;
    private CentralMqttChannel? _central;
    private CloudMqttChannel? _cloudMqtt;
    private MijiaSceneService? _sceneService;
    private IReadOnlyList<MijiaScene>? _sceneCache;
    private DateTimeOffset _sceneCacheAt;
    private IReadOnlyList<ConsumableItem>? _consumableCache;
    private DateTimeOffset _consumableAt;
    private DateTimeOffset _loadedAt;
    private bool _eventsSubscribed;

    /// <summary>创建设备中枢。</summary>
    public DeviceHub(AppSettings settings)
    {
        Settings = settings;

        // 凭据沿用 mihome CLI 写出的 auth.json：桌面端与命令行共用一次扫码结果
        Api = new MijiaApiClient();
    }

    /// <summary>当前设置（自定义名称、通道开关等由它决定）。</summary>
    public AppSettings Settings { get; private set; }

    /// <summary>云客户端。</summary>
    public MijiaApiClient Api { get; }

    /// <summary>设备目录快照。</summary>
    public IReadOnlyList<DeviceInfo> Devices
    {
        get
        {
            lock (_gate)
            {
                return _devices.ToList();
            }
        }
    }

    /// <summary>家庭目录快照。</summary>
    public IReadOnlyList<HomeInfo> Homes
    {
        get
        {
            lock (_gate)
            {
                return _homes.ToList();
            }
        }
    }

    /// <summary>最近一次加载失败的原因。</summary>
    public string? LoadError { get; private set; }

    /// <summary>属性值变化（云推送或本地写成功后触发）。</summary>
    public event EventHandler<DeviceValueEventArgs>? ValueChanged;

    /// <summary>设备上下线。</summary>
    public event EventHandler<(string Did, bool Online)>? OnlineChanged;

    /// <summary>设备主动上报的事件或故障告警（云 MQTT 的 <c>event_occured</c> / <c>fault</c> 属性）。</summary>
    public event EventHandler<DeviceEventNotice>? DeviceEventRaised;

    /// <summary>是否已有可用凭据。</summary>
    public bool HasCredentials => Api.HasCredentials;

    /// <summary>凭据文件路径。</summary>
    public string AuthFilePath => Api.AuthFilePath;

    /// <summary>账号昵称（登录响应下发，旧凭据为 <c>null</c>）。</summary>
    public string? NickName => Api.NickName;

    /// <summary>本地缓存头像路径；未登录或尚未下载时为 <c>null</c>。</summary>
    public string? AvatarPath { get; private set; }

    /// <summary>账号资料（昵称 / 头像）就绪或清空后触发。</summary>
    public event EventHandler? ProfileChanged;

    /// <summary>
    /// 下载账号头像到本地缓存并刷新界面；失败只保留昵称首字占位，不抛异常。
    /// </summary>
    public async Task RefreshProfileAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        AvatarPath = await Api.DownloadAvatarAsync(force, cancellationToken).ConfigureAwait(false);
        ProfileChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>应用设置被外部替换后同步一份引用。</summary>
    public void UpdateSettings(AppSettings settings) => Settings = settings;

    // ---------------------------------------------------------------- 会话

    /// <summary>校验当前凭据是否还能用（会走一次网络）。</summary>
    public async Task<bool> IsSessionValidAsync(CancellationToken cancellationToken = default)
    {
        if (!Api.HasCredentials)
        {
            return false;
        }

        try
        {
            return await Api.IsAvailableAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>清空凭据与全部缓存。</summary>
    public void Logout()
    {
        Api.Logout();
        AvatarPath = null;
        Reset();
        ProfileChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>清空设备、规格与通道缓存。</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _devices.Clear();
            _homes.Clear();
            _specs.Clear();
            _specErrors.Clear();
            _facades.Clear();
            _values.Clear();
            _channels.Clear();
            _sceneCache = null;
            _sceneCacheAt = default;
            _consumableCache = null;
            _consumableAt = default;
            _loadedAt = default;
            _eventsSubscribed = false;
        }

        foreach (var subscription in _subscriptions)
        {
            subscription.Dispose();
        }

        _subscriptions.Clear();

        _router = null;
        _lan = null;
        _sceneService = null;

        if (_central is not null)
        {
            _ = _central.DisposeAsync();
            _central = null;
        }

        if (_cloudMqtt is not null)
        {
            _ = _cloudMqtt.DisposeAsync();
            _cloudMqtt = null;
        }
    }

    // ---------------------------------------------------------------- 加载

    /// <summary>加载家庭、设备与规格（默认 30 秒内复用快照）。</summary>
    public async Task EnsureLoadedAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        await _loadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!force && _loadedAt != default && DateTimeOffset.UtcNow - _loadedAt < TimeSpan.FromSeconds(30))
            {
                return;
            }

            LoadError = null;

            if (!Api.HasCredentials)
            {
                lock (_gate)
                {
                    _devices.Clear();
                    _homes.Clear();
                    _loadedAt = DateTimeOffset.UtcNow;
                }

                return;
            }

            try
            {
                var homes = await Api.GetHomesListAsync(cancellationToken).ConfigureAwait(false);
                var devices = await Api.GetDevicesListAsync(null, cancellationToken).ConfigureAwait(false);

                lock (_gate)
                {
                    _homes.Clear();
                    _homes.AddRange(homes);
                    _devices.Clear();
                    _devices.AddRange(devices);
                }

                EnsureRouter();
                await PreloadSpecsAsync(cancellationToken).ConfigureAwait(false);
                SubscribeEvents();

                _loadedAt = DateTimeOffset.UtcNow;
            }
            catch (Exception ex) when (ex is MiHomeException or HttpRequestException or OperationCanceledException)
            {
                LoadError = ex.Message;
                throw;
            }
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private void EnsureRouter()
    {
        if (_router is not null)
        {
            // 设备目录刷新后同步一次局域网登记（IP / token 可能变了）
            FillLanDevices();
            return;
        }

        var router = new MiChannelRouter();
        TryAttachCentral(router);
        TryAttachLan(router);
        router.Add(new CloudHttpChannel(Api));

        if (Settings.EnablePush)
        {
            TryAttachCloudMqtt(router);
        }

        _router = router;
    }

    /// <summary>装配局域网 miIO 通道：云端设备信息里的 IP/token + 设置页手动登记的条目。</summary>
    private void TryAttachLan(MiChannelRouter router)
    {
        if (!Settings.EnableLan)
        {
            return;
        }

        _lan = new LanMiioChannel();
        FillLanDevices();
        if (_lan.DeviceIds.Count > 0)
        {
            router.Add(_lan);
        }
    }

    private void FillLanDevices()
    {
        var lan = _lan;
        if (lan is null)
        {
            return;
        }

        lan.Clear();

        // 云端设备信息里带 localip + 合法 token 的设备自动登记
        foreach (var device in Devices)
        {
            if (string.IsNullOrEmpty(device.Did))
            {
                continue;
            }

            var host = LanMiioChannel.GetLocalIp(device);
            var token = LanMiioChannel.GetToken(device);
            if (string.IsNullOrWhiteSpace(host)
                || token is null
                || token.Length != 32
                || !token.All(Uri.IsHexDigit))
            {
                continue;
            }

            try
            {
                lan.Add(device.Did, host, token);
            }
            catch (Exception ex) when (ex is ArgumentException or SocketException)
            {
                AppLog.Write($"局域网设备 {device.Did} 登记失败：{ex.Message}");
            }
        }

        // 手动条目优先于云端信息（用户显式配置的 IP / token 应当覆盖旧值）
        var manual = Settings.ManualLanDevices ?? new Dictionary<string, LanDeviceCredential>(StringComparer.Ordinal);
        foreach (var (did, credential) in manual)
        {
            if (credential is null
                || string.IsNullOrWhiteSpace(did)
                || string.IsNullOrWhiteSpace(credential.Host)
                || credential.Token is not { Length: 32 } manualToken
                || !manualToken.All(Uri.IsHexDigit))
            {
                continue;
            }

            try
            {
                lan.Add(did, credential.Host, credential.Token);
            }
            catch (Exception ex) when (ex is ArgumentException or SocketException)
            {
                AppLog.Write($"手动局域网设备 {did} 配置无效：{ex.Message}");
            }
        }
    }

    /// <summary>
    /// 接入中枢网关本地 MQTT：有客户端证书才装配，没有就只走云端，不拖慢启动。
    /// </summary>
    /// <remarks>
    /// 通道只服务网关 <c>getDevList</c> 里的设备，所以设备列表要异步拉取；
    /// 拉取完成前读写会自动落到云端，失败也不影响界面。
    /// </remarks>
    private void TryAttachCentral(MiChannelRouter router)
    {
        var uid = Api.AuthData.UserId;
        if (string.IsNullOrWhiteSpace(uid))
        {
            return;
        }

        var store = new MipsCertificateStore(uid: uid);
        if (!store.HasClientCertificate)
        {
            return;
        }

        var channel = new CentralMqttChannel(
            new CentralMipsOptions
            {
                Uid = uid,
                AuthFilePath = Api.AuthFilePath,
            },
            store);
        channel.Log = message => AppLog.Write($"中枢网关：{message}");

        _central = channel;
        router.Add(channel);
        router.AddEventSource(channel);
        _ = LoadCentralDevicesAsync(channel);
    }

    private static async Task LoadCentralDevicesAsync(CentralMqttChannel channel)
    {
        try
        {
            await channel.RefreshDeviceListAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLog.Write($"中枢网关不可用，本地控制回落云端：{ex.Message}");
        }
    }

    private void TryAttachCloudMqtt(MiChannelRouter router)
    {
        try
        {
            var oauth = new MiOAuthClient(
                new MiOAuthOptions { CloudServer = Api.Region.ToLowerInvariant() },
                new AuthStore(Api.AuthFilePath));

            if (!oauth.Load())
            {
                // 没做 OAuth 授权时不启用推送：界面靠定时刷新兜底
                return;
            }

            _cloudMqtt = new CloudMqttChannel(oauth);
            router.AddEventSource(_cloudMqtt);
        }
        catch (Exception)
        {
            _cloudMqtt = null;
        }
    }

    private async Task PreloadSpecsAsync(CancellationToken cancellationToken)
    {
        var snapshot = Devices;
        var tasks = snapshot.Select(info => LoadSpecAsync(info, cancellationToken));
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>取设备规格（带磁盘缓存；失败返回 <c>null</c> 并记录原因）。</summary>
    public async Task<MiotSpec?> LoadSpecAsync(DeviceInfo info, CancellationToken cancellationToken = default)
    {
        var did = info.Did;
        if (string.IsNullOrEmpty(did))
        {
            return null;
        }

        lock (_gate)
        {
            if (_specs.TryGetValue(did, out var cached))
            {
                return cached;
            }

            if (info.EffectiveSpecType is null)
            {
                _specErrors[did] = "该设备在云端没有公开的功能规格（常见于纯蓝牙产品）";
                return null;
            }
        }

        _specClient ??= new MiotSpecClient();

        await _readGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var spec = await _specClient.GetAsync(info, cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                _specs[did] = spec;
                _specErrors.Remove(did);
                _facades[did] = MijiaDevice.From(Api, info, spec, TimeSpan.Zero)
                    .WithRouter(_router ?? new MiChannelRouter().Add(new CloudHttpChannel(Api)));
            }

            return spec;
        }
        catch (Exception ex) when (ex is MiHomeException or HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            lock (_gate)
            {
                _specErrors[did] = ex.Message;
            }

            return null;
        }
        finally
        {
            _readGate.Release();
        }
    }

    /// <summary>取已缓存的规格。</summary>
    public MiotSpec? FindSpec(string did)
    {
        lock (_gate)
        {
            return _specs.TryGetValue(did, out var spec) ? spec : null;
        }
    }

    /// <summary>规格加载失败的原因。</summary>
    public string? SpecError(string did)
    {
        lock (_gate)
        {
            return _specErrors.TryGetValue(did, out var error) ? error : null;
        }
    }

    private void SubscribeEvents()
    {
        var router = _router;
        if (router is null || !Settings.EnablePush || _eventsSubscribed)
        {
            return;
        }

        _eventsSubscribed = true;
        var observer = new CallbackObserver<DeviceEvent>(OnDeviceEvent);
        var devices = Devices;

        foreach (var source in router.EventSources)
        {
            _subscriptions.Add(source.Events.Subscribe(observer));

            // 云 MQTT 要逐设备下发 SUBSCRIBE；虚拟子设备按父 did 订阅一次就够，
            // 单台失败不影响其它设备
            _ = Task.Run(async () =>
            {
                var subscribed = new HashSet<string>(StringComparer.Ordinal);
                foreach (var device in devices)
                {
                    if (string.IsNullOrEmpty(device.Did))
                    {
                        continue;
                    }

                    var target = MultiGangDevice.TargetOf(device.Did);

                    // 事件源只订阅它服务的设备：中枢网关还没拉到设备列表时先跳过，
                    // 列表到位后由通道自己补订阅，避免把没挂在网关上的设备也纳进来
                    if (!source.Supports(target) || !subscribed.Add(target))
                    {
                        continue;
                    }

                    try
                    {
                        await source.SubscribeAsync(target).ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        // 单台订阅失败静默跳过：定时刷新仍然能拿到值
                    }
                }
            });
        }
    }

    private void OnDeviceEvent(DeviceEvent e)
    {
        if (e.Kind == DeviceEventKind.PropertyChanged)
        {
            // 多键面板：云端只按父设备上报，siid 就是那一路的通道号，要同时回写给对应的虚拟子设备
            foreach (var target in PropertyEventTargets(e.Did, e.Siid))
            {
                var property = FindSpec(target)?.GetProperty(e.Siid, e.Piid);
                if (property is not null)
                {
                    StoreValue(target, property, e.Value);

                    // 故障属性从正常值变成故障值时，单独推一条告警（只按上报设备发一次，避免父子各弹一遍）
                    if (string.Equals(target, e.Did, StringComparison.Ordinal)
                        && IsFaultProperty(property)
                        && IsAbnormalValue(e.Value))
                    {
                        RaiseDeviceNotice(target, "设备告警", $"{Describe(property)}：{e.Value}");
                    }
                }

                ValueChanged?.Invoke(this, new DeviceValueEventArgs
                {
                    Did = target,
                    Siid = e.Siid,
                    Piid = e.Piid,
                    Value = e.Value,
                });
            }
        }
        else if (e.Kind == DeviceEventKind.Event)
        {
            var specEvent = FindSpec(e.Did)
                ?.GetService(e.Siid)
                ?.Events.FirstOrDefault(item => item.Iid == e.Piid);

            var description = specEvent is null
                ? $"事件 {e.Siid}.{e.Piid}"
                : string.IsNullOrWhiteSpace(specEvent.Description) ? specEvent.Name : specEvent.Description;

            RaiseDeviceNotice(e.Did, "设备事件", description);
        }
        else if (e.Kind is DeviceEventKind.Online or DeviceEventKind.Offline)
        {
            var online = e.Kind == DeviceEventKind.Online;
            lock (_gate)
            {
                var info = _devices.FirstOrDefault(d => string.Equals(d.Did, e.Did, StringComparison.Ordinal));
                if (info is not null)
                {
                    info.IsOnline = online;
                }
            }

            OnlineChanged?.Invoke(this, (e.Did, online));
        }
    }

    /// <summary>
    /// 一条属性推送要写到哪些设备：上报设备本身，外加同通道的虚拟子设备。
    /// </summary>
    /// <remarks>
    /// 多键面板的虚拟子设备在云端是父设备的三路 siid，推送只按父 did 上报；
    /// 若只写父设备，卡片上的第三路开关永远不会跟着变。
    /// </remarks>
    private IEnumerable<string> PropertyEventTargets(string did, int siid)
    {
        yield return did;

        // 本身是虚拟子设备：父设备那条推送由父设备自己处理，这里不反向扇出
        if (MultiGangDevice.IsVirtual(did))
        {
            yield break;
        }

        var devices = Devices;
        foreach (var info in devices)
        {
            if (info.Did is not { } child
                || !string.Equals(MultiGangDevice.ParentOf(child), did, StringComparison.Ordinal))
            {
                continue;
            }

            if (MultiGangDevice.ChannelOf(child) == siid)
            {
                yield return child;
            }
        }
    }

    private void RaiseDeviceNotice(string did, string title, string body)
    {
        DeviceEventRaised?.Invoke(this, new DeviceEventNotice
        {
            Did = did,
            DeviceName = DisplayName(did),
            Title = title,
            Body = body,
        });
    }

    private static bool IsFaultProperty(MiotProperty property)
        => property.Name.Contains("fault", StringComparison.OrdinalIgnoreCase)
           || string.Equals(property.Description, "故障", StringComparison.Ordinal);

    private static bool IsAbnormalValue(object? value) => value switch
    {
        null => false,
        bool boolean => boolean,
        int number => number != 0,
        long number => number != 0,
        double number => number != 0,
        string text => !string.IsNullOrWhiteSpace(text)
                       && !string.Equals(text, "0", StringComparison.Ordinal)
                       && !string.Equals(text, "none", StringComparison.OrdinalIgnoreCase)
                       && !string.Equals(text, "false", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    private static string Describe(MiotProperty property)
        => string.IsNullOrWhiteSpace(property.Description) ? property.Name : property.Description;

    // ---------------------------------------------------------------- 值缓存

    /// <summary>取设备当前值快照（键为 <c>siid.piid</c>）。</summary>
    public Dictionary<string, object?> Snapshot(string did)
        => _values.TryGetValue(did, out var bucket)
            ? new Dictionary<string, object?>(bucket, StringComparer.Ordinal)
            : new Dictionary<string, object?>(StringComparer.Ordinal);

    /// <summary>取单个属性值。</summary>
    public object? ValueOf(string did, int siid, int piid)
        => _values.TryGetValue(did, out var bucket)
           && bucket.TryGetValue(PropertyKey(siid, piid), out var value) ? value : null;

    /// <summary>属性键。</summary>
    public static string PropertyKey(int siid, int piid) => $"{siid}.{piid}";

    /// <summary>设备最近一次实际使用的通道（虚拟子设备回退到父设备的记录）。</summary>
    public string? ChannelOf(string did)
    {
        if (_channels.TryGetValue(did, out var channel))
        {
            return channel;
        }

        var parent = MultiGangDevice.ParentOf(did);
        return parent is not null && _channels.TryGetValue(parent, out var parentChannel) ? parentChannel : null;
    }

    private void StoreValue(string did, MiotProperty property, object? value)
    {
        var bucket = _values.GetOrAdd(did, _ => new ConcurrentDictionary<string, object?>(StringComparer.Ordinal));
        bucket[PropertyKey(property.Service.Iid, property.Iid)] = value;
        bucket[property.Name] = value;
    }

    // ---------------------------------------------------------------- 读值

    /// <summary>
    /// 批量读取设备属性：同一父设备（含多键面板派生出的多路虚拟子设备）合并成一次请求。
    /// </summary>
    /// <remarks>
    /// 虚拟子设备 did 形如 <c>&lt;父did&gt;.sN</c>，云端只认父 did + 该路 siid；
    /// 三路子设备各发一次全量读既慢又会被云端拖到 6 秒，所以按父 did 分组后一次请求覆盖所有通道。
    /// </remarks>
    public async Task ReadValuesAsync(IEnumerable<string> dids, CancellationToken cancellationToken = default)
    {
        var snapshot = Devices;
        var targets = dids.Distinct(StringComparer.Ordinal).ToList();
        var plans = new List<ReadPlan>();

        foreach (var did in targets)
        {
            var info = snapshot.FirstOrDefault(d => string.Equals(d.Did, did, StringComparison.Ordinal));
            if (info is null || info.IsOnline == false)
            {
                continue;
            }

            var spec = FindSpec(did) ?? await LoadSpecAsync(info, cancellationToken).ConfigureAwait(false);
            if (spec is null)
            {
                continue;
            }

            var target = MultiGangDevice.TargetOf(did);
            foreach (var property in SelectReadable(spec))
            {
                plans.Add(new ReadPlan(did, target, property));
            }
        }

        await Task.WhenAll(plans
                .GroupBy(plan => plan.Target, StringComparer.Ordinal)
                .Select(group => ReadGroupAsync(group.Key, group.ToList(), cancellationToken)))
            .ConfigureAwait(false);
    }

    private readonly record struct ReadPlan(string Owner, string Target, MiotProperty Property);

    private async Task ReadGroupAsync(string target, IReadOnlyList<ReadPlan> plans, CancellationToken cancellationToken)
    {
        var requests = plans
            .Select(plan => new PropertyRequest(target, plan.Property.Service.Iid, plan.Property.Iid))
            .Distinct()
            .ToList();

        if (requests.Count == 0)
        {
            return;
        }

        await _readGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var results = await Router.GetPropertiesAsync(requests, cancellationToken).ConfigureAwait(false);
            foreach (var plan in plans)
            {
                var result = results.FirstOrDefault(r =>
                    r.Siid == plan.Property.Service.Iid && r.Piid == plan.Property.Iid);
                if (result is not { Code: 0 })
                {
                    continue;
                }

                StoreValue(plan.Owner, plan.Property, Normalize(result.Value));
            }

            if (_router?.LastChannel(target) is { } last)
            {
                foreach (var owner in plans.Select(plan => plan.Owner).Distinct(StringComparer.Ordinal))
                {
                    _channels[owner] = last.ToString();
                }
            }
        }
        catch (Exception ex) when (ex is MiHomeException or HttpRequestException or ChannelUnavailableException or OperationCanceledException)
        {
            // 单台设备读失败不影响整轮刷新
        }
        finally
        {
            _readGate.Release();
        }
    }

    /// <summary>把云端返回的 JSON 值收敛成 CLR 基元，界面绑定才好处理。</summary>
    private static object? Normalize(object? value)
    {
        if (value is System.Text.Json.JsonElement element)
        {
            return element.ValueKind switch
            {
                System.Text.Json.JsonValueKind.True => true,
                System.Text.Json.JsonValueKind.False => false,
                System.Text.Json.JsonValueKind.Number => element.TryGetInt64(out var integer) ? integer : element.GetDouble(),
                System.Text.Json.JsonValueKind.String => element.GetString(),
                _ => element.ToString(),
            };
        }

        return value;
    }

    /// <summary>
    /// 挑出值得读取的属性：可写的优先，其次是关键传感器（趋势曲线要），最多 20 个。
    /// </summary>
    /// <remarks>
    /// 不「一次读全部」：空调、扫地机的规格动辄上百个属性，批量请求过大会被云端拒绝或超时。
    /// 关键传感器必须显式列进来，否则温湿度这类只读属性排在 20 个之外，趋势曲线就永远没有点。
    /// </remarks>
    public static IReadOnlyList<MiotProperty> SelectReadable(MiotSpec spec)
    {
        const int Limit = 20;
        var candidates = spec.Properties
            .Where(p => p.Service.Iid != 1 && p.Readable)
            .OrderBy(p => p.Service.Iid)
            .ThenBy(p => p.Iid)
            .ToList();

        var selected = new List<MiotProperty>(Limit);

        void Take(Func<MiotProperty, bool> predicate)
        {
            foreach (var property in candidates)
            {
                if (selected.Count >= Limit)
                {
                    return;
                }

                if (!selected.Contains(property) && predicate(property))
                {
                    selected.Add(property);
                }
            }
        }

        Take(p => p.Writable);
        Take(p => Array.IndexOf(SensorPriority, p.Name) >= 0);
        Take(_ => true);

        return selected;
    }

    /// <summary>趋势曲线上最值得看的只读传感器（读值时优先带上）。</summary>
    private static readonly string[] SensorPriority =
    {
        "temperature",
        "relative-humidity",
        "pm2_5",
        "pm10",
        "co2",
        "illuminance",
        "electrical-power",
        "power-consumption",
        "battery-level",
        "voltage",
    };

    // ---------------------------------------------------------------- 写值

    /// <summary>写属性值。</summary>
    public async Task<ActionResult> SetPropertyAsync(string did, MiotProperty property, object? value, CancellationToken cancellationToken = default)
    {
        if (!property.Writable)
        {
            throw new MiHomeException($"属性「{property.Description}」只读");
        }

        var normalized = property.Validate(value);
        var facade = FacadeOf(did);
        var result = await facade.SetAsync(property.FullName, normalized, cancellationToken).ConfigureAwait(false);

        if (result.Code is 0 or 1)
        {
            StoreValue(did, property, normalized);
            ValueChanged?.Invoke(this, new DeviceValueEventArgs
            {
                Did = did,
                Siid = property.Service.Iid,
                Piid = property.Iid,
                Value = normalized,
            });
        }

        return result;
    }

    /// <summary>执行动作。</summary>
    public async Task<ActionResult> RunActionAsync(
        string did,
        int siid,
        int aiid,
        IReadOnlyList<object?>? arguments = null,
        CancellationToken cancellationToken = default)
    {
        var facade = FacadeOf(did);
        var action = facade.Spec.GetAction(siid, aiid)
                     ?? throw new MiHomeException($"动作 {siid}.{aiid} 不存在");
        return await facade.RunActionAsync(action, arguments, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>设备里可作为小爱音箱的条目（在线的排前面）。</summary>
    public IReadOnlyList<DeviceInfo> Speakers => Devices
        .Where(XiaoiSpeaker.IsSpeaker)
        .OrderByDescending(d => d.IsOnline == true)
        .ToList();

    /// <summary>让小爱音箱执行自然语言指令（<c>execute-text-directive</c>）。</summary>
    public async Task<ActionResult> RunSpeakerCommandAsync(
        string did,
        string prompt,
        bool quiet = true,
        CancellationToken cancellationToken = default)
    {
        var facade = await SpeakerFacadeAsync(did, cancellationToken).ConfigureAwait(false);
        return await facade.RunSpeakerDirectiveAsync(prompt, quiet, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>让小爱音箱朗读一段文本（<c>play-text</c>）。</summary>
    public async Task<ActionResult> SpeakerPlayAsync(
        string did,
        string text,
        CancellationToken cancellationToken = default)
    {
        var facade = await SpeakerFacadeAsync(did, cancellationToken).ConfigureAwait(false);
        return await facade.RunSpeakerPlayTextAsync(text, cancellationToken).ConfigureAwait(false);
    }

    private async Task<MijiaDevice> SpeakerFacadeAsync(string did, CancellationToken cancellationToken)
    {
        var info = Devices.FirstOrDefault(d => string.Equals(d.Did, did, StringComparison.Ordinal))
                   ?? throw new MiHomeException($"设备不存在：{did}");

        if (!XiaoiSpeaker.IsSpeaker(info))
        {
            throw new MiHomeException($"「{info.Name}」不是小爱音箱（型号 {info.Model ?? "未知"}），不能用语音控制");
        }

        var spec = FindSpec(did) ?? await LoadSpecAsync(info, cancellationToken).ConfigureAwait(false);
        if (spec is null)
        {
            var reason = SpecError(did) ?? "规格加载失败";
            throw new MiHomeException($"「{info.Name}」没有可用的功能规格，无法作为小爱音箱使用：{reason}");
        }

        return FacadeOf(did);
    }

    private MijiaDevice FacadeOf(string did)
    {
        lock (_gate)
        {
            if (_facades.TryGetValue(did, out var facade))
            {
                return facade;
            }
        }

        var info = Devices.FirstOrDefault(d => string.Equals(d.Did, did, StringComparison.Ordinal))
                   ?? throw new MiHomeException($"设备不存在：{did}");
        var spec = FindSpec(did) ?? throw new MiHomeException($"设备 {info.Name} 的规格还没加载完成");

        var created = MijiaDevice.From(Api, info, spec, TimeSpan.Zero).WithRouter(Router);
        lock (_gate)
        {
            _facades[did] = created;
        }

        return created;
    }

    private MiChannelRouter Router
    {
        get
        {
            if (_router is null)
            {
                EnsureRouter();
            }

            return _router!;
        }
    }

    // ---------------------------------------------------------------- 场景

    /// <summary>场景列表（30 秒内复用）。</summary>
    public async Task<IReadOnlyList<MijiaScene>> GetScenesAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        if (!force && _sceneCache is not null && DateTimeOffset.UtcNow - _sceneCacheAt < TimeSpan.FromSeconds(30))
        {
            return _sceneCache;
        }

        var scenes = await SceneService.ListAsync(null, cancellationToken).ConfigureAwait(false);
        _sceneCache = scenes;
        _sceneCacheAt = DateTimeOffset.UtcNow;
        return scenes;
    }

    /// <summary>执行场景（本地可执行时优先走中枢网关）。</summary>
    public Task<SceneRunResult> RunSceneAsync(string sceneId, CancellationToken cancellationToken = default)
        => SceneService.RunAsync(sceneId, null, preferLocal: true, cancellationToken);

    private MijiaSceneService SceneService => _sceneService ??= new MijiaSceneService(
        new CloudSceneCatalog(Api),
        local: null);

    // ---------------------------------------------------------------- 耗材

    /// <summary>耗材列表（60 秒内复用；接口失败返回空列表）。</summary>
    public async Task<IReadOnlyList<ConsumableItem>> GetConsumablesAsync(
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        if (!force && _consumableCache is not null && DateTimeOffset.UtcNow - _consumableAt < TimeSpan.FromSeconds(60))
        {
            return _consumableCache;
        }

        try
        {
            var items = await Api.GetConsumableItemsAsync(null, cancellationToken).ConfigureAwait(false);
            _consumableCache = items;
            _consumableAt = DateTimeOffset.UtcNow;
            return items;
        }
        catch (Exception)
        {
            // 耗材统计失败不该影响设备列表
            _consumableCache ??= Array.Empty<ConsumableItem>();
            return _consumableCache;
        }
    }

    /// <summary>耗材是否低于不足阈值（与米家 App 的判定一致：<c>details.value &lt; details.inadeq.val</c>）。</summary>
    public static bool IsLowConsumable(ConsumableItem item)
    {
        if (item.Additional is not null
            && item.Additional.TryGetValue("is_ignore", out var ignore)
            && (ignore.ValueKind is System.Text.Json.JsonValueKind.True
                || (ignore.ValueKind is System.Text.Json.JsonValueKind.String
                    && ignore.GetString() is "true")))
        {
            return false;
        }

        if (item.Details is not { ValueKind: System.Text.Json.JsonValueKind.Object } details)
        {
            return false;
        }

        var value = ReadNumber(details, "value");
        var threshold = ReadThreshold(details);
        return value is not null && threshold is not null && value.Value < threshold.Value;
    }

    private static double? ReadNumber(System.Text.Json.JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            System.Text.Json.JsonValueKind.Number when value.TryGetDouble(out var number) => number,
            System.Text.Json.JsonValueKind.String
                when double.TryParse(value.GetString(), out var parsed) => parsed,
            _ => null,
        };
    }

    private static double? ReadThreshold(System.Text.Json.JsonElement details)
    {
        if (!details.TryGetProperty("inadeq", out var inadeq))
        {
            return null;
        }

        if (inadeq.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            var text = inadeq.GetString();
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(text);
                return ReadNumber(document.RootElement, "val");
            }
            catch (System.Text.Json.JsonException)
            {
                return null;
            }
        }

        return ReadNumber(inadeq, "val");
    }

    // ---------------------------------------------------------------- 展示名

    /// <summary>设备显示名：自定义名称优先。</summary>
    public string DisplayName(DeviceInfo info)
    {
        var did = info.Did ?? string.Empty;
        return Settings.CustomNameFor(did) ?? info.Name ?? did;
    }

    /// <summary>按 did 取显示名。</summary>
    public string DisplayName(string did)
    {
        var info = Devices.FirstOrDefault(d => string.Equals(d.Did, did, StringComparison.Ordinal));
        return info is null ? did : DisplayName(info);
    }

    /// <summary>设备所在房间名（云端下发时带 <c>room_name</c>，没有则归到「未分配」）。</summary>
    public static string RoomOf(DeviceInfo info)
    {
        if (info.Additional is not null)
        {
            foreach (var key in new[] { "room_name", "roomName" })
            {
                if (info.Additional.TryGetValue(key, out var element))
                {
                    var name = element.ValueKind == System.Text.Json.JsonValueKind.String
                        ? element.GetString()
                        : element.ToString();
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        return name!;
                    }
                }
            }
        }

        return "未分配房间";
    }

    /// <summary>家庭名。</summary>
    public string? HomeName(string? homeId)
        => homeId is null
            ? null
            : Homes.FirstOrDefault(h => string.Equals(h.Id, homeId, StringComparison.Ordinal))?.Name;

    /// <inheritdoc />
    public void Dispose()
    {
        Reset();
        if (_cloudMqtt is not null)
        {
            _ = _cloudMqtt.DisposeAsync();
            _cloudMqtt = null;
        }

        Api.Dispose();
        _loadGate.Dispose();
        _readGate.Dispose();
    }
}
