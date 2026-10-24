using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MiHome.Templating;

/// <summary>Jinja 过滤器（只实现 miio2miot 及常见模板需要的子集）。</summary>
public static class JinjaFilters
{
    private static readonly HashSet<string> Known = new(StringComparer.Ordinal)
    {
        "int", "float", "string", "default", "d", "round", "max", "min", "length", "count",
        "first", "last", "abs", "replace", "join", "lower", "upper", "trim", "list", "sort",
        "sum", "to_json", "from_json", "regex_replace", "unique", "reverse", "capitalize",
    };

    public static bool IsKnown(string name) => Known.Contains(name);

    public static object? Apply(
        string name,
        object? value,
        IReadOnlyList<object?> args,
        IReadOnlyDictionary<string, object?> kwargs)
    {
        object? Arg(int index, object? fallback = null) =>
            index < args.Count ? args[index] : fallback;

        bool Flag(string key, bool fallback = false)
        {
            if (kwargs.TryGetValue(key, out var v) && v is not null)
            {
                return JinjaOps.Truthy(v);
            }

            return fallback;
        }

        switch (name)
        {
            case "int":
                return ToInt(value, Arg(0, 0L), (int)JinjaOps.ToLong(Arg(1, 10L)));

            case "float":
                return ToFloat(value, Arg(0, 0.0));

            case "string":
                return JinjaOps.ToDisplayString(value);

            case "default":
            case "d":
                {
                    var fallback = args.Count > 0 ? args[0] : string.Empty;
                    if (value is JinjaUndefined)
                    {
                        return fallback;
                    }

                    if (Flag("boolean") || (args.Count > 1 && JinjaOps.Truthy(args[1])))
                    {
                        return JinjaOps.Truthy(value) ? value : fallback;
                    }

                    return value;
                }

            case "round":
                return Round(value,
                    (int)JinjaOps.ToLong(Arg(0, 0L)),
                    kwargs.TryGetValue("method", out var m) ? JinjaOps.ToDisplayString(m) : "common");

            case "max":
            case "min":
                {
                    if (value is JinjaUndefined)
                    {
                        return JinjaUndefined.Instance;
                    }

                    var items = JinjaOps.ToSequence(value);
                    if (items.Count == 0)
                    {
                        return JinjaUndefined.Instance;
                    }

                    var best = items[0];
                    foreach (var item in items.Skip(1))
                    {
                        var cmp = JinjaOps.Compare(item, best);
                        if (name == "max" ? cmp > 0 : cmp < 0)
                        {
                            best = item;
                        }
                    }

                    return best;
                }

            case "length":
            case "count":
                return value switch
                {
                    JinjaUndefined => 0L,
                    null => 0L,
                    string s => (long)s.Length,
                    JinjaDict d => (long)d.Count,
                    System.Collections.ICollection c => (long)c.Count,
                    System.Collections.IEnumerable e => (long)e.Cast<object?>().Count(),
                    _ => throw new JinjaTypeException($"object of type '{JinjaOps.TypeName(value)}' has no len()"),
                };

            case "first":
                {
                    var items = JinjaOps.ToSequence(value);
                    return items.Count > 0 ? items[0] : JinjaUndefined.Instance;
                }

            case "last":
                {
                    var items = JinjaOps.ToSequence(value);
                    return items.Count > 0 ? items[^1] : JinjaUndefined.Instance;
                }

            case "abs":
                return value switch
                {
                    long l => Math.Abs(l),
                    double d => Math.Abs(d),
                    bool b => b ? 1L : 0L,
                    _ => throw new JinjaTypeException($"bad operand type for abs(): '{JinjaOps.TypeName(value)}'"),
                };

            case "replace":
                return JinjaOps.ToDisplayString(value).Replace(
                    JinjaOps.ToDisplayString(Arg(0)),
                    JinjaOps.ToDisplayString(Arg(1)),
                    StringComparison.Ordinal);

            case "join":
                return string.Join(
                    JinjaOps.ToDisplayString(Arg(0, string.Empty)),
                    JinjaOps.ToSequence(value).Select(JinjaOps.ToDisplayString));

            case "lower":
                return JinjaOps.ToDisplayString(value).ToLowerInvariant();

            case "upper":
                return JinjaOps.ToDisplayString(value).ToUpperInvariant();

            case "capitalize":
                {
                    var s = JinjaOps.ToDisplayString(value);
                    return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant();
                }

            case "trim":
                return JinjaOps.ToDisplayString(value).Trim();

            case "list":
                return JinjaOps.ToSequence(value).ToList();

            case "reverse":
                return JinjaOps.ToSequence(value).Reverse().ToList();

            case "sort":
                {
                    var items = JinjaOps.ToSequence(value).ToList();
                    items.Sort((a, b) => JinjaOps.Compare(a, b));
                    if (Flag("reverse"))
                    {
                        items.Reverse();
                    }

                    return items;
                }

            case "unique":
                {
                    var result = new List<object?>();
                    foreach (var item in JinjaOps.ToSequence(value))
                    {
                        if (!result.Any(x => JinjaOps.PyEquals(x, item)))
                        {
                            result.Add(item);
                        }
                    }

                    return result;
                }

            case "sum":
                {
                    var items = JinjaOps.ToSequence(value);
                    object? total = Arg(0, 0L);
                    foreach (var item in items)
                    {
                        total = JinjaOps.Add(total, item);
                    }

                    return total;
                }

            case "to_json":
                return JsonSerializer.Serialize(ToPlain(value));

            case "from_json":
                {
                    var text = JinjaOps.ToDisplayString(value);
                    try
                    {
                        using var document = JsonDocument.Parse(text);
                        return JinjaConvert.FromJson(document.RootElement);
                    }
                    catch (JsonException ex)
                    {
                        throw new JinjaRuntimeException("from_json 解析失败: " + ex.Message);
                    }
                }

            case "regex_replace":
                {
                    var pattern = JinjaOps.ToDisplayString(Arg(0));
                    var repl = JinjaOps.ToDisplayString(Arg(1));
                    return Regex.Replace(JinjaOps.ToDisplayString(value), pattern, repl);
                }

            default:
                throw new JinjaSyntaxException($"No filter named '{name}'");
        }
    }

