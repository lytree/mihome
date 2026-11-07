using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using MiHome.Json;

namespace MiHome.Spec;

/// <summary>枚举取值（value-list 中的一项）。</summary>
/// <param name="Value">取值。</param>
/// <param name="Description">描述（通常为英文）。</param>
/// <param name="DescriptionZh">中文描述（spec 中的 <c>description_zh_cn</c> / <c>comment</c>）。</param>
public sealed record MiotValue(object? Value, string Description, string? DescriptionZh = null)
{
    /// <summary>用于展示的描述，优先中文。</summary>
    public string Display => string.IsNullOrWhiteSpace(DescriptionZh) ? Description : DescriptionZh!;
}

/// <summary>数值范围（value-range）。</summary>
/// <param name="Min">最小值。</param>
/// <param name="Max">最大值。</param>
/// <param name="Step">步长。</param>
public readonly record struct MiotValueRange(double Min, double Max, double Step)
{
    /// <inheritdoc />
    public override string ToString()
        => Step == 1 ? $"[{Min}, {Max}]" : $"[{Min}, {Max}] step {Step}";
}

/// <summary>属性（property）。</summary>
public sealed class MiotProperty
{
    internal MiotProperty(JsonObject data, MiotService service)
    {
        Service = service;
        Iid = data["iid"]?.GetValue<int>() ?? 0;
        Type = data["type"]?.GetValue<string>() ?? string.Empty;
        _name = MiotSpec.ShortName(Type);
        Description = data["description"]?.GetValue<string>() ?? _name;
        FormatName = data["format"]?.GetValue<string>() ?? string.Empty;
        Format = MiotFormatParser.Parse(FormatName);
        Access = MiotFormatParser.ParseAccess((data["access"] as JsonArray)?.Select(x => x?.GetValue<string>() ?? string.Empty));

        if (data["value-range"] is JsonArray range && range.Count >= 2)
        {
            ValueRange = new MiotValueRange(
                Num(range[0]),
                Num(range[1]),
                range.Count >= 3 ? Num(range[2]) : 1);
        }

        if (data["value-list"] is JsonArray list)
        {
            var values = new List<MiotValue>(list.Count);
            foreach (var item in list)
            {
                if (item is not JsonObject obj)
                {
                    continue;
                }

                var value = JsonClr.ToClr(obj["value"]);
                var desc = obj["description"]?.GetValue<string>() ?? string.Empty;
                var zh = obj["description_zh_cn"]?.GetValue<string>() ?? obj["comment"]?.GetValue<string>();
                values.Add(new MiotValue(value, desc, zh));
            }

            ValueList = values;
        }

        Unit = data["unit"]?.GetValue<string>();
    }

    /// <summary>属性 ID。</summary>
    public int Iid { get; }

    /// <summary>属性类型 URN。</summary>
    public string Type { get; }

    private readonly string _name;

    /// <summary>属性短名，例如 <c>on</c>、<c>brightness</c>。</summary>
    public string Name => NameOverride ?? _name;

    /// <summary>重名属性去重后的名称。</summary>
    internal string? NameOverride { get; set; }

    /// <summary>属性描述（一般为中文）。</summary>
    public string Description { get; }

    /// <summary>原始 format 字符串（如 <c>uint8</c>）。</summary>
    public string FormatName { get; }

    /// <summary>数据类型。</summary>
    public MiotFormat Format { get; }

    /// <summary>访问权限。</summary>
    public MiotAccess Access { get; }

    /// <summary>数值范围，非数值类型时为 <c>null</c>。</summary>
    public MiotValueRange? ValueRange { get; }

    /// <summary>枚举取值，非枚举类型时为空集合。</summary>
    public IReadOnlyList<MiotValue> ValueList { get; } = Array.Empty<MiotValue>();

    /// <summary>单位，例如 <c>percentage</c>、<c>celsius</c>。</summary>
    public string? Unit { get; }

    /// <summary>所属服务。</summary>
    public MiotService Service { get; }

    /// <summary>是否可读。</summary>
    public bool Readable => Access.HasFlag(MiotAccess.Read);

    /// <summary>是否可写。</summary>
    public bool Writable => Access.HasFlag(MiotAccess.Write);

    /// <summary>服务名.属性名，例如 <c>light.on</c>。</summary>
    public string FullName => $"{Service.Name}.{Name}";

