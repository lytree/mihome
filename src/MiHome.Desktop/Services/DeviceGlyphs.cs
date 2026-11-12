using MiHome.Cloud.Models;
using MiHome.Spec;

namespace MiHome.Desktop.Services;

/// <summary>
/// 设备品类 → Segoe Fluent Icons 字形。
/// </summary>
/// <remarks>
/// 设备卡片优先显示米家云端下发的产品图；网络失败或产品图缺失时用这里的字形兜底，
/// 不再对全部设备显示同一个占位方块。品类取自 MIoT-Spec URN 的设备段
/// （<c>urn:miot-spec-v2:device:light:…</c> 的 <c>light</c>），取不到再看型号关键字。
/// </remarks>
public static class DeviceGlyphs
{
    /// <summary>默认设备字形（取不到品类时使用）。</summary>
    public const string Default = "\uE975";

    private const string Light = "\uE781";
    private const string Plug = "\uE945";
    private const string Switch = "\uE8AB";
    private const string Sensor = "\uE957";
    private const string Camera = "\uE722";
    private const string Lock = "\uE72E";
    private const string Curtain = "\uE8F1";
    private const string AirConditioner = "\uE9CA";
    private const string Fan = "\uEB44";
    private const string Purifier = "\uE8BE";
    private const string Water = "\uEB42";
    private const string Heater = "\uE706";
    private const string Gateway = "\uE968";
    private const string Router = "\uE701";
    private const string Vacuum = "\uE99A";
    private const string Tv = "\uE7F4";
    private const string Projector = "\uE95D";
    private const string Speaker = "\uE7F5";
    private const string Health = "\uE95E";
    private const string Appliance = "\uE7B8";

    /// <summary>MIoT-Spec 里的标准品类名（精确匹配优先）。</summary>
    private static readonly Dictionary<string, string> ByCategory = new(StringComparer.OrdinalIgnoreCase)
    {
        // 照明
        ["light"] = Light,
        ["ceiling"] = Light,
        ["desk-lamp"] = Light,
        ["night-light"] = Light,
        ["ambient-light"] = Light,
        ["fan-light"] = Light,
        ["spotlight"] = Light,
        ["downlight"] = Light,
        ["lamp"] = Light,
        ["bulb"] = Light,

        // 插座 / 开关
        ["plug"] = Plug,
        ["socket"] = Plug,
        ["outlet"] = Plug,
        ["power-strip"] = Plug,
        ["switch"] = Switch,
        ["relay"] = Switch,
        ["breaker"] = Switch,

        // 传感器
        ["sensor"] = Sensor,
        ["motion-sensor"] = Sensor,
        ["door-sensor"] = Sensor,
        ["window-sensor"] = Sensor,
        ["smoke-sensor"] = Sensor,
        ["gas-sensor"] = Sensor,
        ["water-leak-sensor"] = Sensor,
        ["temperature-humidity-sensor"] = Sensor,
        ["illuminance-sensor"] = Sensor,

        // 安防
        ["camera"] = Camera,
        ["webcam"] = Camera,
        ["video-doorbell"] = Camera,
        ["lock"] = Lock,
        ["door-lock"] = Lock,

        // 环境电器
        ["air-conditioner"] = AirConditioner,
        ["thermostat"] = AirConditioner,
        ["fan"] = Fan,
        ["air-circulator"] = Fan,
        ["ventilator"] = Fan,
        ["air-purifier"] = Purifier,
        ["fresh-air"] = Purifier,
        ["humidifier"] = Water,
        ["dehumidifier"] = Water,
        ["diffuser"] = Water,
        ["water-heater"] = Water,
        ["kettle"] = Water,
        ["water-dispenser"] = Water,
        ["water-purifier"] = Water,
        ["heater"] = Heater,
        ["radiator"] = Heater,
        ["heater-blanket"] = Heater,

        // 遮阳
        ["curtain"] = Curtain,
        ["blind"] = Curtain,
        ["roller-shade"] = Curtain,
        ["awning"] = Curtain,

        // 网关 / 网络
        ["gateway"] = Gateway,
        ["central-gateway"] = Gateway,
        ["hub"] = Gateway,
        ["router"] = Router,
        ["wifi-repeater"] = Router,
        ["mesh-router"] = Router,

        // 清洁
        ["vacuum"] = Vacuum,
        ["robot-vacuum"] = Vacuum,
        ["sweeper"] = Vacuum,
        ["mop"] = Vacuum,

        // 影音
        ["tv"] = Tv,
        ["projector"] = Projector,
        ["speaker"] = Speaker,
        ["soundbar"] = Speaker,
        ["headphone"] = Speaker,
        ["earphone"] = Speaker,

        // 健康
        ["watch"] = Health,
        ["band"] = Health,
        ["scale"] = Health,
        ["blood-pressure-monitor"] = Health,

        // 厨电 / 白电
        ["rice-cooker"] = Appliance,
        ["cooker"] = Appliance,
        ["oven"] = Appliance,
        ["microwave"] = Appliance,
        ["air-fryer"] = Appliance,
        ["coffee-machine"] = Appliance,
        ["dishwasher"] = Appliance,
        ["refrigerator"] = Appliance,
        ["washer"] = Appliance,
        ["dryer"] = Appliance,
    };

