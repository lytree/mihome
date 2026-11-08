using System.Text;
using MiHome.Channels;
using MiHome.Cloud;
using MiHome.Cloud.Models;
using MiHome.Spec;

namespace MiHome.Devices;

/// <summary>
/// 面向单个设备的门面：按属性名读写、执行动作、打印概览。
/// 自动解析设备、加载 MIoT-Spec，并按属性名读写、按动作名执行。
/// </summary>
public sealed class MijiaDevice
{
    private readonly MijiaApiClient _api;
    private readonly Dictionary<string, MiotProperty> _properties;

    private MijiaDevice(MijiaApiClient api, DeviceInfo info, MiotSpec spec, TimeSpan sleepBetweenRequests)
    {
        _api = api;
        Info = info;
        Spec = spec;
        SleepBetweenRequests = sleepBetweenRequests;

        Did = info.Did ?? string.Empty;
        Model = info.Model ?? string.Empty;
        SpecType = info.EffectiveSpecType ?? spec.Type;
        Name = info.Name ?? spec.Description;

        _properties = new Dictionary<string, MiotProperty>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in spec.Properties)
        {
            _properties.TryAdd(property.Name, property);
            _properties.TryAdd(property.Name.Replace('-', '_'), property);
        }

        Actions = spec.Actions.ToDictionary(a => a.Name, a => a, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>设备 did。</summary>
    public string Did { get; }

    /// <summary>
    /// 请求实际发往的 did：多键面板的虚拟子设备（<c>&lt;父did&gt;.sN</c>）一律发父设备。
    /// </summary>
    /// <remarks>云端对子 did 的请求要拖到约 6 秒才返回 -704083036，父 did 只要几十毫秒。</remarks>
    public string TargetDid => MultiGangDevice.TargetOf(Did);

    /// <summary>设备名称。</summary>
    public string Name { get; }

    /// <summary>设备型号，例如 <c>yeelink.light.lamp4</c>。</summary>
    public string Model { get; }

    /// <summary>规格 URN。</summary>
    public string SpecType { get; }

    /// <summary>设备原始信息（含 <c>home_id</c>、<c>isOnline</c> 等）。</summary>
    public DeviceInfo Info { get; }

    /// <summary>MIoT-Spec 规格。</summary>
    public MiotSpec Spec { get; }

    /// <summary>可读写属性（按名索引，支持把 <c>-</c> 写成 <c>_</c>）。</summary>
    public IReadOnlyDictionary<string, MiotProperty> Properties => _properties;

    /// <summary>可执行动作（按名索引）。</summary>
    public IReadOnlyDictionary<string, MiotAction> Actions { get; }

    /// <summary>每次读写后的间隔（默认 0.5s，用于规避云端限流）。</summary>
    public TimeSpan SleepBetweenRequests { get; set; }

    /// <summary>通道路由器；为 <c>null</c> 时所有读写都走米家云 HTTP。</summary>
    public MiChannelRouter? Router { get; set; }

    /// <summary>该设备的推送事件流（没有支持推送的通道时为 <c>null</c>）。</summary>
    public IObservable<DeviceEvent>? Events => Router?.Events(Did);

    /// <summary>绑定通道路由器（链式调用）。</summary>
    public MijiaDevice WithRouter(MiChannelRouter router)
    {
        Router = router ?? throw new ArgumentNullException(nameof(router));
        return this;
    }

    /// <summary>
    /// 订阅该设备的推送事件并返回事件流；没有可用事件源时返回 <c>null</c>。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="Events"/> 的区别：本方法会真正发起订阅（例如连上云 MQTT、下发 SUBSCRIBE），
    /// 幂等，重复调用不会重复订阅。
    /// </remarks>
    public async Task<IObservable<DeviceEvent>?> EnableEventsAsync(CancellationToken cancellationToken = default)
    {
        if (Router is null)
        {
            return null;
        }

        return await Router.EventsAsync(Did, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 解析设备并加载规格。
    /// </summary>
    /// <param name="api">已登录的云客户端。</param>
    /// <param name="did">设备 did，与 <paramref name="name"/> 二选一。</param>
    /// <param name="name">设备名称，与 <paramref name="did"/> 二选一。</param>
    /// <param name="specClient">规格客户端，可为 <c>null</c>。</param>
    /// <param name="sleepBetweenRequests">读写间隔，默认 500ms。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static async Task<MijiaDevice> CreateAsync(
        MijiaApiClient api,
        string? did = null,
        string? name = null,
        MiotSpecClient? specClient = null,
        TimeSpan? sleepBetweenRequests = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(api);

        if (did is null && name is null)
        {
            throw new ArgumentException("必须提供 did 或 name 参数之一", nameof(did));
        }

        var devices = await api.GetDevicesListAsync(null, cancellationToken).ConfigureAwait(false);

        List<DeviceInfo> matches;
        if (did is not null)
        {
            matches = devices.Where(d => string.Equals(d.Did, did, StringComparison.Ordinal)).ToList();
            if (matches.Count == 0)
            {
                throw new DeviceNotFoundException(did);
            }

            if (matches.Count > 1)
            {
                throw new MultipleDevicesFoundException($"找到多台 did 为 '{did}' 的设备，请提交 issue 反馈");
            }
        }
        else
        {
            matches = devices.Where(d => string.Equals(d.Name, name, StringComparison.Ordinal)).ToList();
            if (matches.Count == 0)
            {
                throw new DeviceNotFoundException(name!);
            }

            if (matches.Count > 1)
            {
                throw new MultipleDevicesFoundException(
                    $"找到多台名称均为 '{name}' 的设备，请改用 did 指定，或在米家 App 中重命名以区分");
            }
        }

        var info = matches[0];
        var client = specClient ?? new MiotSpecClient();
        var spec = await client.GetAsync(info, cancellationToken).ConfigureAwait(false);

        return new MijiaDevice(api, info, spec, sleepBetweenRequests ?? TimeSpan.FromMilliseconds(500));
    }

    /// <summary>用已有设备信息与规格直接构造（便于离线测试与复用）。</summary>
    public static MijiaDevice From(MijiaApiClient api, DeviceInfo info, MiotSpec spec, TimeSpan? sleepBetweenRequests = null)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(spec);
        return new MijiaDevice(api, info, spec, sleepBetweenRequests ?? TimeSpan.FromMilliseconds(500));
    }

    /// <summary>读取属性。</summary>
    /// <param name="propertyName">属性名（如 <c>on</c>、<c>brightness</c>，也支持 <c>light.on</c>）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task<object?> GetAsync(string propertyName, CancellationToken cancellationToken = default)
    {
        var property = ResolveProperty(propertyName);
        if (!property.Readable)
        {
            throw new InvalidOperationException($"属性 {propertyName} 不可读取");
        }

        object? value;
        if (Router is { } router)
        {
            var results = await router
                .GetPropertiesAsync(new[] { new PropertyRequest(TargetDid, property.Service.Iid, property.Iid) }, cancellationToken)
                .ConfigureAwait(false);

            var result = results.FirstOrDefault(r => r.Siid == property.Service.Iid && r.Piid == property.Iid)
                         ?? results.FirstOrDefault()
                         ?? throw new DeviceGetException(Name, propertyName, -1);

            if (result.Code != 0)
            {
                throw new DeviceGetException(Name, propertyName, result.Code);
            }

            value = result.Value;
        }
        else
        {
            var result = await _api.GetPropertyAsync(TargetDid, property.Service.Iid, property.Iid, cancellationToken).ConfigureAwait(false);
            if (result.Code != 0)
            {
                throw new DeviceGetException(Name, propertyName, result.Code);
            }

            value = result.Value;
        }

        await DelayAsync(cancellationToken).ConfigureAwait(false);
        return value;
    }

    /// <summary>批量读取属性（一次请求）。</summary>
    public async Task<Dictionary<string, object?>> GetAllAsync(IEnumerable<string> propertyNames, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(propertyNames);

        var properties = propertyNames.Select(ResolveProperty).ToList();
        foreach (var property in properties.Where(p => !p.Readable))
        {
            throw new InvalidOperationException($"属性 {property.Name} 不可读取");
        }

        var requests = properties.Select(p => new PropertyRequest(TargetDid, p.Service.Iid, p.Iid)).ToList();
        var results = Router is { } router
            ? await router.GetPropertiesAsync(requests, cancellationToken).ConfigureAwait(false)
            : await _api.GetPropertiesAsync(requests, cancellationToken).ConfigureAwait(false);

        var map = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in properties)
        {
            var result = results.FirstOrDefault(r => r.Siid == property.Service.Iid && r.Piid == property.Iid);
            if (result is null)
            {
                continue;
            }

            if (result.Code != 0)
            {
                throw new DeviceGetException(Name, property.Name, result.Code);
            }

            map[property.Name] = result.Value;
        }

        return map;
    }