    /// <summary>
    /// 校验并规范化待写入的值（布尔/字符串/数字互转、范围与步长、枚举合法性）。
    /// </summary>
    /// <exception cref="ArgumentException">值非法时抛出，消息里带取值范围或可选枚举。</exception>
    public object? Validate(object? value)
    {
        object? result = Format switch
        {
            MiotFormat.Bool => CoerceBool(value),
            MiotFormat.Int or MiotFormat.UInt => CoerceInteger(value),
            MiotFormat.Float => CoerceFloat(value),
            MiotFormat.String => value as string ?? throw new ArgumentException($"无效字符串值: {value}"),
            _ => throw new ArgumentException(
                $"不支持的类型: {FormatName}, 可用类型: bool, int, uint, float, string"),
        };

        if (ValueList.Count > 0 && !ValueList.Any(v => ValueEquals(v.Value, result)))
        {
            var options = string.Join(", ", ValueList.Select(v => $"{v.Value}({v.Display})"));
            throw new ArgumentException($"无效值: {result}, 请使用其中之一: {options}");
        }

        return result;
    }

    private object CoerceBool(object? value)
    {
        switch (value)
        {
            case bool b:
                return b;
            case string s:
                if (s.Equals("true", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (s.Equals("false", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (s is "0" or "1")
                {
                    return s == "1";
                }

                throw new ArgumentException($"无效布尔值: {s}");
            case int i when i is 0 or 1:
                return i == 1;
            case long l when l is 0 or 1:
                return l == 1;
            case int i:
                throw new ArgumentException($"无效布尔值: {i}");
            case long l:
                throw new ArgumentException($"无效布尔值: {l}");
            case null:
                throw new ArgumentException("值不能为 null");
            default:
                throw new ArgumentException($"无效布尔值: {value}");
        }
    }

    private object CoerceInteger(object? value)
    {
        long result;
        try
        {
            result = value switch
            {
                null => throw new ArgumentException("值不能为 null"),
                bool b => b ? 1 : 0,
                long l => l,
                int i => i,
                string s => long.Parse(s.Trim(), CultureInfo.InvariantCulture),
                double d => (long)d,
                float f => (long)f,
                _ => Convert.ToInt64(value, CultureInfo.InvariantCulture),
            };
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or InvalidCastException)
        {
            throw new ArgumentException($"无效整数值: {value}", ex);
        }

        if (ValueRange is { } range)
        {
            if (result < range.Min || result > range.Max)
            {
                throw new ArgumentException($"{result} 超出数值范围, 应该在 [{range.Min}, {range.Max}] 之间");
            }

            if (range.Step > 0 && !IsAligned(result - range.Min, range.Step))
            {
                throw new ArgumentException($"无效的值: {result}, 应该在范围 [{range.Min}, {range.Max}] 内且步长为 {range.Step}");
            }
        }

        return result;
    }

    private object CoerceFloat(object? value)
    {
        double result;
        try
        {
            result = value switch
            {
                null => throw new ArgumentException("值不能为 null"),
                bool b => b ? 1d : 0d,
                double d => d,
                float f => f,
                long l => l,
                int i => i,
                string s => double.Parse(s.Trim(), CultureInfo.InvariantCulture),
                _ => Convert.ToDouble(value, CultureInfo.InvariantCulture),
            };
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or InvalidCastException)
        {
            throw new ArgumentException($"无效浮点值: {value}", ex);
        }

        if (ValueRange is { } range)
        {
            if (result < range.Min || result > range.Max)
            {
                throw new ArgumentException($"{result} 超出数值范围, 应该在 [{range.Min}, {range.Max}] 之间");
            }

            if (range.Step > 0 && !IsAligned(result - range.Min, range.Step))
            {
                throw new ArgumentException($"无效的值: {result}, 应该在范围 [{range.Min}, {range.Max}] 内且步长为 {range.Step}");
            }
        }

        return result;
    }

    private static bool IsAligned(double delta, double step)
    {
        var quotient = delta / step;
        return Math.Abs(quotient - Math.Round(quotient)) < 1e-6;
    }

    private static bool ValueEquals(object? left, object? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        if (IsNumber(left) && IsNumber(right))
        {
            return Math.Abs(Convert.ToDouble(left, CultureInfo.InvariantCulture)
                            - Convert.ToDouble(right, CultureInfo.InvariantCulture)) < 1e-9;
        }

        return string.Equals(left.ToString(), right.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsNumber(object value)
        => value is byte or short or int or long or float or double or decimal;

    private static double Num(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<double>(out var d) ? d : 0;

    /// <summary>生成人类可读的属性说明。</summary>
    public string Describe()
    {
        var sb = new StringBuilder();
        sb.Append($"{FullName} ({Description}): {FormatName}, rw: {(Readable ? "r" : string.Empty)}{(Writable ? "w" : string.Empty)}");

        if (ValueRange is { } range)
        {
            sb.Append($", range: {range}");
        }

        if (Unit is not null)
        {
            sb.Append($", unit: {Unit}");
        }

        foreach (var item in ValueList)
        {
            sb.AppendLine().Append($"    {item.Value} = {item.Display}");
        }

        return sb.ToString();
    }

    /// <inheritdoc />
    public override string ToString() => $"{FullName} ({Description})";
}

/// <summary>动作（action）。</summary>
public sealed class MiotAction
{
    internal MiotAction(JsonObject data, MiotService service, IReadOnlyList<MiotProperty>? serviceProperties = null)
    {
        Service = service;
        Iid = data["iid"]?.GetValue<int>() ?? 0;
        Type = data["type"]?.GetValue<string>() ?? string.Empty;
        _name = MiotSpec.ShortName(Type);
        Description = data["description"]?.GetValue<string>() ?? _name;
        In = ReadArguments(data["in"], serviceProperties);
        Out = ReadArguments(data["out"], serviceProperties);
    }

    /// <summary>动作 ID。</summary>
    public int Iid { get; }

    /// <summary>动作类型 URN。</summary>
    public string Type { get; }

    private readonly string _name;

    /// <summary>动作短名，例如 <c>toggle</c>。</summary>
    public string Name => NameOverride ?? _name;

    /// <summary>重名动作去重后的名称。</summary>
    internal string? NameOverride { get; set; }

    /// <summary>动作描述。</summary>
    public string Description { get; }

    /// <summary>入参列表。</summary>
    public IReadOnlyList<string> In { get; }

    /// <summary>出参列表。</summary>
    public IReadOnlyList<string> Out { get; }

    /// <summary>所属服务。</summary>
    public MiotService Service { get; }

    /// <summary>服务名.动作名，例如 <c>vacuum.start-clean</c>。</summary>
    public string FullName => $"{Service.Name}.{Name}";

    private static IReadOnlyList<string> ReadArguments(JsonNode? node, IReadOnlyList<MiotProperty>? serviceProperties)
    {
        if (node is not JsonArray array)
        {
            return Array.Empty<string>();
        }

        var names = new List<string>(array.Count);
        foreach (var item in array)
        {
            if (item is JsonObject obj)
            {
                if (obj["type"]?.GetValue<string>() is { Length: > 0 } type)
                {
                    names.Add(MiotSpec.ShortName(type));
                }

                continue;
            }

            // 小爱音箱等规格用「属性 iid」下标声明入参，例如 "in": [1, 2]，
            // 需要还原成该服务内对应属性的短名（text-content / silent-execution）。
            if (item is JsonValue value)
            {
                if (value.TryGetValue<int>(out var iid)
                    && serviceProperties?.FirstOrDefault(p => p.Iid == iid) is { } property)
                {
                    names.Add(property.Name);
                    continue;
                }

                if (value.TryGetValue<string>(out var text) && text.Length > 0)
                {
                    names.Add(text);
                }
            }
        }

        return names;
    }

    /// <inheritdoc />
    public override string ToString() => In.Count == 0 ? $"{FullName} ({Description})" : $"{FullName} ({Description}) <- [{string.Join(", ", In)}]";
}

/// <summary>事件（event）。</summary>
public sealed class MiotEvent
{
    internal MiotEvent(JsonObject data, MiotService service)
    {
        Service = service;
        Iid = data["iid"]?.GetValue<int>() ?? 0;
        Type = data["type"]?.GetValue<string>() ?? string.Empty;
        Name = MiotSpec.ShortName(Type);
        Description = data["description"]?.GetValue<string>() ?? Name;
    }

    /// <summary>事件 ID。</summary>
    public int Iid { get; }

    /// <summary>事件类型 URN。</summary>
    public string Type { get; }

    /// <summary>事件短名。</summary>
    public string Name { get; }

    /// <summary>事件描述。</summary>
    public string Description { get; }

    /// <summary>所属服务。</summary>
    public MiotService Service { get; }

    /// <inheritdoc />
    public override string ToString() => $"{Service.Name}.{Name} ({Description})";
}

/// <summary>服务（service）。</summary>
public sealed class MiotService
{
    internal MiotService(JsonObject data, MiotSpec spec)
    {
        Spec = spec;
        Iid = data["iid"]?.GetValue<int>() ?? 0;
        Type = data["type"]?.GetValue<string>() ?? string.Empty;
        Name = MiotSpec.ShortName(Type);
        Description = data["description"]?.GetValue<string>() ?? Name;

        var properties = new List<MiotProperty>();
        if (data["properties"] is JsonArray props)
        {
            foreach (var item in props)
            {
                if (item is JsonObject obj)
                {
                    properties.Add(new MiotProperty(obj, this));
                }
            }
        }

        var actions = new List<MiotAction>();
        if (data["actions"] is JsonArray acts)
        {
            foreach (var item in acts)
            {
                if (item is JsonObject obj)
                {
                    actions.Add(new MiotAction(obj, this, properties));
                }
            }
        }

        var events = new List<MiotEvent>();
        if (data["events"] is JsonArray evts)
        {
            foreach (var item in evts)
            {
                if (item is JsonObject obj)
                {
                    events.Add(new MiotEvent(obj, this));
                }
            }
        }

        Properties = properties;
        Actions = actions;
        Events = events;
    }

    /// <summary>服务 ID（siid）。</summary>
    public int Iid { get; }

    /// <summary>服务类型 URN。</summary>
    public string Type { get; }

    /// <summary>服务短名，例如 <c>light</c>。</summary>
    public string Name { get; }

    /// <summary>服务描述。</summary>
    public string Description { get; }

    /// <summary>属性列表。</summary>
    public IReadOnlyList<MiotProperty> Properties { get; }

    /// <summary>动作列表。</summary>
    public IReadOnlyList<MiotAction> Actions { get; }

    /// <summary>事件列表。</summary>
    public IReadOnlyList<MiotEvent> Events { get; }

    /// <summary>所属规格。</summary>
    public MiotSpec Spec { get; }

    /// <summary>按名称（短名、全名或描述）查找属性，支持下划线写法（<c>color_temperature</c>）。</summary>
    public MiotProperty? GetProperty(string name)
    {
        var alias = name.Replace('_', '-');
        return Properties.FirstOrDefault(p =>
            string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.Name, alias, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.FullName, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.FullName, alias, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.Description, name, StringComparison.Ordinal));
    }

    /// <summary>按名称查找动作，支持下划线写法。</summary>
    public MiotAction? GetAction(string name)
    {
        var alias = name.Replace('_', '-');
        return Actions.FirstOrDefault(a =>
            string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.Name, alias, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.FullName, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.FullName, alias, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.Description, name, StringComparison.Ordinal));
    }

    /// <inheritdoc />
    public override string ToString() => $"[{Iid}] {Name} ({Description})";
}

/// <summary>
/// 一份 MIoT-Spec 规格（对应 <c>miot-spec.org/miot-spec-v2/instance</c> 的响应）。
/// </summary>
public sealed class MiotSpec
{
    private readonly Dictionary<int, MiotService> _bySiid = new();
    private readonly List<MiotProperty> _properties = new();
    private readonly List<MiotAction> _actions = new();

    private MiotSpec(JsonObject data)
    {
        Type = data["type"]?.GetValue<string>() ?? string.Empty;
        Description = data["description"]?.GetValue<string>() ?? string.Empty;

        var services = new List<MiotService>();
        if (data["services"] is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is JsonObject obj)
                {
                    var service = new MiotService(obj, this);
                    services.Add(service);
                    _bySiid[service.Iid] = service;
                    _properties.AddRange(service.Properties);
                    _actions.AddRange(service.Actions);
                }
            }
        }

        Services = services;

        Deduplicate(_properties, p => p.Name, (p, name) => p.NameOverride = name);
        Deduplicate(_actions, a => a.Name, (a, name) => a.NameOverride = name);

        var propsByName = new Dictionary<string, MiotProperty>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in _properties)
        {
            propsByName.TryAdd(property.Name, property);
            propsByName.TryAdd(property.Name.Replace('-', '_'), property);
        }

        PropertiesByName = propsByName;

        var actionsByName = new Dictionary<string, MiotAction>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in _actions)
        {
            actionsByName.TryAdd(action.Name, action);
            actionsByName.TryAdd(action.Name.Replace('-', '_'), action);
        }

        ActionsByName = actionsByName;
    }

