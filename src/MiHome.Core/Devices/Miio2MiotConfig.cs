using System.Text.Json;
using MiHome.Json;

namespace MiHome.Devices;

/// <summary>一条 miIO 命令（<c>miio_commands</c> 里的一项）。</summary>
public sealed class MiioCommandSpec
{
    public required string Method { get; init; }

    public IReadOnlyList<object?> Params { get; init; } = Array.Empty<object?>();

    /// <summary>取值键名；<c>*</c> 表示直接复用 <see cref="Params"/>。</summary>
    public IReadOnlyList<string>? Values { get; init; }

    public string? Template { get; init; }

    public bool IgnoreError { get; init; }

    /// <summary>发送前的等待秒数（配置项 <c>delay</c>）。</summary>
    public double Delay { get; init; }
}

/// <summary>单个 miIO 属性/动作与 MIoT-Spec 的映射项。</summary>
public sealed class MiioPropSpec
{
    /// <summary>miIO 属性名，例如 <c>power</c>；动作为空。</summary>
    public string? Prop { get; init; }

    /// <summary>写值用的 miIO 方法名；<c>setter=true</c> 时由 <see cref="SetterFromProp"/> 表达。</summary>
    public string? Setter { get; init; }

    /// <summary>配置写成 <c>'setter': true</c> 时，方法名为 <c>set_{prop}</c>。</summary>
    public bool SetterFromProp { get; init; }

    /// <summary>读写转换器名（目前只用到 <c>onoff</c> 与 <c>rgb</c>）。</summary>
    public string? Format { get; init; }

    /// <summary>读值时使用的模板。</summary>
    public string? Template { get; init; }

    /// <summary>写值时使用的模板。</summary>
    public string? SetTemplate { get; init; }

    /// <summary>取值翻译表（miIO 值 → MIoT 值，或反向）。</summary>
    public IReadOnlyDictionary<string, object?> Dict { get; init; } = new Dictionary<string, object?>();

    /// <summary><see cref="Dict"/> 未命中时的默认值。</summary>
    public object? Default { get; init; }

    /// <summary>读值时乘以的倍率。</summary>
    public double? ValueRatio { get; init; }

    /// <summary><c>set_callback_via_param_index(n)</c> 的下标；非该回调时为 <c>null</c>。</summary>
    public int? CallbackParamIndex { get; init; }
}

/// <summary>一个 miIO 型号的适配规则（<c>MIIO_TO_MIOT_SPECS</c> 里的一项）。</summary>
public sealed class Miio2MiotConfig
{
    internal Miio2MiotConfig(
        string model,
        bool withoutProps,
        bool ignoreResult,
        int? chunkProperties,
        IReadOnlyList<string> miioProps,
        IReadOnlyList<MiioCommandSpec> commands,
        string? miioTemplate,
        IReadOnlyList<string> entityAttrs,
        IReadOnlyDictionary<string, string> entityAttrMap,
        IReadOnlyDictionary<string, MiioPropSpec> specs,
        string? extendModel)
    {
        Model = model;
        WithoutProps = withoutProps;
        IgnoreResult = ignoreResult;
        ChunkProperties = chunkProperties;
        MiioProps = miioProps;
        Commands = commands;
        MiioTemplate = miioTemplate;
        EntityAttrs = entityAttrs;
        EntityAttrMap = entityAttrMap;
        Specs = specs;
        ExtendModel = extendModel;
    }

    public string Model { get; }

    public string? ExtendModel { get; }

    public bool WithoutProps { get; }

    public bool IgnoreResult { get; }

    public int? ChunkProperties { get; }

    public IReadOnlyList<string> MiioProps { get; }

    public IReadOnlyList<MiioCommandSpec> Commands { get; }

    public string? MiioTemplate { get; }

    /// <summary><c>entity_attrs</c> 的键（列表形式）。</summary>
    public IReadOnlyList<string> EntityAttrs { get; }

    /// <summary><c>entity_attrs</c> 的键值映射（字典形式，键 → miIO 属性名）。</summary>
    public IReadOnlyDictionary<string, string> EntityAttrMap { get; }

    /// <summary>"prop.2.1" / "action.2.6" → 映射项。</summary>
    public IReadOnlyDictionary<string, MiioPropSpec> Specs { get; }
}

