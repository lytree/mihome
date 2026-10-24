using System.Text.Json;
using MiHome.Json;

namespace MiHome.Devices;

/// <summary>型号级别的定制项（<c>DEVICE_CUSTOMIZES</c> 里的一项）。</summary>
public sealed class DeviceCustomize
{
    private readonly Dictionary<string, object?> _values;

    internal DeviceCustomize(string pattern, Dictionary<string, object?> values, IReadOnlyList<string> sources)
    {
        Pattern = pattern;
        _values = values;
        Sources = sources;
    }

    /// <summary>查询时使用的型号。</summary>
    public string Pattern { get; }

    /// <summary>实际命中的配置键，按"宽泛 → 具体"排列。</summary>
    public IReadOnlyList<string> Sources { get; }

    /// <summary>全部原始配置项。</summary>
    public IReadOnlyDictionary<string, object?> Values => _values;

    public object? this[string key] => _values.TryGetValue(key, out var value) ? value : null;

    public bool Contains(string key) => _values.ContainsKey(key);

    /// <summary>读一个整数配置项。</summary>
    public long? GetLong(string key) => this[key] switch
    {
        long l => l,
        int i => i,
        double d => (long)d,
        string s when long.TryParse(s, out var parsed) => parsed,
        _ => null,
    };

    /// <summary>读一个布尔配置项。</summary>
    public bool GetBool(string key) => this[key] switch
    {
        bool b => b,
        long l => l != 0,
        string s => bool.TryParse(s, out var parsed) && parsed,
        _ => false,
    };

    /// <summary>读一个"逗号分隔"的列表配置项，例如 <c>sensor_properties</c>。</summary>
    public IReadOnlyList<string> GetList(string key) => SplitList(this[key]);

    /// <summary>读取 <c>exclude_miot_services</c>。</summary>
    public IReadOnlyList<string> ExcludeMiotServices => GetList("exclude_miot_services");

    /// <summary>读取 <c>exclude_miot_properties</c>（轮询过多属性会让部分设备无响应）。</summary>
    public IReadOnlyList<string> ExcludeMiotProperties => GetList("exclude_miot_properties");

    /// <summary>轮询间隔（秒）。</summary>
    public int? Interval => (int?)GetLong("interval");

    /// <summary><c>chunk_properties</c>：每包读取的属性条数。</summary>
    public int? ChunkProperties => (int?)GetLong("chunk_properties");

    /// <summary>读 <c>chunk_coordinators</c>（按组轮询）。</summary>
    public IReadOnlyList<Dictionary<string, object?>> ChunkCoordinators
    {
        get
        {
            if (this["chunk_coordinators"] is not List<object?> list)
            {
                return Array.Empty<Dictionary<string, object?>>();
            }

            return list.OfType<Dictionary<string, object?>>().ToList();
        }
    }

    /// <summary>读 <c>converters</c>（自定义实体映射，含 <c>__class__</c> 标记的转换器名）。</summary>
    public IReadOnlyList<Dictionary<string, object?>> Converters
        => this["converters"] is List<object?> list
            ? list.OfType<Dictionary<string, object?>>().ToList()
            : Array.Empty<Dictionary<string, object?>>();

    /// <summary>读 <c>extend_miot_specs</c>：给 miot-spec 打补丁的 URN。</summary>
    public string? ExtendMiotSpecs => this["extend_miot_specs"] as string;

    internal static IReadOnlyList<string> SplitList(object? value) => value switch
    {
        string s => s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => x.Length > 0)
            .ToList(),
        List<object?> list => list.Select(x => x?.ToString() ?? string.Empty)
            .Where(x => x.Length > 0)
            .ToList(),
        _ => Array.Empty<string>(),
    };
}

/// <summary>
/// 型号定制的查询入口：按型号或通配符匹配，并沿匹配链合并多个层级。
/// </summary>
public static class DeviceCustomizes
{
    private static readonly Lazy<Dictionary<string, DeviceCustomize>> All = new(Load);

    /// <summary>全部定制项（按型号或通配符）。</summary>
    public static IReadOnlyDictionary<string, DeviceCustomize> Entries => All.Value;

    /// <summary>
    /// 按型号取定制项。匹配顺序为"精确 → 厂商通配 → 品类通配 → <c>*</c>"，
    /// 越具体的配置优先级越高。
    /// </summary>
    public static DeviceCustomize? Get(string model)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            return null;
        }

        // 从最宽泛到最具体合并，越具体的配置覆盖越宽泛的
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        var sources = new List<string>();
        foreach (var pattern in WildcardModels(model).Reverse())
        {
            if (!All.Value.TryGetValue(pattern, out var entry))
            {
                continue;
            }

            sources.Add(pattern);
            foreach (var (key, value) in entry.Values)
            {
                result[key] = value;
            }
        }

        if (sources.Count == 0)
        {
            return null;
        }

        return new DeviceCustomize(model, result, sources);
    }

    /// <summary>型号展开成"精确 + 通配"列表，由具体到宽泛。</summary>
    public static IReadOnlyList<string> WildcardModels(string model)
    {
        if (string.IsNullOrEmpty(model))
        {
            return Array.Empty<string>();
        }

        if (model.Contains(':', StringComparison.Ordinal))
        {
            return new[] { model };
        }

        var lastDot = model.LastIndexOf('.');
        var vendorWildcard = lastDot > 0 ? model[..(lastDot + 1)] + "*" : model + ".*";

        // 再退一级：把厂商段换成 "*"，得到 "*.light.*"
        var firstDot = vendorWildcard.IndexOf('.');
        var categoryWildcard = firstDot > 0 ? "*." + vendorWildcard[(firstDot + 1)..] : "*";

        return new[] { model, vendorWildcard, categoryWildcard, "*" };
    }

    private static Dictionary<string, DeviceCustomize> Load()
    {
        var result = new Dictionary<string, DeviceCustomize>(StringComparer.Ordinal);
        foreach (var property in MiHomeData.DeviceCustomizesRoot.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var item in property.Value.EnumerateObject())
            {
                values[item.Name] = JsonClr.ToClr(item.Value);
            }

            result[property.Name] = new DeviceCustomize(property.Name, values, new[] { property.Name });
        }

        return result;
    }
}