    /// <summary>设备规格 URN。</summary>
    public string Type { get; }

    /// <summary>规格描述（一般为产品名）。</summary>
    public string Description { get; }

    /// <summary>服务列表。</summary>
    public IReadOnlyList<MiotService> Services { get; }

    /// <summary>所有属性（已按重名规则去重）。</summary>
    public IReadOnlyList<MiotProperty> Properties => _properties;

    /// <summary>所有动作（已按重名规则去重）。</summary>
    public IReadOnlyList<MiotAction> Actions => _actions;

    /// <summary>按属性名（短名，支持下划线写法）索引。</summary>
    public IReadOnlyDictionary<string, MiotProperty> PropertiesByName { get; }

    /// <summary>按动作名索引。</summary>
    public IReadOnlyDictionary<string, MiotAction> ActionsByName { get; }

    /// <summary>设备信息服务（通常包含固件版本等）。</summary>
    public MiotService? DeviceInformation
        => Services.FirstOrDefault(s => s.Name == "device-information");

    /// <summary>解析 <c>miot-spec-v2/instance</c> 响应。</summary>
    public static MiotSpec Parse(string json)
    {
        var node = JsonNode.Parse(json) as JsonObject
            ?? throw new MiotSpecException("规格内容不是 JSON 对象");
        return Parse(node);
    }