    /// <summary>写入属性（写入前按规格校验类型、范围与枚举）。</summary>
    /// <returns>云端返回结果；<see cref="ActionResult.Code"/> 为 1 时表示网关已接收但无法确认执行结果。</returns>
    public async Task<ActionResult> SetAsync(string propertyName, object? value, CancellationToken cancellationToken = default)
    {
        var property = ResolveProperty(propertyName);
        if (!property.Writable)
        {
            throw new InvalidOperationException($"属性 {propertyName} 不可写入");
        }

        var validated = property.Validate(value);

        ActionResult result;
        if (Router is { } router)
        {
            var results = await router
                .SetPropertiesAsync(new[] { new PropertyWrite(TargetDid, property.Service.Iid, property.Iid, validated) }, cancellationToken)
                .ConfigureAwait(false);

            result = results.FirstOrDefault(r => r.Siid == property.Service.Iid && r.Piid == property.Iid)
                     ?? results.FirstOrDefault()
                     ?? new ActionResult { Did = Did, Siid = property.Service.Iid, Piid = property.Iid, Code = -1 };
        }
        else
        {
            result = await _api.SetPropertyAsync(TargetDid, property.Service.Iid, property.Iid, validated, cancellationToken)
                .ConfigureAwait(false);
        }

        if (result.Code is not (0 or 1))
        {
            throw new DeviceSetException(Name, propertyName, result.Code);
        }

        await DelayAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>执行动作。</summary>
    public Task<ActionResult> RunActionAsync(
        string actionName,
        IReadOnlyList<object?>? arguments = null,
        CancellationToken cancellationToken = default)
    {
        if (!Actions.TryGetValue(actionName, out var action))
        {
            var dot = actionName.IndexOf('.', StringComparison.Ordinal);
            if (dot > 0 && Spec.GetAction(actionName) is { } full)
            {
                action = full;
            }
            else
            {
                throw new ArgumentException(
                    $"不支持的动作: {actionName}, 可用动作: {string.Join(", ", Actions.Keys)}", nameof(actionName));
            }
        }

        return RunActionAsync(action, arguments, cancellationToken);
    }

    /// <summary>执行动作（已知动作对象时直接按 siid/aiid 下发，不受重名改名影响）。</summary>
    public async Task<ActionResult> RunActionAsync(
        MiotAction action,
        IReadOnlyList<object?>? arguments = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        var result = Router is { } router
            ? await router.RunActionAsync(TargetDid, action.Service.Iid, action.Iid, arguments, cancellationToken).ConfigureAwait(false)
            : await _api.RunActionAsync(TargetDid, action.Service.Iid, action.Iid, arguments, cancellationToken).ConfigureAwait(false);

        if (result.Code is not (0 or 1))
        {
            throw new DeviceActionException(Name, action.FullName, result.Code);
        }

        await DelayAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>让小爱音箱执行自然语言指令（<c>intelligent-speaker.execute-text-directive</c>）。</summary>
    /// <param name="prompt">自然语言指令，例如「打开卧室台灯」。</param>
    /// <param name="quiet">是否静默执行（不语音播报）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public Task<ActionResult> RunSpeakerDirectiveAsync(
        string prompt,
        bool quiet = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);

        var action = XiaoiSpeaker.FindAction(Spec, XiaoiSpeaker.DirectiveAction)
                     ?? throw new MiHomeException(
                         XiaoiSpeaker.MissingActionMessage(Name, Spec, XiaoiSpeaker.DirectiveAction));

        return RunActionAsync(
            action,
            XiaoiSpeaker.BuildDirectiveArguments(action, prompt, quiet),
            cancellationToken);
    }

