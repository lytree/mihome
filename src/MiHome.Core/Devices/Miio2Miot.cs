using System.Globalization;
using System.Text.Json.Nodes;
using MiHome.Json;
using MiHome.Local;
using MiHome.Spec;
using MiHome.Templating;

namespace MiHome.Devices;

/// <summary>miIO 传输抽象：给 miio2miot 适配层喂原始 miIO 命令。</summary>
public interface IMiioTransport
{
    /// <summary>批量读取 miIO 属性（对应 <c>get_prop</c>）。</summary>
    Task<IReadOnlyList<object?>> GetMiioPropsAsync(
        IReadOnlyList<string> properties,
        int? maxProperties = null,
        CancellationToken cancellationToken = default);

    /// <summary>发送任意 miIO 命令并返回 <c>result</c>（失败返回 <c>null</c>）。</summary>
    Task<object?> SendMiioCommandAsync(
        string method,
        IReadOnlyList<object?> parameters,
        CancellationToken cancellationToken = default);
}

/// <summary>MIoT 属性的唯一键，例如 <c>prop.2.1</c> / <c>action.2.6</c>。</summary>
public static class MiioPropKey
{
    public static string ForProperty(int siid, int piid) => $"prop.{siid}.{piid}";

    public static string ForAction(int siid, int aiid) => $"action.{siid}.{aiid}";

    public static bool TryParse(string key, out bool isAction, out int siid, out int iid)
    {
        isAction = false;
        siid = 0;
        iid = 0;

        var parts = key.Split('.');
        if (parts.Length != 3)
        {
            return false;
        }

        isAction = parts[0] switch
        {
            "prop" => false,
            "action" => true,
            _ => false,
        };

        return parts[0] is "prop" or "action"
            && int.TryParse(parts[1], out siid)
            && int.TryParse(parts[2], out iid);
    }
}

/// <summary>一个 MIoT 属性的读取结果。</summary>
/// <param name="Key">属性唯一键，例如 <c>prop.2.1</c>。</param>
/// <param name="Siid">服务 ID。</param>
/// <param name="Piid">属性 ID。</param>
/// <param name="Value">转换后的值。</param>
public sealed record MiioMiotProperty(string Key, int Siid, int Piid, object? Value)
{
    /// <summary>错误码，成功恒为 0。</summary>
    public int Code => 0;

    /// <summary>序列化成 miot 风格的 <c>{siid, piid, code, value}</c>。</summary>
    public JsonObject ToJsonObject() => new()
    {
        ["siid"] = Siid,
        ["piid"] = Piid,
        ["code"] = Code,
        ["value"] = JsonClr.FromClr(Value),
    };
}

/// <summary>属性/动作的写入结果。</summary>
/// <param name="Code">0 表示成功。</param>
/// <param name="Siid">服务 ID。</param>
/// <param name="Piid">属性 ID（动作时为 <c>null</c>）。</param>
/// <param name="Aiid">动作 ID（属性时为 <c>null</c>）。</param>
/// <param name="Result">设备原始返回。</param>
public sealed record MiioActionResult(int Code, int Siid, int? Piid, int? Aiid, object? Result)
{
    public bool Ok => Code == 0;
}