/// <summary>读取 <c>MIIO_TO_MIOT_SPECS</c> 并处理 <c>extend_model</c> 继承。</summary>
public static class Miio2MiotRegistry
{
    private static readonly Lazy<IReadOnlyDictionary<string, JsonElement>> Raw = new(LoadRaw);

    public static IReadOnlyCollection<string> Models => Raw.Value.Keys.ToList();

    /// <summary>按型号取配置；<c>null</c> 表示该型号没有适配规则。</summary>
    public static Miio2MiotConfig? Get(string model) => Resolve(model, new HashSet<string>(StringComparer.Ordinal));

    private static Miio2MiotConfig? Resolve(string model, HashSet<string> seen)
    {
        if (!seen.Add(model))
        {
            return null;
        }

        if (!Raw.Value.TryGetValue(model, out var element))
        {
            return null;
        }

        // 别名："090615.switch.switch01" -> "090615.switch.xswitch01"
        if (element.ValueKind == JsonValueKind.String)
        {
            return Resolve(element.GetString()!, seen);
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var config = Parse(model, element);

        // 父配置作为基底，子配置覆盖；唯一的例外是 miio_specs 会做浅合并
        if (!string.IsNullOrEmpty(config.ExtendModel))
        {
            var parent = Resolve(config.ExtendModel, seen);
            if (parent is not null)
            {
                var specs = new Dictionary<string, MiioPropSpec>(parent.Specs, StringComparer.Ordinal);
                foreach (var (key, value) in config.Specs)
                {
                    specs[key] = value;
                }

                config = Merge(parent, config, specs);
            }
        }

        return config;
    }

    private static Miio2MiotConfig Merge(
        Miio2MiotConfig parent,
        Miio2MiotConfig child,
        IReadOnlyDictionary<string, MiioPropSpec> specs)
    {
        // 逐字段取子配置里"显式出现过"的值，其余继承父配置
        var element = Raw.Value[child.Model];
        bool Has(string key) => element.TryGetProperty(key, out _);

        return new Miio2MiotConfig(
            child.Model,
            Has("without_props") ? child.WithoutProps : parent.WithoutProps,
            Has("ignore_result") ? child.IgnoreResult : parent.IgnoreResult,
            Has("chunk_properties") ? child.ChunkProperties : parent.ChunkProperties,
            child.MiioProps.Count > 0 ? child.MiioProps : parent.MiioProps,
            child.Commands.Count > 0 ? child.Commands : parent.Commands,
            Has("miio_template") ? child.MiioTemplate : parent.MiioTemplate,
            child.EntityAttrs.Count > 0 ? child.EntityAttrs : parent.EntityAttrs,
            child.EntityAttrMap.Count > 0 ? child.EntityAttrMap : parent.EntityAttrMap,
            specs,
            child.ExtendModel);
    }

    private static Miio2MiotConfig Parse(string model, JsonElement element)
    {
        var specs = new Dictionary<string, MiioPropSpec>(StringComparer.Ordinal);
        if (element.TryGetProperty("miio_specs", out var specsElement)
            && specsElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in specsElement.EnumerateObject())
            {
                specs[property.Name] = ParseSpec(property.Value);
            }
        }

        var commands = new List<MiioCommandSpec>();
        if (element.TryGetProperty("miio_commands", out var commandsElement)
            && commandsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in commandsElement.EnumerateArray())
            {
                commands.Add(ParseCommand(item));
            }
        }

        var miioProps = new List<string>();
        if (element.TryGetProperty("miio_props", out var propsElement)
            && propsElement.ValueKind == JsonValueKind.Array)
        {
            miioProps.AddRange(propsElement.EnumerateArray()
                .Select(x => x.GetString())
                .Where(x => !string.IsNullOrEmpty(x))
                .Select(x => x!));
        }

