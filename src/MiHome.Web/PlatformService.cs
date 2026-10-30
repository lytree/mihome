using System.Collections.Concurrent;
using MiHome.Central;
using MiHome.Channels;
using MiHome.Cloud;
using MiHome.Cloud.Models;
using MiHome.Devices;
using MiHome.Local;
using MiHome.Scenes;
using MiHome.Spec;

namespace MiHome.Web;

/// <summary>管理接口的业务异常（带 HTTP 状态码）。</summary>
public sealed class PlatformException : Exception
{
    public PlatformException(int statusCode, string message, Exception? inner = null)
        : base(message, inner)
        => StatusCode = statusCode;

    public int StatusCode { get; }
}

/// <summary>
/// 平台核心：把云客户端、通道路由、规格缓存、场景服务与本地配置缝合成一个可被 Web 层调用的服务。
/// </summary>
/// <remarks>
/// <para>设备面板完全由 MIoT-Spec 推导，因此不区分型号；平台只负责「把规格翻译成控件」。</para>
/// <para>所有设备读写都经过 <see cref="MiChannelRouter"/>：中枢网关 → 局域网 miIO → 云 HTTP，逐级降级。</para>
/// </remarks>
public sealed class PlatformService : IAsyncDisposable
{
    private readonly PlatformOptions _options;
    private readonly ILogger<PlatformService> _logger;
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly SemaphoreSlim _ioGate = new(4, 4);
    private readonly object _specGate = new();
    private readonly List<IDisposable> _eventSubscriptions = new();

    private readonly List<DeviceInfo> _devices = new();
    private readonly List<HomeInfo> _homes = new();
    private readonly Dictionary<string, MiotSpec> _specsByDid = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _specErrors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MijiaDevice> _facades = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, object?>> _values = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _valueAt = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _channels = new(StringComparer.Ordinal);

    private MijiaApiClient? _api;
    private MiotSpecClient? _specClient;
    private MiChannelRouter? _router;
    private LanMiioChannel? _lan;
    private CentralMqttChannel? _central;
    private CloudMqttChannel? _cloudMqtt;
    private MijiaSceneService? _sceneService;
    private IReadOnlyList<SceneDto>? _sceneCache;
    private DateTimeOffset _sceneCacheAt;
    private DateTimeOffset _loadedAt;
    private bool _eventsSubscribed;
    private string? _loadError;

    public PlatformService(PlatformOptions options, CustomizationStore customizations, EventHub hub, ILogger<PlatformService> logger)
    {
        _options = options;
        _logger = logger;
        Customizations = customizations;
        Hub = hub;
        DataDirectory = options.ResolveDataDirectory();

        Hub.DeviceNameResolver = DescribeDevice;
        Hub.PropertyResolver = (did, siid, piid) =>
        {
            var property = FindSpec(did)?.GetProperty(siid, piid);
            return property is null ? (null, null) : (property.Name, ControlModel.LabelFor(property));
        };
    }

    /// <summary>事件总线。</summary>
    public EventHub Hub { get; }

    /// <summary>设备自定义配置。</summary>
    public CustomizationStore Customizations { get; }

    /// <summary>平台数据目录。</summary>
    public string DataDirectory { get; }

    /// <summary>是否演示模式。</summary>
    public bool Demo => _options.Demo;

    /// <summary>云客户端（惰性创建，未登录时也不为 <c>null</c>）。</summary>
    public MijiaApiClient Api
    {
        get
        {
            if (_api is null)
            {
                lock (_specGate)
                {
                    _api ??= new MijiaApiClient(new MijiaApiOptions { AuthFilePath = _options.AuthFile });
                }
            }

            return _api;
        }
    }

    /// <summary>设备目录（只读快照）。</summary>
    public IReadOnlyList<DeviceInfo> Devices => _devices;

    /// <summary>最近一次加载失败的原因。</summary>
    public string? LoadError => _loadError;

    private MiotSpecClient SpecClient
    {
        get
        {
            if (_specClient is null)
            {
                lock (_specGate)
                {
                    _specClient ??= new MiotSpecClient();
                }
            }

            return _specClient;
        }
    }

    // ---------------------------------------------------------------- 会话

    /// <summary>当前会话状态（不发起网络请求）。</summary>
    public SessionDto GetSession()
    {
        try
        {
            var auth = Api.AuthData;
            return new SessionDto(
                LoggedIn: _options.Demo || auth.IsComplete,
                Demo: _options.Demo,
                AuthFile: Api.AuthFilePath,
                UserId: auth.UserId,
                AuthError: _loadError,
                DataDirectory: DataDirectory);
        }
        catch (Exception ex)
        {
            return new SessionDto(false, _options.Demo, _options.AuthFile ?? string.Empty, null, ex.Message, DataDirectory);
        }
    }