/// <summary>
/// 老 miIO 型号 → MIoT-Spec 的适配层：读写规则、命令拼装与模板求值。
/// 负责把 <c>MIIO_TO_MIOT_SPECS</c> 里的规则解释成实际的属性读写。
/// </summary>
public sealed class Miio2Miot
{
    private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);

    public Miio2Miot(Miio2MiotConfig config, MiotSpec? spec = null)
    {
        Config = config;
        Spec = spec;
        var props = config.MiioProps.ToList();
        foreach (var item in config.Specs.Values)
        {
            if (!string.IsNullOrEmpty(item.Prop))
            {
                props.Add(item.Prop!);
            }
        }

        MiioProps = props.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>适配规则（含 <c>extend_model</c> 合并后的结果）。</summary>
    public Miio2MiotConfig Config { get; }

    /// <summary>对应的 MIoT-Spec；没有 spec 时仍可读写原始 miIO 属性。</summary>
    public MiotSpec? Spec { get; }

    /// <summary>需要读取的 miIO 属性列表（去重并按出现顺序）。</summary>
    public IReadOnlyList<string> MiioProps { get; private set; }

    /// <summary>最近一次读到的 miIO 属性值，模板里作为 <c>props</c> 使用。</summary>
    public IReadOnlyDictionary<string, object?> MiioPropValues => _values;

    /// <summary>按型号创建；型号没有适配规则时返回 <c>null</c>。</summary>
    public static Miio2Miot? FromModel(string model, MiotSpec? spec = null)
    {
        var config = Miio2MiotRegistry.Get(model);
        return config is null ? null : new Miio2Miot(config, spec);
    }

    /// <summary>追加待读属性（自动去重）。</summary>
    public IReadOnlyList<string> ExtendMiioProps(IEnumerable<string> props)
    {
        var merged = MiioProps.Concat(props).Distinct(StringComparer.Ordinal).ToList();
        MiioProps = merged;
        return merged;
    }

    /// <summary>写入当前 miIO 属性快照。</summary>
    public void SetPropValues(IReadOnlyDictionary<string, object?> values)
    {
        _values.Clear();
        foreach (var (key, value) in values)
        {
            _values[key] = value;
        }
    }

    /// <summary>该属性/动作是否配置了写方法。</summary>
    public string? GetSetter(int siid, int? piid = null, int? aiid = null)
    {
        var key = piid is not null ? MiioPropKey.ForProperty(siid, piid.Value) : MiioPropKey.ForAction(siid, aiid ?? 0);
        return Config.Specs.TryGetValue(key, out var spec) ? ResolveSetter(spec) : null;
    }

    /// <summary>读取全部 miIO 属性（含 <c>miio_commands</c> 与 <c>miio_template</c>）。</summary>
    public async Task<IReadOnlyDictionary<string, object?>> ReadMiioPropsAsync(
        IMiioTransport device,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);

        if (!Config.WithoutProps && MiioProps.Count > 0)
        {
            try
            {
                var result = await device
                    .GetMiioPropsAsync(MiioProps, Config.ChunkProperties, cancellationToken)
                    .ConfigureAwait(false);
                for (var i = 0; i < MiioProps.Count && i < result.Count; i++)
                {
                    values[MiioProps[i]] = result[i];
                }
            }
            catch (Exception ex) when (ex is MiioException or IOException or TimeoutException)
            {
                // 读属性失败时继续走 miio_commands；只有设备离线才向上抛
                if (ex is MiioException { IsOffline: true })
                {
                    throw;
                }
            }
        }

        foreach (var command in Config.Commands)
        {
            if (command.Delay > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(command.Delay), cancellationToken).ConfigureAwait(false);
            }

            object? result;
            try
            {
                result = await device
                    .SendMiioCommandAsync(command.Method, command.Params, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is MiioException or InvalidOperationException or ArgumentException)
            {
                if (ex is MiioException { IsOffline: true })
                {
                    throw;
                }

                continue;
            }

            if (!string.IsNullOrEmpty(command.Template))
            {
                var context = new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["results"] = JinjaConvert.ToJinja(result),
                };
                var rendered = JinjaTemplates.Resolve(command.Template!).RenderNative(context);
                if (rendered is JinjaDict dict)
                {
                    foreach (var (key, value) in ToDictionary(dict))
                    {
                        values[key] = value;
                    }
                }

                continue;
            }

            var keys = command.Values;
            if (keys is null || keys.Count == 0)
            {
                continue;
            }

            var list = result switch
            {
                null => new List<object?>(),
                JinjaDict dict => dict.Items.Select(i => i.Value).ToList(),
                System.Collections.IEnumerable seq when result is not string => seq.Cast<object?>().ToList(),
                _ => new List<object?> { result },
            };

            for (var i = 0; i < keys.Count && i < list.Count; i++)
            {
                values[keys[i]] = list[i];
            }
        }

        if (!string.IsNullOrEmpty(Config.MiioTemplate))
        {
            var context = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["props"] = ToJinjaDict(values),
            };
            var rendered = JinjaTemplates.Resolve(Config.MiioTemplate!).RenderNative(context);
            if (rendered is JinjaDict dict)
            {
                foreach (var (key, value) in ToDictionary(dict))
                {
                    values[key] = value;
                }
            }
        }

        SetPropValues(values);
        return values;
    }

    /// <summary>把 miIO 属性映射成 MIoT 属性值。</summary>
    public IReadOnlyList<MiioMiotProperty> MapProperties(IEnumerable<string> mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        var results = new List<MiioMiotProperty>();

        foreach (var key in mapping)
        {
            if (!MiioPropKey.TryParse(key, out var isAction, out var siid, out var piid) || isAction)
            {
                continue;
            }

            if (!Config.Specs.TryGetValue(key, out var cfg) || string.IsNullOrEmpty(cfg.Prop))
            {
                continue;
            }

            var value = _values.TryGetValue(cfg.Prop!, out var raw) ? raw : null;
            var property = Spec?.GetProperty(siid, piid);
            if (property is not null)
            {
                value = ConvertRead(property, cfg, value);
            }

            results.Add(new MiioMiotProperty(key, siid, piid, value));
        }

        return results;
    }

    /// <summary>用已读到的 miIO 值构建"写属性"命令；没有 setter 时返回 <c>null</c>。</summary>
    public MiioCommandPlan? BuildSetCommand(int siid, int piid, object? value)
    {
        var key = MiioPropKey.ForProperty(siid, piid);
        if (!Config.Specs.TryGetValue(key, out var cfg))
        {
            return null;
        }

        var setter = ResolveSetter(cfg);
        var parameters = new List<object?> { value };
        var property = Spec?.GetProperty(siid, piid);

        if (property is not null)
        {
            if (!string.IsNullOrEmpty(cfg.SetTemplate))
            {
                var rendered = JinjaTemplates.Resolve(cfg.SetTemplate!).RenderNative(ContextFor(property, cfg, value));
                if (rendered is JinjaDict command)
                {
                    setter = command.TryGetString("method", out var method) && method is string m ? m : setter;
                    parameters = ToList(command.TryGetString("params", out var pms) ? pms : null);
                }
                else
                {
                    parameters = ToList(rendered);
                }
            }
            else if (!string.IsNullOrEmpty(cfg.Format))
            {
                parameters = new List<object?> { ConvertWrite(property, cfg.Format!, value) };
            }
            else if (cfg.Dict.Count > 0)
            {
                foreach (var (dictKey, dictValue) in cfg.Dict)
                {
                    if (ValuesEqual(dictValue, value))
                    {
                        parameters = new List<object?> { dictKey };
                        break;
                    }
                }
            }
        }

        return string.IsNullOrEmpty(setter) ? null : new MiioCommandPlan(key, setter!, parameters);
    }

    /// <summary>用已读到的 miIO 值构建"调动作"命令；没有 setter 时返回 <c>null</c>。</summary>
    public MiioCommandPlan? BuildActionCommand(int siid, int aiid, IReadOnlyList<object?> parameters)
    {
        var key = MiioPropKey.ForAction(siid, aiid);
        if (!Config.Specs.TryGetValue(key, out var cfg))
        {
            return null;
        }

        var setter = ResolveSetter(cfg);
        var list = ToList(parameters);

        var action = Spec?.GetAction(siid, aiid);
        if (action is not null && !string.IsNullOrEmpty(cfg.SetTemplate))
        {
            var context = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["params"] = JinjaConvert.ToJinja(parameters),
                ["props"] = ToJinjaDict(_values),
            };
            var rendered = JinjaTemplates.Resolve(cfg.SetTemplate!).RenderNative(context);
            if (rendered is JinjaDict command)
            {
                setter = command.TryGetString("method", out var method) && method is string m ? m : setter;
                list = ToList(command.TryGetString("params", out var pms) ? pms : null);
            }
            else
            {
                list = ToList(rendered);
            }
        }

        return string.IsNullOrEmpty(setter) ? null : new MiioCommandPlan(key, setter!, list);
    }

    /// <summary>判断设备返回是否算成功（<c>['ok']</c>，或配置了 <c>ignore_result</c>）。</summary>
    public bool IsSuccess(MiioCommandPlan plan, object? response)
    {
        if (Config.IgnoreResult)
        {
            return true;
        }

        if (response is null)
        {
            return false;
        }

        if (response is IEnumerable<object?> list && response is not string)
        {
            return list.Count() == 1 && string.Equals(
                list.First()?.ToString(), "ok", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    /// <summary>写成功后按 <c>set_callback</c> 更新本地缓存的 miIO 属性。</summary>
    public void ApplySetCallback(MiioCommandPlan plan, object? response)
    {
        var cfg = Config.Specs[plan.Key];
        if (cfg.CallbackParamIndex is not int index || string.IsNullOrEmpty(cfg.Prop))
        {
            return;
        }

        if (plan.Parameters.Count > index)
        {
            _values[cfg.Prop!] = plan.Parameters[index];
        }
    }

    /// <summary>构建写属性的完整结果（含成功判定与回调）。</summary>
    public MiioActionResult ToSetResult(MiioCommandPlan plan, object? response)
    {
        var ok = IsSuccess(plan, response);
        if (ok)
        {
            ApplySetCallback(plan, response);
        }

        var siid = 0;
        var iid = 0;
        var isAction = false;
        MiioPropKey.TryParse(plan.Key, out isAction, out siid, out iid);

        return new MiioActionResult(ok ? 0 : 1, siid, isAction ? null : iid, isAction ? iid : null, response);
    }

    /// <summary>端到端的属性写入：构建命令 → 发送 → 判定 → 回调。</summary>
    public async Task<MiioActionResult?> SetPropertyAsync(
        IMiioTransport device,
        int siid,
        int piid,
        object? value,
        CancellationToken cancellationToken = default)
    {
        var plan = BuildSetCommand(siid, piid, value);
        if (plan is null)
        {
            return null;
        }

        var response = await device
            .SendMiioCommandAsync(plan.Method, plan.Parameters, cancellationToken)
            .ConfigureAwait(false);
        return ToSetResult(plan, response ?? new List<object?> { string.Empty });
    }

    /// <summary>端到端的动作调用。</summary>
    public async Task<MiioActionResult?> CallActionAsync(
        IMiioTransport device,
        int siid,
        int aiid,
        IReadOnlyList<object?> parameters,
        CancellationToken cancellationToken = default)
    {
        var plan = BuildActionCommand(siid, aiid, parameters);
        if (plan is null)
        {
            return null;
        }

        var response = await device
            .SendMiioCommandAsync(plan.Method, plan.Parameters, cancellationToken)
            .ConfigureAwait(false);
        return ToSetResult(plan, response ?? new List<object?> { string.Empty });
    }

    /// <summary>读属性 + 映射的一步到位版本。</summary>
    public async Task<IReadOnlyList<MiioMiotProperty>> ReadMiotPropsAsync(
        IMiioTransport device,
        IEnumerable<string> mapping,
        CancellationToken cancellationToken = default)
    {
        await ReadMiioPropsAsync(device, cancellationToken).ConfigureAwait(false);
        return MapProperties(mapping);
    }

    /// <summary><c>entity_attrs</c> 对应的额外属性。</summary>
    public IReadOnlyDictionary<string, object?> GetEntityAttrs()
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);

        foreach (var name in Config.EntityAttrs)
        {
            if (_values.TryGetValue(name, out var value) && value is not null)
            {
                result[name] = value;
            }
        }

        foreach (var (key, prop) in Config.EntityAttrMap)
        {
            if (_values.TryGetValue(prop, out var value) && value is not null)
            {
                result[key] = value;
            }
        }

        return result;
    }

    /// <summary>按给定顺序取原始 miIO 属性值。</summary>
    public IReadOnlyList<object?> GetOnlyMiioProps(IEnumerable<string> props)
        => props.Select(p => _values.TryGetValue(p, out var v) ? v : null).ToList();

    private static string? ResolveSetter(MiioPropSpec spec)
    {
        if (!string.IsNullOrEmpty(spec.Setter))
        {
            return spec.Setter;
        }

        return spec.SetterFromProp && !string.IsNullOrEmpty(spec.Prop) ? $"set_{spec.Prop}" : null;
    }

    private Dictionary<string, object?> ContextFor(MiotProperty property, MiioPropSpec? cfg, object? value)
    {
        var range = property.ValueRange;
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["value"] = JinjaConvert.ToJinja(value),
            ["props"] = ToJinjaDict(_values),
            ["dict"] = ToJinjaDict(cfg?.Dict ?? new Dictionary<string, object?>()),
            ["min"] = range?.Min ?? 0,
            ["max"] = range?.Max ?? 0,
            ["step"] = range?.Step ?? 1,
            ["description"] = ListDescription(property, value),
        };
    }

    private object? ConvertRead(MiotProperty property, MiioPropSpec cfg, object? value)
    {
        try
        {
            if (!string.IsNullOrEmpty(cfg.Template))
            {
                var rendered = JinjaTemplates.Resolve(cfg.Template!).RenderNative(ContextFor(property, cfg, value));
                return rendered is JinjaUndefined ? value : FromJinja(rendered);
            }

            if (!string.IsNullOrEmpty(cfg.Format) && TryConvertFormat(cfg.Format!, value, reverse: false, out var formatted))
            {
                return formatted;
            }

            if (cfg.Dict.Count > 0)
            {
                var key = ToDictKey(value);
                if (key is not null && cfg.Dict.TryGetValue(key, out var mapped))
                {
                    return mapped;
                }

                return cfg.Default ?? value;
            }

            if (property.Format == MiotFormat.Bool)
            {
                return ToBoolean(value);
            }

            if (cfg.ValueRatio is double ratio)
            {
                return Math.Round(ToDouble(value) * ratio, 3, MidpointRounding.ToEven);
            }

            if (property.Format == MiotFormat.Float)
            {
                return Math.Round(ToDouble(value), 4, MidpointRounding.ToEven);
            }

            if (property.Format is MiotFormat.Int or MiotFormat.UInt)
            {
                return (long)ToDouble(value);
            }

            return value;
        }
        catch (Exception ex) when (ex is JinjaException or FormatException or InvalidCastException
            or OverflowException or ArgumentException)
        {
            // 模板求值失败时回退原始值
            return value;
        }
    }

    private object? ConvertWrite(MiotProperty property, string format, object? value)
    {
        if (TryConvertFormat(format, value, reverse: true, out var converted))
        {
            return converted;
        }

        return value;
    }

    private static bool TryConvertFormat(string format, object? value, bool reverse, out object? result)
    {
        switch (format)
        {
            case "onoff":
                result = reverse
                    ? (ToBoolean(value) ? "on" : "off")
                    : ToBoolean(value);
                return true;

            case "rgb":
                result = reverse
                    ? ToRgbInt(value)
                    : ToInt(value);
                return true;

            default:
                result = value;
                return false;
        }
    }

    private static string? ToDictKey(object? value)
    {
        if (value is null)
        {
            return null;
        }

        if (value is double d && d == Math.Floor(d))
        {
            return ((long)d).ToString(CultureInfo.InvariantCulture);
        }

        if (value is IFormattable formattable)
        {
            return formattable.ToString(null, CultureInfo.InvariantCulture);
        }

        return value.ToString();
    }

    private static bool ValuesEqual(object? a, object? b)
    {
        if (a is null || b is null)
        {
            return a is null && b is null;
        }

        if (a is bool ba && b is not bool)
        {
            return (ba ? 1.0 : 0.0).Equals(ToDouble(b));
        }

        if (b is bool bb && a is not bool)
        {
            return (bb ? 1.0 : 0.0).Equals(ToDouble(a));
        }

        if (a is string sa && b is string sb)
        {
            return string.Equals(sa, sb, StringComparison.Ordinal);
        }

        if (a is bool x && b is bool y)
        {
            return x == y;
        }

        return ToDouble(a).Equals(ToDouble(b));
    }

    private static bool ToBoolean(object? value) => value switch
    {
        null => false,
        bool b => b,
        long l => l != 0,
        double d => d != 0,
        string s => s.Trim().ToLowerInvariant() switch
        {
            "1" or "true" or "on" or "yes" or "enable" => true,
            "0" or "false" or "off" or "no" or "disable" or "" => false,
            _ => throw new FormatException($"无法把 '{s}' 转成布尔值"),
        },
        _ => throw new FormatException("无法转成布尔值"),
    };

    private static double ToDouble(object? value) => value switch
    {
        null => 0,
        bool b => b ? 1 : 0,
        long l => l,
        int i => i,
        double d => d,
        string s => double.Parse(s.Trim(), CultureInfo.InvariantCulture),
        _ => throw new FormatException($"无法把 {value.GetType().Name} 转成数字"),
    };

    private static long ToInt(object? value) => (long)ToDouble(value);

    private static long ToRgbInt(object? value) => value switch
    {
        System.Collections.IEnumerable seq when value is not string =>
            RgbToInt(seq.Cast<object?>().Select(ToInt).ToList()),
        _ => ToInt(value),
    };

    private static long RgbToInt(IReadOnlyList<long> rgb) => rgb.Count switch
    {
        0 => 0,
        1 => rgb[0],
        _ => ((rgb[0] & 0xFF) << 16) | ((rgb[1] & 0xFF) << 8) | (rgb[2] & 0xFF),
    };

    private static object? ListDescription(MiotProperty property, object? value)
    {
        if (property.ValueList.Count == 0)
        {
            return null;
        }

        foreach (var item in property.ValueList)
        {
            if (ValuesEqual(item.Value, value))
            {
                return item.Description;
            }
        }

        return null;
    }

    private static object? FromJinja(object? value) => value switch
    {
        JinjaUndefined => null,
        JinjaDict dict => ToDictionary(dict),
        long or int or double or bool or string or null => value,
        System.Collections.IEnumerable seq when value is not string =>
            seq.Cast<object?>().Select(FromJinja).ToList(),
        _ => value,
    };

    private static Dictionary<string, object?> ToDictionary(JinjaDict dict)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in dict.Items)
        {
            result[key?.ToString() ?? string.Empty] = FromJinja(value);
        }

        return result;
    }

    internal static JinjaDict ToJinjaDict(IReadOnlyDictionary<string, object?> values)
    {
        var dict = new JinjaDict();
        foreach (var (key, value) in values)
        {
            dict.Set(key, JinjaConvert.ToJinja(value));
        }

        return dict;
    }

    private static List<object?> ToList(object? value) => value switch
    {
        null or JinjaUndefined => new List<object?>(),
        JinjaDict dict => dict.Items.Select(i => FromJinja(i.Value)).ToList(),
        string s => new List<object?> { s },
        System.Collections.IEnumerable seq => seq.Cast<object?>().Select(FromJinja).ToList(),
        _ => new List<object?> { FromJinja(value) },
    };
}

/// <summary>一次待发送的 miIO 命令（方法名 + 参数）。</summary>
/// <param name="Key">对应的 MIoT 属性/动作键。</param>
/// <param name="Method">miIO 方法名。</param>
/// <param name="Parameters">参数列表。</param>
public sealed record MiioCommandPlan(string Key, string Method, IReadOnlyList<object?> Parameters);