    private static object ToInt(object? value, object? fallback, int radix)
    {
        if (value is JinjaUndefined undefined)
        {
            throw new JinjaUndefinedException($"'{undefined.Name}' is undefined");
        }

        if (value is bool b)
        {
            return b ? 1L : 0L;
        }

        if (value is long l)
        {
            return l;
        }

        if (value is double d)
        {
            return (long)d;
        }

        if (value is string s)
        {
            var text = s.Trim();
            if (radix is not (0 or 10))
            {
                if (TryParseWithRadix(text, radix, out var parsed))
                {
                    return parsed;
                }
            }
            else
            {
                if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                {
                    return parsed;
                }

                // 模板整数是任意精度，超出 long 时不要退化到 double
                if (System.Numerics.BigInteger.TryParse(
                        text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var big))
                {
                    return JinjaOps.NormalizeInteger(big);
                }

                if (radix == 0 && text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    && long.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
                {
                    return hex;
                }
            }

            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var asFloat))
            {
                return (long)asFloat;
            }

            return fallback is null ? 0L : JinjaOps.ToLong(fallback);
        }

        return fallback is null ? 0L : JinjaOps.ToLong(fallback);
    }

    private static bool TryParseWithRadix(string text, int radix, out long value)
    {
        value = 0;
        if (text.Length == 0)
        {
            return false;
        }

        var negative = text[0] == '-';
        var digits = negative ? text[1..] : text;
        try
        {
            value = Convert.ToInt64(digits, radix);
            if (negative)
            {
                value = -value;
            }

            return true;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException)
        {
            return false;
        }
    }

    private static object ToFloat(object? value, object? fallback)
    {
        if (value is JinjaUndefined undefined)
        {
            throw new JinjaUndefinedException($"'{undefined.Name}' is undefined");
        }

        return value switch
        {
            bool b => b ? 1.0 : 0.0,
            long l => (double)l,
            double d => d,
            string s when double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            string => fallback is null ? 0.0 : JinjaOps.ToDouble(fallback),
            _ => fallback is null ? 0.0 : JinjaOps.ToDouble(fallback),
        };
    }

    private static object Round(object? value, int precision, string method)
    {
        if (value is JinjaUndefined)
        {
            throw new JinjaTypeException("type Undefined doesn't define __round__ method");
        }

        if (value is long or int or bool)
        {
            var l = JinjaOps.ToLong(value);
            if (precision <= 0)
            {
                return l;
            }

            return l;
        }

        var d = JinjaOps.ToDouble(value);
        return method switch
        {
            "ceil" => Math.Ceiling(d * Math.Pow(10, precision)) / Math.Pow(10, precision),
            "floor" => Math.Floor(d * Math.Pow(10, precision)) / Math.Pow(10, precision),
            _ => Math.Round(d, precision, MidpointRounding.ToEven),
        };
    }

    private static object? ToPlain(object? value) => value switch
    {
        JinjaUndefined => null,
        JinjaDict dict => dict.Items.ToDictionary(
            i => JinjaOps.ToDisplayString(i.Key),
            i => ToPlain(i.Value)),
        System.Collections.IEnumerable e when value is not string =>
            e.Cast<object?>().Select(ToPlain).ToList(),
        _ => value,
    };
}