    /// <summary>让小爱音箱朗读一段文本（<c>intelligent-speaker.play-text</c>）。</summary>
    /// <param name="text">要朗读的文本。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public Task<ActionResult> RunSpeakerPlayTextAsync(
        string text,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        var action = XiaoiSpeaker.FindAction(Spec, XiaoiSpeaker.PlayTextAction)
                     ?? throw new MiHomeException(
                         XiaoiSpeaker.MissingActionMessage(Name, Spec, XiaoiSpeaker.PlayTextAction));

        return RunActionAsync(
            action,
            XiaoiSpeaker.BuildPlayTextArguments(action, text),
            cancellationToken);
    }

    /// <summary>执行属性对应的服务动作（用于 <c>toggle</c> 等无参数动作）。</summary>
    public Task<ActionResult> RunActionAsync(string actionName, CancellationToken cancellationToken)
        => RunActionAsync(actionName, null, cancellationToken);

    private MiotProperty ResolveProperty(string name)
    {
        if (_properties.TryGetValue(name, out var property))
        {
            return property;
        }

        if (Spec.GetProperty(name) is { } found)
        {
            return found;
        }

        throw new ArgumentException(
            $"不支持的属性: {name}, 可用属性: {string.Join(", ", _properties.Keys.Distinct(StringComparer.OrdinalIgnoreCase))}",
            nameof(name));
    }

    private async Task DelayAsync(CancellationToken cancellationToken)
    {
        if (SleepBetweenRequests > TimeSpan.Zero)
        {
            await Task.Delay(SleepBetweenRequests, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>输出设备信息、属性与动作列表。</summary>
    public string Describe()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{Name} ({Model} {SpecType})");
        sb.AppendLine("Properties:");

        var props = _properties
            .Where(kv => !kv.Key.Contains('_'))
            .Select(kv => kv.Value)
            .Distinct()
            .ToList();

        if (props.Count == 0)
        {
            sb.AppendLine("No properties available");
        }
        else
        {
            foreach (var property in props)
            {
                sb.AppendLine($"  {property.FullName} ({property.Description})");
                sb.AppendLine($"    valuetype: {property.FormatName}, rw: {(property.Readable ? "r" : string.Empty)}{(property.Writable ? "w" : string.Empty)}" +
                              (property.ValueRange is { } range ? $", range: {range}" : string.Empty));
                foreach (var item in property.ValueList)
                {
                    sb.AppendLine($"    {item.Value} = {item.Display}");
                }
            }
        }

        sb.AppendLine("Actions:");
        if (Actions.Count == 0)
        {
            sb.AppendLine("No actions available");
        }
        else
        {
            foreach (var action in Actions.Values.Distinct())
            {
                sb.AppendLine($"  {action.FullName} ({action.Description})");
            }
        }

        return sb.ToString().TrimEnd();
    }

    /// <inheritdoc />
    public override string ToString() => Describe();
}