    public static MiotSpec Parse(JsonNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is not JsonObject obj)
        {
            throw new MiotSpecException(string.Empty, "规格内容不是 JSON 对象");
        }

        return new MiotSpec(obj);
    }

    /// <summary>从 URN 中取出短名（第 4 段），例如 <c>urn:miot-spec-v2:property:on:00000006:xxx:1</c> → <c>on</c>。</summary>
    public static string ShortName(string? urn)
    {
        if (string.IsNullOrEmpty(urn))
        {
            return string.Empty;
        }

        var parts = urn.Split(':');
        return parts.Length > 3 ? parts[3] : urn;
    }

    /// <summary>按 siid 查找服务。</summary>
    public MiotService? GetService(int siid) => _bySiid.TryGetValue(siid, out var service) ? service : null;

    /// <summary>按名称查找服务（支持短名、描述）。</summary>
    public MiotService? GetService(string name)
        => Services.FirstOrDefault(s =>
            string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.Description, name, StringComparison.Ordinal));

    /// <summary>按 siid + piid 查找属性。</summary>
    public MiotProperty? GetProperty(int siid, int piid)
        => GetService(siid)?.Properties.FirstOrDefault(p => p.Iid == piid);

    /// <summary>按属性名查找属性（跨服务，支持 <c>light.on</c> 与 <c>on</c>）。</summary>
    public MiotProperty? GetProperty(string name)
    {
        if (PropertiesByName.TryGetValue(name, out var property))
        {
            return property;
        }

        var dot = name.IndexOf('.', StringComparison.Ordinal);
        if (dot > 0 && dot < name.Length - 1)
        {
            var service = GetService(name[..dot]);
            var found = service?.GetProperty(name[(dot + 1)..]);
            if (found is not null)
            {
                return found;
            }
        }

        return _properties.FirstOrDefault(p => string.Equals(p.Description, name, StringComparison.Ordinal));
    }

    /// <summary>按 siid + aiid 查找动作。</summary>
    public MiotAction? GetAction(int siid, int aiid)
        => GetService(siid)?.Actions.FirstOrDefault(a => a.Iid == aiid);

    /// <summary>按动作名查找动作。</summary>
    public MiotAction? GetAction(string name)
    {
        if (ActionsByName.TryGetValue(name, out var action))
        {
            return action;
        }

        var dot = name.IndexOf('.', StringComparison.Ordinal);
        if (dot > 0 && dot < name.Length - 1)
        {
            return GetService(name[..dot])?.GetAction(name[(dot + 1)..]);
        }

        return _actions.FirstOrDefault(a => string.Equals(a.Description, name, StringComparison.Ordinal));
    }

    private static void Deduplicate<T>(List<T> items, Func<T, string> nameOf, Action<T, string> rename)
    {
        var counts = items.GroupBy(nameOf, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (var item in items.Where(i => counts[nameOf(i)] > 1))
        {
            rename(item, $"{nameOf(item)}-{SiidOf(item)}");
        }

        counts = items.GroupBy(nameOf, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (var item in items.Where(i => counts[nameOf(i)] > 1))
        {
            rename(item, $"{nameOf(item)}-{IidOf(item)}");
        }

        static int SiidOf(T item) => item switch
        {
            MiotProperty p => p.Service.Iid,
            MiotAction a => a.Service.Iid,
            _ => 0,
        };

        static int IidOf(T item) => item switch
        {
            MiotProperty p => p.Iid,
            MiotAction a => a.Iid,
            _ => 0,
        };
    }

    /// <inheritdoc />
    public override string ToString() => $"{Description} ({Type}), {Services.Count} services, {_properties.Count} properties, {_actions.Count} actions";
}