    /// <summary>登录成功后清空缓存并重新加载。</summary>
    public async Task OnLoggedInAsync(CancellationToken cancellationToken = default)
    {
        Reset();
        await EnsureLoadedAsync(force: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>退出登录。</summary>
    public void Logout()
    {
        if (!_options.Demo)
        {
            Api.Logout();
        }

        Reset();
    }

    /// <summary>清空设备、规格、通道缓存。</summary>
    public void Reset()
    {
        lock (_specGate)
        {
            _devices.Clear();
            _homes.Clear();
            _specsByDid.Clear();
            _specErrors.Clear();
            _facades.Clear();
            _values.Clear();
            _valueAt.Clear();
            _channels.Clear();
            _sceneCache = null;
            _loadedAt = default;
            _eventsSubscribed = false;
        }

        foreach (var subscription in _eventSubscriptions)
        {
            subscription.Dispose();
        }

        _eventSubscriptions.Clear();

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

    /// <summary>确保设备目录与规格已加载（30 秒内复用快照）。</summary>
    public async Task EnsureLoadedAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        await _loadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!force && _loadedAt != default && DateTimeOffset.UtcNow - _loadedAt < TimeSpan.FromSeconds(30))
            {
                return;
            }

            _loadError = null;

            if (_options.Demo)
            {
                BuildDemo();
                _loadedAt = DateTimeOffset.UtcNow;
                return;
            }

            if (!Api.HasCredentials)
            {
                _devices.Clear();
                _homes.Clear();
                _loadedAt = DateTimeOffset.UtcNow;
                return;
            }

            try
            {
                _homes.Clear();
                _homes.AddRange(await Api.GetHomesListAsync(cancellationToken).ConfigureAwait(false));

                _devices.Clear();
                _devices.AddRange(await Api.GetDevicesListAsync(null, cancellationToken).ConfigureAwait(false));

                EnsureRouter();
                await PreloadSpecsAsync(cancellationToken).ConfigureAwait(false);
                SubscribeEvents();

                _loadedAt = DateTimeOffset.UtcNow;
            }
            catch (MiLoginException ex)
            {
                _loadError = ex.Message;
                throw new PlatformException(401, $"登录状态已失效：{ex.Message}", ex);
            }
            catch (Exception ex) when (ex is MiHomeException or HttpRequestException or OperationCanceledException)
            {
                _loadError = ex.Message;
                throw new PlatformException(502, $"读取米家设备列表失败：{ex.Message}", ex);
            }
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private void BuildDemo()
    {
        _devices.Clear();
        _homes.Clear();
        _specsByDid.Clear();
        _specErrors.Clear();
        _facades.Clear();

        var home = new HomeInfo { Id = "demo-home", Name = "我的家（演示）", Uid = "demo" };
        _homes.Add(home);

        var seeds = new Dictionary<string, (int Siid, int Piid, object? Value)[]>(StringComparer.Ordinal)
        {
            ["demo-lamp"] = new (int, int, object?)[] { (2, 1, true), (2, 2, 72), (2, 3, 4200), (2, 4, 0), (2, 5, 16_744_448) },
            ["demo-strip"] = new (int, int, object?)[] { (2, 1, false), (2, 2, 40), (2, 3, 3000), (2, 4, 1), (2, 5, 16_711_680) },
            ["demo-plug"] = new (int, int, object?)[] { (2, 1, true), (2, 2, 12.4), (3, 1, 0.35) },
            ["demo-ht"] = new (int, int, object?)[] { (2, 1, 23.4), (2, 2, 56), (4, 1, 88) },
            ["demo-motion"] = new (int, int, object?)[] { (3, 1, false), (4, 1, 74) },
            ["demo-curtain"] = new (int, int, object?)[] { (2, 1, 0), (2, 2, 100), (2, 3, 100) },
        };

        foreach (var (info, spec) in DemoHome.Create())
        {
            _devices.Add(info);
            _specsByDid[info.Did!] = spec;
            _facades[info.Did!] = MijiaDevice.From(Api, info, spec, TimeSpan.Zero);

            var bucket = _values.GetOrAdd(info.Did!, _ => new ConcurrentDictionary<string, object?>(StringComparer.Ordinal));
            foreach (var property in spec.Properties)
            {
                bucket[ControlModel.PropertyKey(property.Service.Iid, property.Iid)] = DefaultValue(property);
            }

            if (seeds.TryGetValue(info.Did!, out var values))
            {
                foreach (var (siid, piid, value) in values)
                {
                    bucket[ControlModel.PropertyKey(siid, piid)] = value;
                    var property = spec.GetProperty(siid, piid);
                    if (property is not null)
                    {
                        bucket[property.Name] = value;
                    }
                }
            }

            _valueAt[info.Did!] = DateTimeOffset.UtcNow;
            _channels[info.Did!] = info.IsOnline == false ? "—" : "CloudHttp";
        }
    }

    private static object? DefaultValue(MiotProperty property) => property.Format switch
    {
        MiotFormat.Bool => false,
        MiotFormat.String => string.Empty,
        _ => property.ValueRange?.Min ?? 0,
    };

    private void EnsureRouter()
    {
        if (_router is null)
        {
            var router = new MiChannelRouter();
            if (_options.Verbose)
            {
                router.Log = message => _logger.LogDebug("{Channel}", message);
            }

            // 中枢网关：只有已经换过客户端证书才装配，否则每次请求都要白等一次发现与握手
            if (_options.EnableCentral && !string.IsNullOrEmpty(Api.AuthData.UserId))
            {
                if (TryCreateCentral(out var central, out var centralError))
                {
                    _central = central;
                    router.Add(central!);

                    // 网关的设备清单决定 CanHandle：后台拉一次，失败就自动降级到其它通道
                    var channel = central!;
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await channel.RefreshDeviceListAsync(CancellationToken.None).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogInformation("中枢网关设备列表获取失败，本地通道暂不可用：{Message}", ex.Message);
                        }
                    });
                }
                else if (centralError is not null)
                {
                    _logger.LogInformation("中枢网关本地通道未启用：{Reason}", centralError);
                }
            }

            // 局域网 miIO：只服务有 localip + token 的设备
            if (_options.EnableLan)
            {
                _lan = new LanMiioChannel();
                _lan.AddRange(_devices);
                if (_lan.DeviceIds.Count > 0)
                {
                    router.Add(_lan);
                }
            }

            router.Add(new CloudHttpChannel(Api));

            // 云 MQTT：只在 OAuth 令牌已存在时作为事件源（不参与读写选路）
            if (_options.EnablePush)
            {
                TryAttachCloudMqtt(router);
            }

            _router = router;
        }
        else if (_lan is not null)
        {
            // 设备列表刷新后，局域网条目可能新增
            _lan.Clear();
            _lan.AddRange(_devices);
        }
    }

    private bool TryCreateCentral(out CentralMqttChannel? channel, out string? error)
    {
        channel = null;
        error = null;

        try
        {
            var uid = Api.AuthData.UserId;
            if (string.IsNullOrEmpty(uid))
            {
                error = "尚未登录";
                return false;
            }

            var store = new MipsCertificateStore(null, uid, Api.Region.ToLowerInvariant());
            if (!store.HasClientCertificate)
            {
                error = "缺少网关客户端证书（先在命令行执行 mihome central cert）";
                return false;
            }

            channel = new CentralMqttChannel(new CentralMipsOptions
            {
                Uid = uid,
                AuthFilePath = Api.AuthFilePath,
                CloudServer = Api.Region.ToLowerInvariant(),
            }, store);

            if (_options.Verbose && channel is not null)
            {
                channel.Log = message => _logger.LogDebug("central: {Message}", message);
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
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
                _logger.LogInformation("云 MQTT 推送未启用：没有 OAuth 令牌（命令行执行 mihome login --oauth）");
                return;
            }

            _cloudMqtt = new CloudMqttChannel(oauth);
            router.AddEventSource(_cloudMqtt);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "云 MQTT 通道初始化失败");
        }
    }

    private async Task PreloadSpecsAsync(CancellationToken cancellationToken)
    {
        var tasks = _devices.Select(info => LoadSpecAsync(info, cancellationToken)).ToList();
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private async Task<MiotSpec?> LoadSpecAsync(DeviceInfo info, CancellationToken cancellationToken)
    {
        var did = info.Did;
        if (string.IsNullOrEmpty(did))
        {
            return null;
        }

        lock (_specGate)
        {
            if (_specsByDid.TryGetValue(did, out var cached))
            {
                return cached;
            }
        }

        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var spec = await SpecClient.GetAsync(info, cancellationToken).ConfigureAwait(false);
            lock (_specGate)
            {
                _specsByDid[did] = spec;
                _specErrors.Remove(did);
                _facades[did] = MijiaDevice.From(Api, info, spec, TimeSpan.Zero)
                    .WithRouter(_router ?? new MiChannelRouter().Add(new CloudHttpChannel(Api)));
            }

            return spec;
        }
        catch (Exception ex) when (ex is MiHomeException or HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            lock (_specGate)
            {
                _specErrors[did] = ex.Message;
            }

            return null;
        }
        finally
        {
            _ioGate.Release();
        }
    }

    private void SubscribeEvents()
    {
        if (_router is null || !_options.EnablePush || _eventsSubscribed)
        {
            return;
        }

        _eventsSubscribed = true;
        var observer = new CallbackObserver<DeviceEvent>(OnDeviceEvent);

        foreach (var source in _router.EventSources)
        {
            _eventSubscriptions.Add(source.Events.Subscribe(observer));

            // 云 MQTT 需要逐设备下发 SUBSCRIBE；单台失败不影响其它设备
            _ = Task.Run(async () =>
            {
                foreach (var device in _devices)
                {
                    if (string.IsNullOrEmpty(device.Did))
                    {
                        continue;
                    }

                    try
                    {
                        await source.SubscribeAsync(device.Did).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "订阅 {Did} 推送失败", device.Did);
                    }
                }
            });
        }

        // 中枢网关既是通道又是事件源（未被 AddEventSource 注册时补一次订阅）
        foreach (var channel in _router.Channels.Where(c => c.Events is not null))
        {
            if (_router.EventSources.Any(s => s.Kind == channel.Kind))
            {
                continue;
            }

            _eventSubscriptions.Add(channel.Events!.Subscribe(observer));
        }

    }

    private void OnDeviceEvent(DeviceEvent e)
    {
        if (e.Kind == DeviceEventKind.PropertyChanged)
        {
            var property = FindSpec(e.Did)?.GetProperty(e.Siid, e.Piid);
            if (property is not null)
            {
                StoreValue(e.Did, property, e.Value);
            }
        }
        else if (e.Kind is DeviceEventKind.Online or DeviceEventKind.Offline)
        {
            var info = _devices.FirstOrDefault(d => string.Equals(d.Did, e.Did, StringComparison.Ordinal));
            if (info is not null)
            {
                info.IsOnline = e.Kind == DeviceEventKind.Online;
            }
        }

        Hub.Publish(e);
    }

    // ---------------------------------------------------------------- 设备

    /// <summary>概览页与设备列表用的卡片。</summary>
    public async Task<IReadOnlyList<DeviceCardDto>> GetCardsAsync(bool refreshValues, CancellationToken cancellationToken)
    {
        await EnsureLoadedAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        if (refreshValues)
        {
            var targets = _devices
                .Where(d => d.IsOnline != false)
                .Select(d => d.Did!)
                .Where(d => !string.IsNullOrEmpty(d))
                .Take(40)
                .ToList();

            if (targets.Count > 0)
            {
                try
                {
                    await ReadValuesAsync(targets, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "刷新设备状态失败");
                }
            }
        }

        return _devices.Select(BuildCard).ToList();
    }

    private DeviceCardDto BuildCard(DeviceInfo info)
    {
        var did = info.Did ?? string.Empty;
        var customization = Customizations.Get(did);
        var spec = FindSpec(did);
        var facade = FindFacade(did);
        var values = Snapshot(did);
        var (primary, primaryValue) = ControlModel.CardPrimary(facade, values);

        return new DeviceCardDto(
            did,
            info.Name ?? string.Empty,
            customization.Alias ?? info.Name ?? did,
            info.Model ?? string.Empty,
            info.EffectiveSpecType,
            info.IsOnline ?? false,
            info.HomeId,
            customization.Room,
            ControlModel.Category(info.EffectiveSpecType, info.Model),
            customization.Favorite,
            customization.Hidden,
            spec is not null,
            _channels.TryGetValue(did, out var channel) ? channel : null,
            primary?.Name,
            primary?.Service.Iid,
            primary?.Iid,
            primaryValue,
            ControlModel.Headline(spec, values));
    }

    /// <summary>设备详情面板。</summary>
    public async Task<DevicePanelDto> GetPanelAsync(string did, bool refresh, CancellationToken cancellationToken)
    {
        await EnsureLoadedAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        var info = _devices.FirstOrDefault(d => string.Equals(d.Did, did, StringComparison.Ordinal))
                   ?? throw new PlatformException(404, $"设备不存在：{did}");

        var spec = FindSpec(did) ?? await LoadSpecAsync(info, cancellationToken).ConfigureAwait(false)
                   ?? throw new PlatformException(502, $"设备 {info.Name} 的 MIoT-Spec 加载失败：{(_specErrors.TryGetValue(did, out var error) ? error : "未知原因")}");

        if (refresh && info.IsOnline != false)
        {
            try
            {
                await ReadDeviceValuesAsync(info, spec, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "读取 {Did} 属性失败", did);
            }
        }

        var facade = FindFacade(did) ?? MijiaDevice.From(Api, info, spec, TimeSpan.Zero).WithRouter(RouterForRead());
        var customization = Customizations.Get(did);

        return ControlModel.BuildPanel(
            facade,
            customization,
            Snapshot(did),
            _channels.TryGetValue(did, out var channel2) ? channel2 : null,
            _valueAt.TryGetValue(did, out var at) ? at.ToUnixTimeMilliseconds() : null);
    }

    /// <summary>批量读取设备值（用于列表页刷新）。</summary>
    public async Task<Dictionary<string, Dictionary<string, object?>>> ReadValuesAsync(
        IReadOnlyCollection<string> dids,
        CancellationToken cancellationToken)
    {
        await EnsureLoadedAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var distinct = dids.Distinct(StringComparer.Ordinal).ToList();

        await Task.WhenAll(distinct.Select(async did =>
        {
            var info = _devices.FirstOrDefault(d => string.Equals(d.Did, did, StringComparison.Ordinal));
            var spec = FindSpec(did);
            if (info is null || spec is null || info.IsOnline == false)
            {
                return;
            }

            try
            {
                await ReadDeviceValuesAsync(info, spec, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "读取 {Did} 失败", did);
            }
        })).ConfigureAwait(false);

        return distinct.ToDictionary(did => did, Snapshot, StringComparer.Ordinal);
    }

    private async Task ReadDeviceValuesAsync(DeviceInfo info, MiotSpec spec, CancellationToken cancellationToken)
    {
        var did = info.Did!;
        if (_options.Demo)
        {
            _valueAt[did] = DateTimeOffset.UtcNow;
            return;
        }

        var properties = ControlModel.SelectReadable(spec);
        if (properties.Count == 0)
        {
            return;
        }

        var requests = properties
            .Select(p => new PropertyRequest(did, p.Service.Iid, p.Iid))
            .ToList();

        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var results = await RouterForRead().GetPropertiesAsync(requests, cancellationToken).ConfigureAwait(false);
            foreach (var result in results)
            {
                if (result.Code != 0)
                {
                    continue;
                }

                var property = spec.GetProperty(result.Siid, result.Piid);
                if (property is not null)
                {
                    StoreValue(did, property, result.Value);
                }
            }

            if (_router?.LastChannel(did) is { } last)
            {
                _channels[did] = last.ToString();
            }

            _valueAt[did] = DateTimeOffset.UtcNow;
        }
        finally
        {
            _ioGate.Release();
        }
    }

    /// <summary>写属性（按 siid/piid）。</summary>
    public async Task<WriteResultDto> SetPropertyAsync(string did, int siid, int piid, object? value, CancellationToken cancellationToken)
    {
        await EnsureLoadedAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        var info = RequireDevice(did);
        var spec = FindSpec(did) ?? throw new PlatformException(404, $"设备 {did} 尚无规格，无法写入");
        var property = spec.GetProperty(siid, piid) ?? throw new PlatformException(404, $"属性 {siid}.{piid} 不存在");

        return await WriteAsync(info, property, value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>按属性名写（自动化规则与场景用）。</summary>
    public async Task<WriteResultDto> SetPropertyByNameAsync(string did, string propertyName, object? value, CancellationToken cancellationToken)
    {
        await EnsureLoadedAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var info = RequireDevice(did);
        var spec = FindSpec(did) ?? throw new PlatformException(404, $"设备 {did} 尚无规格，无法写入");
        var property = spec.GetProperty(propertyName)
                       ?? spec.Properties.FirstOrDefault(p => string.Equals(p.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                       ?? throw new PlatformException(404, $"设备 {did} 没有属性 {propertyName}");

        return await WriteAsync(info, property, value, cancellationToken).ConfigureAwait(false);
    }

    private async Task<WriteResultDto> WriteAsync(DeviceInfo info, MiotProperty property, object? value, CancellationToken cancellationToken)
    {
        var did = info.Did!;
        if (!property.Writable)
        {
            throw new PlatformException(400, $"属性 {ControlModel.LabelFor(property)} 只读");
        }

        // 先按规格校验：类型、范围、枚举都在这里拦下，错误直接变成 400 而不是 500
        object? normalized;
        try
        {
            normalized = property.Validate(value);
        }
        catch (ArgumentException ex)
        {
            throw new PlatformException(400, ex.Message, ex);
        }

        if (_options.Demo)
        {
            StoreValue(did, property, normalized);
            Hub.Publish(new DeviceEvent
            {
                Did = did,
                Kind = DeviceEventKind.PropertyChanged,
                Siid = property.Service.Iid,
                Piid = property.Iid,
                Value = normalized,
                Timestamp = DateTimeOffset.Now,
            });
            return new WriteResultDto(true, 0, null, "Demo");
        }

        var facade = FindFacade(did)
                     ?? throw new PlatformException(404, $"设备 {did} 尚未就绪");

        try
        {
            var result = await facade.SetAsync(property.FullName, normalized, cancellationToken).ConfigureAwait(false);
            if (result.Code is not (0 or 1))
            {
                return new WriteResultDto(false, result.Code, result.Message, ChannelOf(did));
            }

            // 乐观更新：有推送时会收到同样的值，没有推送时界面也不会停在旧状态
            StoreValue(did, property, normalized);
            return new WriteResultDto(true, result.Code, result.Message, ChannelOf(did));
        }
        catch (ArgumentException ex)
        {
            throw new PlatformException(400, ex.Message, ex);
        }
        catch (DeviceSetException ex)
        {
            throw new PlatformException(502, ex.Message, ex);
        }
        catch (ChannelUnavailableException ex)
        {
            throw new PlatformException(503, ex.Message, ex);
        }
        catch (MiLoginException ex)
        {
            throw new PlatformException(401, $"登录状态已失效：{ex.Message}", ex);
        }
    }

    /// <summary>执行动作。</summary>
    public async Task<WriteResultDto> RunActionAsync(string did, int siid, int aiid, IReadOnlyList<object?>? arguments, CancellationToken cancellationToken)
    {
        await EnsureLoadedAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        var info = RequireDevice(did);
        var spec = FindSpec(did) ?? throw new PlatformException(404, $"设备 {did} 尚无规格");
        // aiid 只在服务内唯一，必须带上 siid 才不会打到同号动作
        var action = spec.GetAction(siid, aiid)
                     ?? spec.Actions.FirstOrDefault(a => a.Iid == aiid)
                     ?? throw new PlatformException(404, $"动作 {siid}.{aiid} 不存在");

        if (_options.Demo)
        {
            return new WriteResultDto(true, 0, "演示模式已模拟执行", "Demo");
        }

        var facade = FindFacade(did) ?? throw new PlatformException(404, $"设备 {did} 尚未就绪");
        try
        {
            var result = await facade.RunActionAsync(action.FullName, arguments, cancellationToken).ConfigureAwait(false);
            return new WriteResultDto(result.Code is 0 or 1, result.Code, result.Message, ChannelOf(did));
        }
        catch (ArgumentException ex)
        {
            throw new PlatformException(400, ex.Message, ex);
        }
        catch (ChannelUnavailableException ex)
        {
            throw new PlatformException(503, ex.Message, ex);
        }
        catch (MiLoginException ex)
        {
            throw new PlatformException(401, $"登录状态已失效：{ex.Message}", ex);
        }
    }

    // ---------------------------------------------------------------- 历史采样

    /// <summary>
    /// 采样一次：读取在线设备的关键数值，返回可落盘的历史点。
    /// </summary>
    /// <remarks>
    /// 复用列表页那套批量读值（每台设备一次请求），不逐属性读：
    /// 采样间隔以分钟计，没必要为了画曲线把云端打出限流。
    /// </remarks>
    public async Task<IReadOnlyList<DeviceSample>> SampleAsync(CancellationToken cancellationToken)
    {
        await EnsureLoadedAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        var dids = _devices
            .Where(d => !string.IsNullOrEmpty(d.Did))
            .Where(d => _options.Demo || d.IsOnline != false)
            .Select(d => d.Did!)
            .Take(40)
            .ToList();

        if (dids.Count == 0)
        {
            return Array.Empty<DeviceSample>();
        }

        if (!_options.Demo)
        {
            try
            {
                await ReadValuesAsync(dids, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "采样读值失败");
            }
        }

        return dids
            .Select(did => new DeviceSample(did, BuildSamplePoints(did)))
            .Where(sample => sample.Values.Count > 0)
            .ToList();
    }

    private IReadOnlyList<HistoryValue> BuildSamplePoints(string did)
    {
        var spec = FindSpec(did);
        if (spec is null)
        {
            return Array.Empty<HistoryValue>();
        }

        var values = Snapshot(did);
        var points = new List<HistoryValue>();

        foreach (var property in ControlModel.SelectChartable(spec))
        {
            var key = ControlModel.PropertyKey(property.Service.Iid, property.Iid);
            var value = values.TryGetValue(key, out var byKey)
                ? byKey
                : values.TryGetValue(property.Name, out var byName) ? byName : null;

            if (value is not null && RuleEngine.TryNumber(value, out var number) && double.IsFinite(number))
            {
                points.Add(new HistoryValue(key, number));
            }
        }

        return points;
    }

    // ---------------------------------------------------------------- 场景

    /// <summary>场景列表（本地可执行的会标注）。</summary>
    public async Task<IReadOnlyList<SceneDto>> GetScenesAsync(bool force, CancellationToken cancellationToken)
    {
        if (_options.Demo)
        {
            return new List<SceneDto>
            {
                new("demo-1", "回家模式", "demo-home", true),
                new("demo-2", "观影模式", "demo-home", true),
                new("demo-3", "全屋关灯", "demo-home", false),
            };
        }

        await EnsureLoadedAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!force && _sceneCache is not null && DateTimeOffset.UtcNow - _sceneCacheAt < TimeSpan.FromSeconds(30))
        {
            return _sceneCache;
        }

        try
        {
            var scenes = await SceneService.ListAsync(null, cancellationToken).ConfigureAwait(false);
            _sceneCache = scenes.Select(s => new SceneDto(s.Id, s.Name, s.HomeId, s.Local)).ToList();
            _sceneCacheAt = DateTimeOffset.UtcNow;
            return _sceneCache;
        }
        catch (Exception ex) when (ex is MiHomeException or HttpRequestException)
        {
            throw new PlatformException(502, $"读取场景失败：{ex.Message}", ex);
        }
    }

    /// <summary>执行场景。</summary>
    public async Task<(bool Success, string? Name, string? Channel, string? Message)> RunSceneAsync(
        string sceneId,
        bool preferLocal,
        CancellationToken cancellationToken)
    {
        if (_options.Demo)
        {
            Hub.PublishNotice("Scene", $"演示模式：已执行场景 {sceneId}");
            return (true, sceneId, "Demo", "演示模式");
        }

        await EnsureLoadedAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        try
        {
            var result = await SceneService.RunAsync(sceneId, null, preferLocal, cancellationToken).ConfigureAwait(false);
            var name = _sceneCache?.FirstOrDefault(s => s.Id == result.SceneId)?.Name;
            return (result.Success, name ?? result.SceneName, result.Channel?.ToString(), result.Message);
        }
        catch (MultipleDevicesFoundException ex)
        {
            throw new PlatformException(400, ex.Message, ex);
        }
        catch (Exception ex) when (ex is MiHomeException or HttpRequestException)
        {
            throw new PlatformException(502, $"执行场景失败：{ex.Message}", ex);
        }
    }

    private MijiaSceneService SceneService => _sceneService ??= new MijiaSceneService(
        new CloudSceneCatalog(Api),
        _central)
    {
        Log = message => _logger.LogDebug("场景：{Message}", message),
    };

    // ---------------------------------------------------------------- 诊断

    /// <summary>自检：凭据、通道、证书、规格缓存。</summary>
    public async Task<DiagnosticsDto> GetDiagnosticsAsync(CancellationToken cancellationToken)
    {
        await EnsureLoadedAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        var authFile = Api.AuthFilePath;
        var tokenValid = false;
        if (!_options.Demo && Api.HasCredentials)
        {
            try
            {
                tokenValid = await Api.IsAvailableAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                tokenValid = false;
            }
        }

        var uid = Api.AuthData.UserId;
        var store = string.IsNullOrEmpty(uid) ? null : new MipsCertificateStore(null, uid!, Api.Region.ToLowerInvariant());
        var centralConfigured = store?.HasClientCertificate ?? false;
        TimeSpan? validity = null;
        if (centralConfigured)
        {
            try
            {
                validity = store!.RemainingValidity();
            }
            catch (Exception)
            {
                validity = null;
            }
        }

        var specCache = MiotSpecClient.DefaultCacheDirectory;
        var specFiles = 0;
        try
        {
            specFiles = Directory.Exists(specCache) ? Directory.GetFiles(specCache, "*.json").Length : 0;
        }
        catch (IOException)
        {
            specFiles = 0;
        }

        return new DiagnosticsDto(
            CloudReady: _options.Demo || Api.HasCredentials,
            TokenValid: tokenValid || _options.Demo,
            AuthFile: authFile,
            AuthFileExists: File.Exists(authFile),
            DeviceCount: _devices.Count,
            LanDevices: _router?.Channels.OfType<LanMiioChannel>().FirstOrDefault()?.DeviceIds.Count ?? 0,
            CentralConfigured: centralConfigured,
            CertificateValidity: validity,
            CentralError: centralConfigured ? null : "缺少网关证书（命令行执行 mihome central cert 后重启平台）",
            SpecCacheDirectory: specCache,
            SpecCachedFiles: specFiles,
            Channels: _router?.Channels.Select(c => $"{c.Name}({c.Kind})").ToList() ?? new List<string>(),
            PlatformVersion: typeof(PlatformService).Assembly.GetName().Version?.ToString() ?? "0.1.0");
    }

    /// <summary>局域网发现（UDP 握手 + mDNS）。</summary>
    public async Task<IReadOnlyList<DiscoveredDto>> DiscoverAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var found = await MiioDiscovery.DiscoverAsync(timeout, cancellationToken).ConfigureAwait(false);
        return found
            .Select(d => new DiscoveredDto(d.Address, d.Port, d.DeviceId == 0 ? null : d.DeviceId.ToString(), d.Name, d.Model, d.IsBound))
            .ToList();
    }

    // ---------------------------------------------------------------- 辅助

    /// <summary>取设备展示名（自定义名称优先）。</summary>
    public string DescribeDevice(string did)
    {
        var info = _devices.FirstOrDefault(d => string.Equals(d.Did, did, StringComparison.Ordinal));
        if (info is null)
        {
            return did;
        }

        return Customizations.Get(did).Alias ?? info.Name ?? did;
    }

    /// <summary>家庭名称。</summary>
    public string? DescribeHome(string homeId)
        => _homes.FirstOrDefault(h => string.Equals(h.Id, homeId, StringComparison.Ordinal))?.Name;

    /// <summary>当前实际可用的本地通道（给概览页显示一行提示）。</summary>
    public string? DiagnosticsGateway()
    {
        if (_central?.Devices is { Count: > 0 })
        {
            return "中枢网关";
        }

        if (_lan is { DeviceIds.Count: > 0 })
        {
            return "局域网直连";
        }

        return _router is not null ? "米家云" : null;
    }

    /// <summary>取规格。</summary>
    public MiotSpec? FindSpec(string did)
    {
        lock (_specGate)
        {
            return _specsByDid.TryGetValue(did, out var spec) ? spec : null;
        }
    }

    private MijiaDevice? FindFacade(string did)
    {
        lock (_specGate)
        {
            return _facades.TryGetValue(did, out var facade) ? facade : null;
        }
    }

    private DeviceInfo RequireDevice(string did)
        => _devices.FirstOrDefault(d => string.Equals(d.Did, did, StringComparison.Ordinal))
           ?? throw new PlatformException(404, $"设备不存在：{did}");

    private MiChannelRouter RouterForRead()
    {
        if (_router is not null)
        {
            return _router;
        }

        EnsureRouter();
        return _router!;
    }

    private string? ChannelOf(string did) => _channels.TryGetValue(did, out var channel) ? channel : null;

    private Dictionary<string, object?> Snapshot(string did)
        => _values.TryGetValue(did, out var bucket)
            ? new Dictionary<string, object?>(bucket, StringComparer.Ordinal)
            : new Dictionary<string, object?>(StringComparer.Ordinal);

    private void StoreValue(string did, MiotProperty property, object? value)
    {
        var bucket = _values.GetOrAdd(did, _ => new ConcurrentDictionary<string, object?>(StringComparer.Ordinal));
        bucket[ControlModel.PropertyKey(property.Service.Iid, property.Iid)] = value;
        bucket[property.Name] = value;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        Reset();
        if (_cloudMqtt is not null)
        {
            await _cloudMqtt.DisposeAsync().ConfigureAwait(false);
        }

        _api?.Dispose();
        _loadGate.Dispose();
        _ioGate.Dispose();
    }
}
