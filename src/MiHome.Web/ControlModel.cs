using System.Globalization;
using System.Text;
using MiHome.Devices;
using MiHome.Spec;

namespace MiHome.Web;

/// <summary>
/// 把 MIoT-Spec 翻译成前端可以直接渲染的控件模型。
/// </summary>
/// <remarks>
/// 平台不针对型号写死面板：控件的类型、范围、单位、枚举都从规格里推导，
/// 因此「台灯 / 插座 / 空调 / 传感器」共用同一套渲染逻辑，新设备接进来就有面板。
/// </remarks>
public static class ControlModel
{
    /// <summary>设备信息服务不展示（型号、序列号之类对日常操作没有意义）。</summary>
    private static readonly HashSet<string> HiddenServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "device-information",
    };

    private static readonly HashSet<string> HiddenProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "manufacturer",
        "model",
        "serial-number",
        "firmware-revision",
        "hardware-revision",
    };

    /// <summary>概览卡片上最想看到的只读数值。</summary>
    private static readonly string[] SensorPriority =
    {
        "temperature",
        "relative-humidity",
        "pm2_5",
        "pm10",
        "co2",
        "illuminance",
        "battery-level",
        "voltage",
        "power-consumption",
    };

    /// <summary>生成设备面板模型。</summary>
    public static DevicePanelDto BuildPanel(
        MijiaDevice device,
        DeviceCustomization customization,
        IReadOnlyDictionary<string, object?> values,
        string? lastChannel,
        long? specLoadedAt)
    {
        var services = new List<ServiceDto>();
        foreach (var service in device.Spec.Services)
        {
            if (HiddenServices.Contains(service.Name))
            {
                continue;
            }

            var properties = new List<PropertyDto>();
            foreach (var property in service.Properties)
            {
                if (HiddenProperties.Contains(property.Name) || (!property.Readable && !property.Writable))
                {
                    continue;
                }

                var value = values.TryGetValue(PropertyKey(service.Iid, property.Iid), out var v)
                    ? v
                    : values.TryGetValue(property.Name, out var byName) ? byName : null;

                properties.Add(BuildProperty(property, value, isPrimaryService: false));
            }

            var actions = service.Actions
                .Select(a => new ActionDto(
                    service.Iid,
                    a.Iid,
                    a.Name,
                    LabelOf(a.Name, a.Description),
                    a.In,
                    a.In.Count > 0))
                .ToList();

            if (properties.Count == 0 && actions.Count == 0)
            {
                continue;
            }

            services.Add(new ServiceDto(
                service.Iid,
                service.Name,
                LabelOf(service.Name, service.Description),
                properties,
                actions));
        }

        var primary = PrimaryService(device.Spec);
        if (primary is not null)
        {
            services = services
                .OrderBy(s => s.Iid == primary.Iid ? 0 : 1)
                .ThenBy(s => s.Iid)
                .ToList();
        }

        var sensors = services
            .SelectMany(s => s.Properties)
            .Where(p => p.Readable && !p.Writable)
            .OrderBy(p => Array.IndexOf(SensorPriority, p.Name) is var i && i >= 0 ? i : 99)
            .ThenBy(p => p.Siid)
            .Take(8)
            .ToList();

        return new DevicePanelDto(
            device.Did,
            device.Name,
            customization.Alias ?? device.Name,
            device.Model,
            device.SpecType,
            device.Info.IsOnline ?? true,
            customization.Room,
            Category(device.SpecType, device.Model),
            customization.Favorite,
            lastChannel,
            services,
            sensors,
            specLoadedAt);
    }

    /// <summary>概览卡片：只留「开关」和一个关键数值。</summary>
    public static (MiotProperty? Property, object? Value) CardPrimary(
        MijiaDevice? device,
        IReadOnlyDictionary<string, object?> values)
    {
        if (device is null)
        {
            return (null, null);
        }

        var on = device.Spec.GetProperty("on") ?? device.Spec.GetProperty("power");
        if (on is null)
        {
            return (null, null);
        }

        var value = values.TryGetValue(PropertyKey(on.Service.Iid, on.Iid), out var v)
            ? v
            : values.TryGetValue(on.Name, out var byName) ? byName : null;

        return (on, value);
    }

    /// <summary>卡片右下角的关键读数，例如 <c>23.4 °C</c>。</summary>
    public static string? Headline(MiotSpec? spec, IReadOnlyDictionary<string, object?> values)
    {
        if (spec is null)
        {
            return null;
        }

        foreach (var name in SensorPriority)
        {
            var property = spec.GetProperty(name);
            if (property is null)
            {
                continue;
            }

            if (values.TryGetValue(PropertyKey(property.Service.Iid, property.Iid), out var value) && value is not null)
            {
                return Describe(property, value);
            }
        }

        return null;
    }

    /// <summary>面板里的单个属性控件。</summary>
    public static PropertyDto BuildProperty(MiotProperty property, object? value, bool isPrimaryService)
    {
        var kind = KindOf(property);
        var label = LabelOf(property.Name, property.Description);

        var options = property.ValueList.Count > 0
            ? property.ValueList
                .Select(item => new OptionDto(item.Value, LabelOf(item.Display, item.Description)))
                .ToList()
            : null;

        return new PropertyDto(
            property.Service.Iid,
            property.Iid,
            property.Name,
            label,
            property.FormatName,
            property.Writable ? kind : "readonly",
            property.Readable,
            property.Writable,
            property.ValueRange?.Min,
            property.ValueRange?.Max,
            property.ValueRange?.Step,
            UnitOf(property.Unit),
            options,
            value,
            isPrimaryService);
    }

    /// <summary>控件类型推导。</summary>
    public static string KindOf(MiotProperty property)
    {
        if (property.ValueList.Count > 0)
        {
            return "enum";
        }

        return property.Format switch
        {
            MiotFormat.Bool => "switch",
            MiotFormat.Int or MiotFormat.UInt or MiotFormat.Float => IsColor(property, out _)
                ? "color"
                : property.ValueRange is not null ? "range" : "number",
            MiotFormat.String => property.ValueList.Count > 0 ? "enum" : "text",
            _ => "readonly",
        };
    }

    /// <summary>颜色属性的取值是 0xRRGGBB 整数，用色盘比滑块更合适。</summary>
    public static bool IsColor(MiotProperty property, out int max)
    {
        max = 0;
        if (!string.Equals(property.Name, "color", StringComparison.OrdinalIgnoreCase)
            && !property.Name.Contains("color", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (property.ValueRange is not { } range)
        {
            return false;
        }

        // 0xFFFFFF = 16777215；有些规格写成 0..16777215，有些写成 0x000000..0xFFFFFF
        if (range.Max >= 16_777_215)
        {
            max = 16_777_215;
            return true;
        }

        return false;
    }

    /// <summary>从规格 URN 里取设备类别，供前端选图标。</summary>
    public static string Category(string? specType, string? model)
    {
        if (!string.IsNullOrEmpty(specType))
        {
            var parts = specType.Split(':');
            if (parts.Length >= 4 && parts[0] == "urn" && parts[1] == "miot-spec-v2")
            {
                return parts[3];
            }
        }

        var m = model ?? string.Empty;
        if (m.Contains("light", StringComparison.OrdinalIgnoreCase))
        {
            return "light";
        }

        if (m.Contains("plug", StringComparison.OrdinalIgnoreCase) || m.Contains("switch", StringComparison.OrdinalIgnoreCase))
        {
            return "switch";
        }

        if (m.Contains("sensor", StringComparison.OrdinalIgnoreCase))
        {
            return "sensor";
        }

        if (m.Contains("curtain", StringComparison.OrdinalIgnoreCase) || m.Contains("cover", StringComparison.OrdinalIgnoreCase))
        {
            return "curtain";
        }

        return "unknown";
    }

    /// <summary>属性值缓存的键：<c>siid.piid</c>。</summary>
    public static string PropertyKey(int siid, int piid)
        => string.Create(CultureInfo.InvariantCulture, $"{siid}.{piid}");

    /// <summary>单位（<c>celsius → °C</c>）；没有单位时为 <c>null</c>。</summary>
    public static string? UnitFor(MiotProperty property) => UnitOf(property.Unit);

    /// <summary>曲线里最值得看的属性名，越靠前越优先。</summary>
    private static readonly string[] ChartPriority =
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

    /// <summary>
    /// 能画成曲线的属性：数值型、可读、不是颜色、不是枚举。
    /// </summary>
    /// <remarks>
    /// 布尔量与枚举值虽然能当 0/1 存，但连成折线没有意义（开关的历史应该是状态条而不是曲线），
    /// 颜色是 0xRRGGBB，纵向比较毫无意义。这三类直接排除。
    /// </remarks>
    public static bool IsChartable(MiotProperty property)
    {
        if (!property.Readable || property.ValueList.Count > 0 || HiddenProperties.Contains(property.Name))
        {
            return false;
        }

        if (property.Format is not (MiotFormat.Int or MiotFormat.UInt or MiotFormat.Float))
        {
            return false;
        }

        return !IsColor(property, out _);
    }

    /// <summary>采样时挑哪些数值属性，顺序即前端曲线的展示优先级。</summary>
    public static IReadOnlyList<MiotProperty> SelectChartable(MiotSpec spec, int limit = 12)
    {
        var properties = new List<MiotProperty>();
        foreach (var service in spec.Services)
        {
            if (HiddenServices.Contains(service.Name))
            {
                continue;
            }

            foreach (var property in service.Properties)
            {
                if (IsChartable(property))
                {
                    properties.Add(property);
                }
            }
        }

        return properties
            .OrderBy(p => Array.IndexOf(ChartPriority, p.Name) is var i && i >= 0 ? i : 99)
            .ThenBy(p => p.Service.Iid)
            .ThenBy(p => p.Iid)
            .Take(limit)
            .ToList();
    }

    /// <summary>曲线排序权重（越小越靠前）。</summary>
    public static int ChartRank(MiotProperty? property)
        => property is null ? 99 : Array.IndexOf(ChartPriority, property.Name) is var i && i >= 0 ? i : 50;

    /// <summary>属性标签（中文描述优先）。</summary>
    public static string LabelFor(MiotProperty property) => LabelOf(property.Name, property.Description);

    /// <summary>
    /// 批量读值时挑哪些属性：主控服务的全部可读属性 + 其它服务里的关键传感器。
    /// </summary>
    /// <remarks>
    /// 不做「一次读全部」：空调、扫地机的规格动辄上百个属性，批量请求过大会被云端拒绝或超时。
    /// </remarks>
    public static IReadOnlyList<MiotProperty> SelectReadable(MiotSpec spec, int limit = 20)
    {
        var primary = PrimaryService(spec);
        var selected = new List<MiotProperty>();

        foreach (var service in spec.Services)
        {
            if (HiddenServices.Contains(service.Name))
            {
                continue;
            }

            var isPrimaryService = primary is not null && service.Iid == primary.Iid;
            foreach (var property in service.Properties)
            {
                if (!property.Readable || HiddenProperties.Contains(property.Name))
                {
                    continue;
                }

                if (!isPrimaryService && Array.IndexOf(SensorPriority, property.Name) < 0)
                {
                    continue;
                }

                selected.Add(property);
            }
        }

        return selected
            .OrderBy(p => p.Name is "on" or "power" ? 0 : 1)
            .Take(limit)
            .ToList();
    }

    private static MiotService? PrimaryService(MiotSpec spec)
    {
        var withOn = spec.Services.FirstOrDefault(s => s.Properties.Any(p => p.Name is "on" or "power"));
        if (withOn is not null)
        {
            return withOn;
        }

        return spec.Services.FirstOrDefault(s => s.Properties.Any(p => p.Writable) && !HiddenServices.Contains(s.Name));
    }

    /// <summary>标签：中文描述优先，其次翻译表，最后用属性名。</summary>
    private static string LabelOf(string name, string? description)
    {
        if (!string.IsNullOrWhiteSpace(description) && HasCjk(description))
        {
            return description!;
        }

        if (!string.IsNullOrWhiteSpace(description) && !string.Equals(description, name, StringComparison.OrdinalIgnoreCase))
        {
            return description!;
        }

        return Prettify(name);
    }

    private static string Prettify(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return string.Empty;
        }

        var text = name.Replace('-', ' ').Replace('_', ' ');
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static bool HasCjk(string text)
    {
        foreach (var ch in text)
        {
            if (ch >= 0x4E00 && ch <= 0x9FFF)
            {
                return true;
            }
        }

        return false;
    }

    private static string? UnitOf(string? unit) => unit switch
    {
        null or "" => null,
        "percentage" => "%",
        "celsius" => "°C",
        "kelvin" => "K",
        "fahrenheit" => "°F",
        "seconds" => "秒",
        "minutes" => "分钟",
        "hours" => "小时",
        "days" => "天",
        "arcdegrees" => "°",
        "lux" => "lx",
        "watt" => "W",
        "kilowatt" => "kW",
        "volt" => "V",
        "ampere" => "A",
        "ppm" => "ppm",
        "microgram-per-cubic-meter" => "µg/m³",
        "decibel" => "dB",
        "hertz" => "Hz",
        "meter" => "m",
        "centimeter" => "cm",
        _ => unit,
    };

    /// <summary>把对象值格式化成用于提示的一行文本。</summary>
    public static string Describe(MiotProperty property, object? value)
    {
        if (value is null)
        {
            return "—";
        }

        if (property.ValueList.Count > 0)
        {
            var match = property.ValueList.FirstOrDefault(v => string.Equals(v.Value?.ToString(), value.ToString(), StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match.Display;
            }
        }

        var unit = UnitOf(property.Unit);
        var text = value is bool b ? (b ? "开" : "关") : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        return string.IsNullOrEmpty(unit) ? text : $"{text} {unit}";
    }

    /// <summary>用于日志的中文摘要。</summary>
    public static string Summarize(DevicePanelDto panel)
    {
        var sb = new StringBuilder();
        sb.Append(panel.DisplayName).Append(" (").Append(panel.Model).Append(')');
        foreach (var service in panel.Services.Take(3))
        {
            sb.Append(" | ").Append(service.Label).Append(':').Append(service.Properties.Count);
        }

        return sb.ToString();
    }
}
