using System.Globalization;
using System.Numerics;
using System.Text;

namespace MiHome.Templating;

/// <summary>Jinja 里"未定义变量"的占位符，语义对齐 Jinja2 的 <c>Undefined</c>。</summary>
public sealed class JinjaUndefined
{
    public static readonly JinjaUndefined Instance = new(string.Empty);

    public JinjaUndefined(string name) => Name = name;

    public string Name { get; }

    public override string ToString() => string.Empty;
}

/// <summary>保持插入顺序、以值语义比较键的字典，模拟模板语言的 dict。</summary>
public sealed class JinjaDict
{
    private readonly List<KeyValuePair<object?, object?>> _items = new();

    public JinjaDict()
    {
    }

    public JinjaDict(IEnumerable<KeyValuePair<object?, object?>> items)
    {
        foreach (var (k, v) in items)
        {
            Set(k, v);
        }
    }

    public int Count => _items.Count;

    public IReadOnlyList<KeyValuePair<object?, object?>> Items => _items;

    public void Set(object? key, object? value)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            if (JinjaOps.PyEquals(_items[i].Key, key))
            {
                _items[i] = new KeyValuePair<object?, object?>(_items[i].Key, value);
                return;
            }
        }

        _items.Add(new KeyValuePair<object?, object?>(key, value));
    }

    public bool TryGet(object? key, out object? value)
    {
        foreach (var item in _items)
        {
            if (JinjaOps.PyEquals(item.Key, key))
            {
                value = item.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    public bool ContainsKey(object? key) => TryGet(key, out _);

    /// <summary>按字符串键取值（模板里最常见的用法）。</summary>
    public bool TryGetString(string key, out object? value) => TryGet(key, out value);

    public object? GetString(string key) => TryGet(key, out var v) ? v : null;
}

/// <summary>Jinja 的值语义：真值、算术、比较、下标、字符串化。</summary>
public static class JinjaOps
{
    internal static readonly HashSet<string> DictMethods = new(StringComparer.Ordinal)
    {
        "get", "keys", "values", "items", "copy", "update", "pop", "setdefault", "clear",
    };

    internal static readonly HashSet<string> ListMethods = new(StringComparer.Ordinal)
    {
        "index", "count", "append", "extend", "insert", "remove", "pop", "sort", "reverse",
    };

    public static object? Normalize(object? value) => value;

    /// <summary>模板整数是任意精度：放得进 long 就用 long，否则退回 BigInteger。</summary>
    public static object NormalizeInteger(BigInteger value) =>
        value >= long.MinValue && value <= long.MaxValue
            ? (object)(long)value
            : value;

    public static BigInteger ToBigInteger(object? value) => value switch
    {
        bool b => b ? BigInteger.One : BigInteger.Zero,
        long l => l,
        int i => i,
        BigInteger big => big,
        double d => new BigInteger(d),
        _ => throw new JinjaTypeException($"无法把 {TypeName(value)} 当作整数"),
    };

    public static bool IsUndefined(object? value) => value is JinjaUndefined;

    public static bool Truthy(object? value) => value switch
    {
        null => false,
        JinjaUndefined => false,
        bool b => b,
        long l => l != 0,
        int i => i != 0,
        double d => d != 0,
        string s => s.Length > 0,
        JinjaDict d => d.Count > 0,
        System.Collections.IEnumerable e => Any(e),
        _ => true,
    };

    private static bool Any(System.Collections.IEnumerable e)
    {
        foreach (var _ in e)
        {
            return true;
        }

        return false;
    }

    public static bool IsNumber(object? value) => value is long or int or double or bool or BigInteger;

    public static double ToDouble(object? value) => value switch
    {
        bool b => b ? 1 : 0,
        long l => l,
        int i => i,
        double d => d,
        BigInteger big => (double)big,
        _ => throw new JinjaTypeException($"无法把 {TypeName(value)} 当作数字"),
    };

    public static long ToLong(object? value) => value switch
    {
        bool b => b ? 1 : 0,
        long l => l,
        int i => i,
        double d => (long)d,
        BigInteger big => (long)big > long.MaxValue ? long.MaxValue
            : (long)big < long.MinValue ? long.MinValue : (long)big,
        _ => throw new JinjaTypeException($"无法把 {TypeName(value)} 当作整数"),
    };

    public static bool IsInteger(object? value) => value is long or int or bool or BigInteger;

    /// <summary>Jinja 的 <c>str()</c>，也是输出时的字符串化规则。</summary>
    public static string ToDisplayString(object? value) => value switch
    {
        null => "None",
        JinjaUndefined => string.Empty,
        bool b => b ? "True" : "False",
        string s => s,
        long l => l.ToString(CultureInfo.InvariantCulture),
        int i => i.ToString(CultureInfo.InvariantCulture),
        BigInteger big => big.ToString(CultureInfo.InvariantCulture),
        double d => FormatDouble(d),
        JinjaDict dict => Repr(dict),
        System.Collections.IEnumerable list when value is not string => Repr(list),
        _ => value.ToString() ?? string.Empty,
    };

    /// <summary>Jinja 的 <c>repr()</c>，用于嵌套结构里的字符串加引号。</summary>
    public static string Repr(object? value) => value switch
    {
        null => "None",
        JinjaUndefined => "Undefined",
        bool b => b ? "True" : "False",
        string s => ReprString(s),
        long l => l.ToString(CultureInfo.InvariantCulture),
        int i => i.ToString(CultureInfo.InvariantCulture),
        BigInteger big => big.ToString(CultureInfo.InvariantCulture),
        double d => FormatDouble(d),
        JinjaDict dict => ReprDict(dict),
        System.Collections.IEnumerable seq => ReprList(seq),
        _ => ToDisplayString(value),
    };

    private static string ReprDict(JinjaDict dict)
    {
        var sb = new StringBuilder("{");
        for (var i = 0; i < dict.Items.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(Repr(dict.Items[i].Key)).Append(": ").Append(Repr(dict.Items[i].Value));
        }

        return sb.Append('}').ToString();
    }

    private static string ReprList(System.Collections.IEnumerable seq)
    {
        var sb = new StringBuilder("[");
        var first = true;
        foreach (var item in seq)
        {
            if (!first)
            {
                sb.Append(", ");
            }

            sb.Append(Repr(item));
            first = false;
        }

        return sb.Append(']').ToString();
    }

    private static string ReprString(string s)
    {
        var quote = s.Contains('\'') && !s.Contains('"') ? '"' : '\'';
        var sb = new StringBuilder();
        sb.Append(quote);
        foreach (var ch in s)
        {
            sb.Append(ch switch
            {
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ when ch == quote => "\\" + ch,
                _ => ch.ToString(),
            });
        }

        return sb.Append(quote).ToString();
    }

    /// <summary>对齐 Jinja 的浮点 repr：整数值带 <c>.0</c>，科学计数法用小写 e。</summary>
    private static string FormatDouble(double d)
    {
        if (double.IsNaN(d))
        {
            return "nan";
        }

        if (double.IsPositiveInfinity(d))
        {
            return "inf";
        }

        if (double.IsNegativeInfinity(d))
        {
            return "-inf";
        }

        if (d == 0 && double.IsNegative(d))
        {
            return "-0.0";
        }

        if (d == Math.Floor(d) && Math.Abs(d) < 1e16)
        {
            return ((long)d).ToString(CultureInfo.InvariantCulture) + ".0";
        }

        var text = d.ToString("R", CultureInfo.InvariantCulture);
        var exp = text.IndexOfAny(new[] { 'E', 'e' });
        if (exp < 0)
        {
            return text;
        }

        var mantissa = text[..exp];
        var exponent = int.Parse(text[(exp + 1)..], CultureInfo.InvariantCulture);
        if (!mantissa.Contains('.'))
        {
            mantissa += ".0";
        }

        var sign = exponent < 0 ? "-" : "+";
        return $"{mantissa}e{sign}{Math.Abs(exponent):00}";
    }

    public static string TypeName(object? value) => value switch
    {
        null => "NoneType",
        JinjaUndefined => "Undefined",
        bool => "bool",
        long or int or BigInteger => "int",
        double => "float",
        string => "str",
        JinjaDict => "dict",
        System.Collections.IEnumerable => "list",
        _ => value.GetType().Name,
    };

    public static bool PyEquals(object? a, object? b)
    {
        if (a is JinjaUndefined || b is JinjaUndefined)
        {
            return a is JinjaUndefined && b is JinjaUndefined;
        }

        if (a is null || b is null)
        {
            return a is null && b is null;
        }

        if (IsNumber(a) && IsNumber(b))
        {
            if (IsInteger(a) && IsInteger(b))
            {
                return ToBigInteger(a) == ToBigInteger(b);
            }

            return ToDouble(a).Equals(ToDouble(b));
        }

        if (a is string sa && b is string sb)
        {
            return string.Equals(sa, sb, StringComparison.Ordinal);
        }

        if (a is JinjaDict da && b is JinjaDict db)
        {
            if (da.Count != db.Count)
            {
                return false;
            }

            foreach (var item in da.Items)
            {
                if (!db.TryGet(item.Key, out var other) || !PyEquals(item.Value, other))
                {
                    return false;
                }
            }

            return true;
        }

        if (a is System.Collections.IEnumerable ea && b is System.Collections.IEnumerable eb
            && a is not string && b is not string)
        {
            var la = ea.Cast<object?>().ToList();
            var lb = eb.Cast<object?>().ToList();
            return la.Count == lb.Count && la.Zip(lb).All(p => PyEquals(p.First, p.Second));
        }

        return a.Equals(b);
    }

    public static int Compare(object? a, object? b)
    {
        if (IsNumber(a) && IsNumber(b))
        {
            if (IsInteger(a) && IsInteger(b))
            {
                return ToBigInteger(a).CompareTo(ToBigInteger(b));
            }

            return ToDouble(a).CompareTo(ToDouble(b));
        }

        if (a is string sa && b is string sb)
        {
            return string.CompareOrdinal(sa, sb);
        }

        if (a is System.Collections.IEnumerable la && b is System.Collections.IEnumerable lb
            && a is not string && b is not string)
        {
            var xs = la.Cast<object?>().ToList();
            var ys = lb.Cast<object?>().ToList();
            for (var i = 0; i < Math.Min(xs.Count, ys.Count); i++)
            {
                if (PyEquals(xs[i], ys[i]))
                {
                    continue;
                }

                return Compare(xs[i], ys[i]);
            }

            return xs.Count.CompareTo(ys.Count);
        }

        throw new JinjaTypeException(
            $"'{TypeName(a)}' 与 '{TypeName(b)}' 不支持比较");
    }

    public static object Add(object? a, object? b)
    {
        if (IsNumber(a) && IsNumber(b))
        {
            if (IsInteger(a) && IsInteger(b))
            {
                return NormalizeInteger(ToBigInteger(a) + ToBigInteger(b));
            }

            return ToDouble(a) + ToDouble(b);
        }

        if (a is string sa && b is string sb)
        {
            return sa + sb;
        }

        if (a is System.Collections.IList la && b is System.Collections.IList lb
            && a is not string && b is not string)
        {
            var result = new List<object?>(la.Cast<object?>());
            result.AddRange(lb.Cast<object?>());
            return result;
        }

        throw new JinjaTypeException(
            $"不支持 {TypeName(a)} + {TypeName(b)}（unsupported operand type(s) for +）");
    }

    public static object Subtract(object? a, object? b)
    {
        if (IsNumber(a) && IsNumber(b))
        {
            if (IsInteger(a) && IsInteger(b))
            {
                return NormalizeInteger(ToBigInteger(a) - ToBigInteger(b));
            }

            return ToDouble(a) - ToDouble(b);
        }

        throw new JinjaTypeException(
            $"unsupported operand type(s) for -: '{TypeName(a)}' and '{TypeName(b)}'");
    }

    public static object Multiply(object? a, object? b)
    {
        if (IsNumber(a) && IsNumber(b))
        {
            if (IsInteger(a) && IsInteger(b))
            {
                return NormalizeInteger(ToBigInteger(a) * ToBigInteger(b));
            }

            return ToDouble(a) * ToDouble(b);
        }

        if (a is string s && IsInteger(b))
        {
            return string.Concat(Enumerable.Repeat(s, (int)Math.Max(0, ToLong(b))));
        }

        if (b is string s2 && IsInteger(a))
        {
            return string.Concat(Enumerable.Repeat(s2, (int)Math.Max(0, ToLong(a))));
        }

        if (a is System.Collections.IList la && IsInteger(b))
        {
            var result = new List<object?>();
            for (var i = 0; i < ToLong(b); i++)
            {
                result.AddRange(la.Cast<object?>());
            }

            return result;
        }

        throw new JinjaTypeException(
            $"unsupported operand type(s) for *: '{TypeName(a)}' and '{TypeName(b)}'");
    }

    public static object Divide(object? a, object? b)
    {
        if (IsNumber(a) && IsNumber(b))
        {
            var divisor = ToDouble(b);
            if (divisor == 0)
            {
                throw new JinjaTypeException("division by zero");
            }

            return ToDouble(a) / divisor;
        }

        throw new JinjaTypeException(
            $"unsupported operand type(s) for /: '{TypeName(a)}' and '{TypeName(b)}'");
    }

    public static object FloorDivide(object? a, object? b)
    {
        if (IsNumber(a) && IsNumber(b))
        {
            if (IsInteger(a) && IsInteger(b))
            {
                var divisor = ToBigInteger(b);
                if (divisor.IsZero)
                {
                    throw new JinjaTypeException("integer division or modulo by zero");
                }

                return NormalizeInteger(FloorDivide(ToBigInteger(a), divisor));
            }

            var d = ToDouble(b);
            if (d == 0)
            {
                throw new JinjaTypeException("float floor division by zero");
            }

            return Math.Floor(ToDouble(a) / d);
        }

        throw new JinjaTypeException(
            $"unsupported operand type(s) for //: '{TypeName(a)}' and '{TypeName(b)}'");
    }

    /// <summary>模板语言的 <c>//</c> 向下取整，不是向零截断。</summary>
    private static BigInteger FloorDivide(BigInteger a, BigInteger b)
    {
        var quotient = BigInteger.Divide(a, b);
        var remainder = BigInteger.Remainder(a, b);
        if (!remainder.IsZero && remainder.Sign != b.Sign)
        {
            quotient -= BigInteger.One;
        }

        return quotient;
    }

    public static object Modulo(object? a, object? b)
    {
        if (IsNumber(a) && IsNumber(b))
        {
            if (IsInteger(a) && IsInteger(b))
            {
                var divisor = ToBigInteger(b);
                if (divisor.IsZero)
                {
                    throw new JinjaTypeException("integer division or modulo by zero");
                }

                var r = ToBigInteger(a) % divisor;
                return NormalizeInteger(r != 0 && r.Sign != divisor.Sign ? r + divisor : r);
            }

            var d = ToDouble(b);
            if (d == 0)
            {
                throw new JinjaTypeException("float modulo");
            }

            var rem = ToDouble(a) % d;
            return rem != 0 && ((rem < 0) != (d < 0)) ? rem + d : rem;
        }

        throw new JinjaTypeException(
            $"unsupported operand type(s) for %: '{TypeName(a)}' and '{TypeName(b)}'");
    }

    public static object Negate(object? a) => a switch
    {
        bool b => b ? -1L : 0L,
        long l => l == long.MinValue ? NormalizeInteger(-(BigInteger)l) : -l,
        BigInteger big => NormalizeInteger(-big),
        double d => -d,
        _ => throw new JinjaTypeException($"bad operand type for unary -: '{TypeName(a)}'"),
    };

    public static object Concat(object? a, object? b) =>
        ToDisplayString(a) + ToDisplayString(b);

    public static bool Contains(object? container, object? item)
    {
        switch (container)
        {
            case null:
                throw new JinjaTypeException("argument of type 'NoneType' is not iterable");
            case JinjaUndefined:
                // Undefined 参与 in 运算时不报错，直接返回 False
                return false;
            case string s:
                return s.Contains(ToDisplayString(item), StringComparison.Ordinal);
            case JinjaDict dict:
                return dict.ContainsKey(item);
            case System.Collections.IEnumerable seq:
                foreach (var x in seq)
                {
                    if (PyEquals(x, item))
                    {
                        return true;
                    }
                }

                return false;
            default:
                throw new JinjaTypeException(
                    $"argument of type '{TypeName(container)}' is not iterable");
        }
    }

    public static IReadOnlyList<object?> ToSequence(object? value) => value switch
    {
        string s => s.Select(c => (object?)c.ToString()).ToList(),
        JinjaDict dict => dict.Items.Select(i => i.Key).ToList(),
        System.Collections.IEnumerable e => e.Cast<object?>().ToList(),
        _ => throw new JinjaTypeException($"'{TypeName(value)}' is not iterable"),
    };

    /// <summary>属性访问：先按字典键，再按内置方法（Jinja 对 dict 的 <c>a.b</c> 等同 <c>a['b']</c>）。</summary>
    public static object? GetAttribute(object? target, string name)
    {
        switch (target)
        {
            case null:
                throw new JinjaTypeException("'NoneType' object has no attribute");
            case JinjaUndefined u:
                throw new JinjaUndefinedException($"'{u.Name}' is undefined");
            case JinjaDict dict:
                if (dict.TryGetString(name, out var val))
                {
                    return val;
                }

                // Jinja 里 dict.attr 取不到就是 Undefined，但 dict 自身的方法要能解析
                return DictMethods.Contains(name)
                    ? new JinjaMethod(target, name)
                    : new JinjaUndefined(name);
            case string:
                return new JinjaMethod(target, name);
            case System.Collections.IEnumerable:
                return ListMethods.Contains(name)
                    ? new JinjaMethod(target, name)
                    : new JinjaUndefined(name);
            case long:
            case int:
            case double:
            case bool:
                return new JinjaUndefined(name);
            default:
                var prop = target.GetType().GetProperty(name);
                if (prop is not null)
                {
                    return prop.GetValue(target);
                }

                return new JinjaMethod(target, name);
        }
    }

    public static object? GetItem(object? target, object? key)
    {
        switch (target)
        {
            case null:
                throw new JinjaTypeException("'NoneType' object is not subscriptable");
            case JinjaUndefined u:
                throw new JinjaUndefinedException($"'{u.Name}' is undefined");
            case JinjaDict dict:
                if (key is JinjaUndefined)
                {
                    return new JinjaUndefined(ToDisplayString(key));
                }

                if (dict.TryGet(key, out var val))
                {
                    return val;
                }

                return new JinjaUndefined(ToDisplayString(key));
            case string s:
                {
                    if (key is JinjaUndefined or null || !IsNumber(key))
                    {
                        // jinja2 的 getitem 会把"取不到"统一转成 Undefined
                        return new JinjaUndefined(ToDisplayString(key));
                    }

                    var index = NormalizeIndex(ToLong(key), s.Length);
                    if (index < 0 || index >= s.Length)
                    {
                        // jinja2 的 getitem 会把越界/缺失统一转成 Undefined
                        return new JinjaUndefined(ToDisplayString(key));
                    }

                    return s[(int)index].ToString();
                }
            case System.Collections.IList list:
                {
                    if (key is JinjaUndefined or null || !IsNumber(key))
                    {
                        return new JinjaUndefined(ToDisplayString(key));
                    }

                    var index = NormalizeIndex(ToLong(key), list.Count);
                    if (index < 0 || index >= list.Count)
                    {
                        return new JinjaUndefined(ToDisplayString(key));
                    }

                    return list[(int)index];
                }
            default:
                throw new JinjaTypeException($"'{TypeName(target)}' object is not subscriptable");
        }
    }

    public static object? Slice(object? target, long? start, long? stop, long? step)
    {
        var items = target is string str
            ? str.Select(c => (object?)c.ToString()).ToList()
            : ToSequence(target).ToList();

        var stride = step ?? 1;
        if (stride == 0)
        {
            throw new JinjaTypeException("slice step cannot be zero");
        }

        var from = start is null
            ? (stride > 0 ? 0 : items.Count - 1)
            : (int)(start < 0 ? Math.Max(0, items.Count + start.Value) : Math.Min(start.Value, items.Count));
        var to = stop is null
            ? (stride > 0 ? items.Count : -1)
            : (int)(stop < 0 ? Math.Max(-1, items.Count + stop.Value) : Math.Min(stop.Value, items.Count));

        var result = new List<object?>();
        if (stride > 0)
        {
            for (var i = from; i < to; i += (int)stride)
            {
                result.Add(items[i]);
            }
        }
        else
        {
            for (var i = from; i > to; i += (int)stride)
            {
                result.Add(items[i]);
            }
        }

        if (target is string)
        {
            return string.Concat(result.Select(ToDisplayString));
        }

        return result;
    }

    private static long NormalizeIndex(long index, int length) =>
        index < 0 ? length + index : index;

    /// <summary>被延迟解析的方法调用，例如 <c>ids.split(",")</c>、<c>props.get("k")</c>。</summary>
    public sealed class JinjaMethod
    {
        public JinjaMethod(object? target, string name)
        {
            Target = target;
            Name = name;
        }

        public object? Target { get; }

        public string Name { get; }
    }
}