    /// <summary>品类名没命中时的关键字兜底（按顺序匹配，越具体的越靠前）。</summary>
    private static readonly (string Keyword, string Glyph)[] ByKeyword =
    {
        ("camera", Camera),
        ("webcam", Camera),
        ("doorbell", Camera),
        ("lock", Lock),
        ("curtain", Curtain),
        ("blind", Curtain),
        ("shade", Curtain),
        ("gateway", Gateway),
        ("central", Gateway),
        ("router", Router),
        ("wifi", Router),
        ("mesh", Router),
        ("vacuum", Vacuum),
        ("robot", Vacuum),
        ("sweeper", Vacuum),
        ("purifier", Purifier),
        ("fresh-air", Purifier),
        ("humid", Water),
        ("dehumid", Water),
        ("water", Water),
        ("kettle", Water),
        ("heater", Heater),
        ("radiator", Heater),
        ("warmer", Heater),
        ("conditioner", AirConditioner),
        ("thermostat", AirConditioner),
        ("hvac", AirConditioner),
        ("climate", AirConditioner),
        ("fan", Fan),
        ("ventilat", Fan),
        ("circulator", Fan),
        ("light", Light),
        ("lamp", Light),
        ("bulb", Light),
        ("plug", Plug),
        ("socket", Plug),
        ("outlet", Plug),
        ("switch", Switch),
        ("sensor", Sensor),
        ("tv", Tv),
        ("television", Tv),
        ("projector", Projector),
        ("speaker", Speaker),
        ("sound", Speaker),
        ("audio", Speaker),
        ("headphone", Speaker),
        ("watch", Health),
        ("band", Health),
        ("scale", Health),
        ("health", Health),
        ("cook", Appliance),
        ("oven", Appliance),
        ("microwave", Appliance),
        ("fridge", Appliance),
        ("refrigerator", Appliance),
        ("wash", Appliance),
        ("dryer", Appliance),
        ("dishwasher", Appliance),
        ("coffee", Appliance),
    };

    /// <summary>按设备信息与规格取回退字形。</summary>
    public static string Resolve(DeviceInfo info, MiotSpec? spec = null)
        => Resolve(info.EffectiveSpecType ?? spec?.Type, info.Model);

    /// <summary>
    /// 按 MIoT-Spec URN（或型号关键字）取字形；两者都没有时返回 <see cref="Default"/>。
    /// </summary>
    public static string Resolve(string? specTypeOrModel, string? model = null)
    {
        var category = CategoryOf(specTypeOrModel);

        if (category is not null && ByCategory.TryGetValue(category, out var glyph))
        {
            return glyph;
        }

        // URN 里没有标准品类时，型号通常带 light / plug / camera 这类关键字
        var haystack = string.Join(' ', new[] { category, specTypeOrModel, model })
            .ToLowerInvariant();

        foreach (var (keyword, value) in ByKeyword)
        {
            if (haystack.Contains(keyword, StringComparison.Ordinal))
            {
                return value;
            }
        }

        return Default;
    }

    /// <summary>从 <c>urn:miot-spec-v2:device:&lt;品类&gt;:…</c> 里取出品类段。</summary>
    public static string? CategoryOf(string? specType)
    {
        if (string.IsNullOrWhiteSpace(specType))
        {
            return null;
        }

        var parts = specType.Split(':');
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (string.Equals(parts[i], "device", StringComparison.OrdinalIgnoreCase)
                && parts[i + 1].Length > 0)
            {
                return parts[i + 1];
            }
        }

        return null;
    }
}