        var entityAttrs = new List<string>();
        var entityAttrMap = new Dictionary<string, string>(StringComparer.Ordinal);
        if (element.TryGetProperty("entity_attrs", out var attrsElement))
        {
            if (attrsElement.ValueKind == JsonValueKind.Array)
            {
                entityAttrs.AddRange(attrsElement.EnumerateArray().Select(x => x.GetString() ?? string.Empty)
                    .Where(x => x.Length > 0));
            }
            else if (attrsElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in attrsElement.EnumerateObject())
                {
                    entityAttrMap[property.Name] = property.Value.GetString() ?? property.Name;
                }
            }
        }

        int? chunk = null;
        if (element.TryGetProperty("chunk_properties", out var chunkElement))
        {
            chunk = chunkElement.ValueKind == JsonValueKind.Number
                ? chunkElement.GetInt32()
                : int.TryParse(chunkElement.ToString(), out var parsed) ? parsed : null;
        }

        return new Miio2MiotConfig(
            model,
            Flag(element, "without_props"),
            Flag(element, "ignore_result"),
            chunk,
            miioProps,
            commands,
            element.TryGetProperty("miio_template", out var tpl) ? tpl.GetString() : null,
            entityAttrs,
            entityAttrMap,
            specs,
            element.TryGetProperty("extend_model", out var ext) ? ext.GetString() : null);
    }

    private static bool Flag(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.String => bool.TryParse(value.GetString(), out var parsed) && parsed,
            _ => false,
        };
    }

    private static MiioCommandSpec ParseCommand(JsonElement element)
    {
        var parameters = new List<object?>();
        if (element.TryGetProperty("params", out var paramsElement)
            && paramsElement.ValueKind == JsonValueKind.Array)
        {
            parameters.AddRange(paramsElement.EnumerateArray().Select(x => JsonClr.ToClr(x)));
        }

        List<string>? values = null;
        if (element.TryGetProperty("values", out var valuesElement))
        {
            if (valuesElement.ValueKind == JsonValueKind.Array)
            {
                values = valuesElement.EnumerateArray().Select(x => x.GetString() ?? string.Empty).ToList();
            }
            else if (valuesElement.ValueKind == JsonValueKind.True)
            {
                values = parameters.Select(x => x?.ToString() ?? string.Empty).ToList();
            }
        }

        return new MiioCommandSpec
        {
            Method = element.GetProperty("method").GetString() ?? string.Empty,
            Params = parameters,
            Values = values,
            Template = element.TryGetProperty("template", out var tpl) ? tpl.GetString() : null,
            IgnoreError = Flag(element, "ignore_error"),
            Delay = element.TryGetProperty("delay", out var delay) && delay.ValueKind == JsonValueKind.Number
                ? delay.GetDouble()
                : 0,
        };
    }

    private static MiioPropSpec ParseSpec(JsonElement element)
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (element.TryGetProperty("dict", out var dictElement) && dictElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in dictElement.EnumerateObject())
            {
                dict[property.Name] = JsonClr.ToClr(property.Value);
            }
        }

        var setter = element.TryGetProperty("setter", out var setterElement)
            ? setterElement
            : default;

        return new MiioPropSpec
        {
            Prop = element.TryGetProperty("prop", out var prop) ? prop.GetString() : null,
            SetterFromProp = setter.ValueKind == JsonValueKind.True,
            Setter = setter.ValueKind == JsonValueKind.String ? setter.GetString() : null,
            Format = element.TryGetProperty("format", out var format) ? format.GetString() : null,
            Template = element.TryGetProperty("template", out var tpl) ? tpl.GetString() : null,
            SetTemplate = element.TryGetProperty("set_template", out var setTpl) ? setTpl.GetString() : null,
            Dict = dict,
            Default = element.TryGetProperty("default", out var def) ? JsonClr.ToClr(def) : null,
            ValueRatio = element.TryGetProperty("value_ratio", out var ratio) && ratio.ValueKind == JsonValueKind.Number
                ? ratio.GetDouble()
                : null,
            CallbackParamIndex = ParseCallback(element),
        };
    }

    private static int? ParseCallback(JsonElement element)
    {
        if (!element.TryGetProperty("set_callback", out var callback)
            || callback.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (callback.TryGetProperty("__callback__", out var name)
            && name.GetString() == "set_callback_via_param_index"
            && callback.TryGetProperty("__args__", out var args)
            && args.ValueKind == JsonValueKind.Array
            && args.GetArrayLength() > 0)
        {
            return args[0].GetInt32();
        }

        return 0;
    }

    private static IReadOnlyDictionary<string, JsonElement> LoadRaw()
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in MiHomeData.Miio2MiotSpecs.EnumerateObject())
        {
            result[property.Name] = property.Value;
        }

        return result;
    }
}
