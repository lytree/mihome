using MiHome.Spec;

namespace MiHome.Desktop.Services;

/// <summary>把 MIoT-Spec 的描述、单位与取值翻译成界面可读的文案。</summary>
public static class ControlFormatter
{
    /// <summary>属性主标题：描述优先，没有描述用 Name。</summary>
    public static string Label(MiotProperty property)
        => string.IsNullOrWhiteSpace(property.Description) ? property.Name : property.Description;

    /// <summary>单位符号。</summary>
    public static string Unit(MiotProperty property) => property.Unit switch
    {
        null or "" or "none" => string.Empty,
        "percentage" => "%",
        "celsius" => "°C",
        "fahrenheit" => "°F",
        "kelvin" => "K",
        "watt" => "W",
        "kilowatt" => "kW",
        "watt-hour" => "Wh",
        "kilowatt-hour" => "kWh",
        "volt" => "V",
        "ampere" => "A",
        "milliampere" => "mA",
        "second" => "s",
        "minute" => "min",
        "hour" => "h",
        "day" => "天",
        "millisecond" => "ms",
        "microgram-per-cubic-meter" => "µg/m³",
        "milligram-per-cubic-meter" => "mg/m³",
        "parts-per-million" => "ppm",
        "lux" => "lx",
        "arcdegrees" => "°",
        "rgb" => string.Empty,
        _ => property.Unit!,
    };

    /// <summary>数值格式化（保留有效小数，避免 23.400000000000002 这种）。</summary>
    public static string Number(double value)
    {
        if (Math.Abs(value) >= 1000)
        {
            return value.ToString("0");
        }

        return Math.Abs(value % 1) < 0.0001 ? value.ToString("0") : value.ToString("0.##");
    }

    /// <summary>把一个属性值渲染成一行文案。</summary>
    public static string Value(MiotProperty property, object? value)
    {
        if (value is null)
        {
            return "—";
        }

        if (property.ValueList.Count > 0)
        {
            var text = Convert.ToInt64(SafeNumber(value));
            var match = property.ValueList.FirstOrDefault(v => Convert.ToInt64(SafeNumber(v.Value)) == text);
            if (match is not null)
            {
                return match.Display;
            }
        }

        return property.Format switch
        {
            MiotFormat.Bool => AsBool(value) ? "开" : "关",
            MiotFormat.String => value.ToString() ?? "—",
            _ => Compose(property, value),
        };
    }

    /// <summary>带单位的值文案。</summary>
    public static string Compose(MiotProperty property, object? value)
    {
        if (value is null)
        {
            return "—";
        }

        if (property.Format == MiotFormat.Bool)
        {
            return AsBool(value) ? "开" : "关";
        }

        if (property.Format == MiotFormat.String || property.ValueList.Count > 0)
        {
            return Value(property, value);
        }

        var number = SafeNumber(value);
        var unit = Unit(property);
        return string.IsNullOrEmpty(unit) ? Number(number) : $"{Number(number)} {unit}";
    }

    /// <summary>把任意值转成 double（取不到就给 0）。</summary>
    public static double SafeNumber(object? value) => value switch
    {
        null => 0,
        bool flag => flag ? 1 : 0,
        double d => d,
        float f => f,
        decimal m => (double)m,
        int i => i,
        long l => l,
        short s => s,
        byte b => b,
        string text => double.TryParse(text, out var parsed) ? parsed : 0,
        _ => 0,
    };

    /// <summary>把任意值转成 bool。</summary>
    public static bool AsBool(object? value) => value switch
    {
        null => false,
        bool flag => flag,
        string text => text.Equals("true", StringComparison.OrdinalIgnoreCase) || text == "1",
        _ => SafeNumber(value) != 0,
    };

    /// <summary>滑块的取值范围（缺省 0–100，步长 1）。</summary>
    public static (double Min, double Max, double Step) Range(MiotProperty property)
    {
        if (property.ValueRange is { } range && range.Max > range.Min)
        {
            var step = range.Step > 0 ? range.Step : (range.Max - range.Min) / 100;
            return (range.Min, range.Max, step);
        }

        return (0, 100, 1);
    }
}
