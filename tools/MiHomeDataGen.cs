// MiHomeDataGen —— 单文件 C# 脚本（.NET 10 file-based app，无需 csproj）。
//
// 把外部设备数据模块导入为本库使用的 JSON 资源，并校验生成结果。
//
// 用法：
//   dotnet run tools/MiHomeDataGen.cs -- import --source <目录> [--out <目录>]
//   dotnet run tools/MiHomeDataGen.cs -- verify [--data <目录>]
//
// 数据模块必须是纯字面量写法（字典/列表/字符串/数字/四则运算/**展开），
// 允许 set_callback_via_param_index(n) 与转换器类名作为值。

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

try
{
    Console.OutputEncoding = new UTF8Encoding(false);
}
catch (IOException)
{
    // 输出被重定向时可能无法设置编码，忽略
}

return Cli.Run(args);

/// <summary>命令行入口。</summary>
internal static class Cli
{
    private const string SpecsEntry = "MIIO_TO_MIOT_SPECS";
    private const string CustomizesEntry = "DEVICE_CUSTOMIZES";
    private const string TranslationsEntry = "TRANSLATION_LANGUAGES";
    private const string TemplatesEntry = "CUSTOM_TEMPLATES";

    private static readonly (string Module, string Entry, string Output)[] Sources =
    {
        ("miio2miot_specs.py", SpecsEntry, "miio2miot_specs.json"),
        ("device_customizes.py", CustomizesEntry, "device_customizes.json"),
        ("translation_languages.py", TranslationsEntry, "translation_languages.json"),
        ("templates.py", TemplatesEntry, "custom_templates.json"),
    };

    public static int Run(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return args.Length == 0 ? 2 : 0;
        }

        var options = ParseOptions(args.Skip(1).ToArray());

        try
        {
            return args[0] switch
            {
                "import" => Import(options),
                "verify" => Verify(options),
                _ => Fail($"未知命令 '{args[0]}'"),
            };
        }
        catch (PyParseException ex)
        {
            return Fail($"解析失败：{ex.Message}");
        }
        catch (FileNotFoundException ex)
        {
            return Fail($"找不到文件：{ex.FileName}");
        }
    }

    private static void PrintUsage()
    {
        Console.Error.WriteLine(
            """
            MiHomeDataGen —— 把外部设备数据模块导入为本库使用的 JSON 资源。

            用法:
              dotnet run tools/MiHomeDataGen.cs -- import --source <目录> [--out <目录>]
                  读取目录下的 miio2miot_specs.py / device_customizes.py /
                  translation_languages.py / templates.py，生成 4 个 JSON。
                  --out 缺省为 <仓库>/src/MiHome.Core/Data。

              dotnet run tools/MiHomeDataGen.cs -- verify [--data <目录>]
                  校验已生成的 JSON（结构、计数、非法键），可放进 CI。

            说明:
              数据模块必须是纯字面量写法（字典/列表/字符串/数字），
              允许 set_callback_via_param_index(n) 与转换器类名作为值。
            """);
    }

    private static Dictionary<string, string> ParseOptions(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            var name = arg[2..];
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                options[name] = args[++i];
            }
            else
            {
                options[name] = string.Empty;
            }
        }

        return options;
    }

    private static int Import(Dictionary<string, string> options)
    {
        if (!options.TryGetValue("source", out var source) || string.IsNullOrWhiteSpace(source))
        {
            return Fail("缺少 --source <目录>");
        }

        var sourceDir = new DirectoryInfo(source);
        if (!sourceDir.Exists)
        {
            return Fail($"目录不存在：{sourceDir.FullName}");
        }

        DirectoryInfo outDir;
        if (options.TryGetValue("out", out var custom) && !string.IsNullOrWhiteSpace(custom))
        {
            outDir = new DirectoryInfo(custom);
        }
        else
        {
            var root = FindRepoRoot();
            if (root is null)
            {
                return Fail("未找到仓库根目录（MiHome.sln），请用 --out 指定输出目录");
            }

            outDir = new DirectoryInfo(Path.Combine(root, "src", "MiHome.Core", "Data"));
        }

        outDir.Create();

        foreach (var (module, entry, output) in Sources)
        {
            var path = Path.Combine(sourceDir.FullName, module);
            if (!File.Exists(path))
            {
                Console.WriteLine($"跳过 {module}（不存在）");
                continue;
            }

            var parsed = PyModule.Parse(File.ReadAllText(path), module);
            if (!parsed.TryGet(entry, out var value))
            {
                return Fail($"{module} 里没有模块级赋值 '{entry}'");
            }

            foreach (var note in parsed.Notes)
            {
                Console.WriteLine($"  · {module}: {note}");
            }

            var json = PyJson.Serialize(value);
            var target = Path.Combine(outDir.FullName, output);
            File.WriteAllText(target, json + "\n", new UTF8Encoding(false));
            Console.WriteLine($"{output}: {json.Length / 1024.0:F1} KiB");
        }

        Console.WriteLine();
        return Verify(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["data"] = outDir.FullName,
        });
    }

    private static int Verify(Dictionary<string, string> options)
    {
        DirectoryInfo dataDir;
        if (options.TryGetValue("data", out var custom) && !string.IsNullOrWhiteSpace(custom))
        {
            dataDir = new DirectoryInfo(custom);
        }
        else
        {
            var root = FindRepoRoot();
            if (root is null)
            {
                return Fail("未找到仓库根目录（MiHome.sln），请用 --data 指定数据目录");
            }

            dataDir = new DirectoryInfo(Path.Combine(root, "src", "MiHome.Core", "Data"));
        }

        if (!dataDir.Exists)
        {
            return Fail($"数据目录不存在：{dataDir.FullName}");
        }

        var problems = new List<string>();

        var specs = LoadObject(Path.Combine(dataDir.FullName, "miio2miot_specs.json"), problems);
        if (specs is not null)
        {
            var aliases = 0;
            var extends = 0;
            var mappings = 0;
            foreach (var pair in specs)
            {
                if (pair.Value is JsonValue value && value.TryGetValue<string>(out _))
                {
                    aliases++;
                    continue;
                }

                if (pair.Value is not JsonObject config)
                {
                    problems.Add($"miio2miot: 型号 '{pair.Key}' 既不是别名也不是配置对象");
                    continue;
                }

                if (config.ContainsKey("extend_model"))
                {
                    extends++;
                }

                if (config["miio_specs"] is JsonObject miioSpecs)
                {
                    mappings += miioSpecs.Count;
                }
            }

            Console.WriteLine(
                $"miio2miot_specs      {specs.Count,4} 个型号（{aliases} 别名 / {extends} 继承），{mappings} 条映射");
        }

        var customizes = LoadObject(Path.Combine(dataDir.FullName, "device_customizes.json"), problems);
        if (customizes is not null)
        {
            Console.WriteLine($"device_customizes    {customizes.Count,4} 个型号定制");
        }

        var translations = LoadObject(Path.Combine(dataDir.FullName, "translation_languages.json"), problems);
        if (translations is not null)
        {
            var entries = 0;
            foreach (var language in translations)
            {
                if (language.Value is JsonObject scopes)
                {
                    foreach (var scope in scopes)
                    {
                        if (scope.Value is JsonObject terms)
                        {
                            entries += terms.Count;
                        }
                    }
                }
            }

            Console.WriteLine($"translation_languages {translations.Count,4} 种语言，{entries} 条词条");
        }

        var templates = LoadObject(Path.Combine(dataDir.FullName, "custom_templates.json"), problems);
        if (templates is not null)
        {
            Console.WriteLine($"custom_templates     {templates.Count,4} 个具名模板");
        }

        foreach (var problem in problems)
        {
            Console.WriteLine($"  ! {problem}");
        }

        if (problems.Count > 0)
        {
            Console.WriteLine($"校验失败：{problems.Count} 个问题");
            return 1;
        }

        Console.WriteLine("校验通过");
        return 0;
    }

    private static JsonObject? LoadObject(string path, List<string> problems)
    {
        if (!File.Exists(path))
        {
            problems.Add($"缺少 {Path.GetFileName(path)}");
            return null;
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(File.ReadAllText(path));
        }
        catch (JsonException ex)
        {
            problems.Add($"{Path.GetFileName(path)} 不是合法 JSON：{ex.Message}");
            return null;
        }

        if (node is not JsonObject obj)
        {
            problems.Add($"{Path.GetFileName(path)} 顶层不是对象");
            return null;
        }

        return obj;
    }

    /// <summary>
    /// 定位仓库根目录。脚本由 <c>dotnet run</c> 运行时程序集位于临时产物目录，
    /// 所以优先从当前工作目录向上找，再退化到程序集位置；都找不到就返回 null。
    /// </summary>
    private static string? FindRepoRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "MiHome.sln")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }
        }

        return null;
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}

/// <summary>字典里的一项：普通键值，或 <c>**other</c> 展开。</summary>
internal abstract record PyDictEntry;

internal sealed record PyDictItem(object? Key, object? Value) : PyDictEntry;

internal sealed record PyDictSpread(object? Value) : PyDictEntry;

/// <summary>有序字典（保留插入顺序，支持 <c>**other</c> 展开）。键按值语义比较。</summary>
internal sealed class PyDict
{
    private readonly List<PyDictEntry> _entries = new();

    /// <summary>键值对数量（不含未展开的 <c>**</c>）。</summary>
    public int Count => _entries.OfType<PyDictItem>().Count();

    /// <summary>按书写顺序的全部条目。</summary>
    public IReadOnlyList<PyDictEntry> Entries => _entries;

    /// <summary>全部键值对（展开项已内联）。</summary>
    public IEnumerable<PyDictItem> Items => _entries.OfType<PyDictItem>();

    public void Set(object? key, object? value)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            if (_entries[i] is PyDictItem item && PyOps.SameKey(item.Key, key))
            {
                _entries[i] = new PyDictItem(key, value);
                return;
            }
        }

        _entries.Add(new PyDictItem(key, value));
    }

    public void AddSpread(object? value) => _entries.Add(new PyDictSpread(value));

    public bool TryGet(object? key, out object? value)
    {
        foreach (var item in Items)
        {
            if (PyOps.SameKey(item.Key, key))
            {
                value = item.Value;
                return true;
            }
        }

        value = null;
        return false;
    }
}

/// <summary>列表。</summary>
internal sealed class PyList
{
    public List<object?> Items { get; } = new();
}

/// <summary>元组。</summary>
internal sealed class PyTuple
{
    public List<object?> Items { get; } = new();
}

/// <summary>集合。</summary>
internal sealed class PySet
{
    public List<object?> Items { get; } = new();
}

/// <summary>尚未解析的名字（模块级常量引用）。</summary>
internal sealed record PyName(string Id);

/// <summary>对某个名字的调用。只有少数工厂函数会被识别。</summary>
internal sealed record PyCall(string Name, List<object?> Args);

/// <summary>引用了一个转换器类，用来表达"用哪个转换器"。</summary>
internal sealed record PyClassRef(string Name);

/// <summary>引用了一个回调工厂，附带创建时传入的位置参数。</summary>
internal sealed record PyCallbackRef(string Name, List<object?> Args);

/// <summary>下标访问，仅在别名展开推导式里出现。</summary>
internal sealed record PySubscript(object? Target, object? Key);

/// <summary>值语义上的辅助操作。</summary>
internal static class PyOps
{
    public static bool SameKey(object? a, object? b)
    {
        if (a is null || b is null)
        {
            return a is null && b is null;
        }

        if (IsNumber(a) && IsNumber(b))
        {
            return ToDouble(a).Equals(ToDouble(b));
        }

        return a.GetType() == b.GetType() && a.Equals(b);
    }

    public static bool IsNumber(object? value) =>
        value is long or int or double or BigInteger or float or decimal;

    public static bool IsIntegral(object? value) =>
        value is long or int or BigInteger;

    public static double ToDouble(object? value) => value switch
    {
        BigInteger big => (double)big,
        long l => l,
        int i => i,
        double d => d,
        float f => f,
        decimal m => (double)m,
        _ => throw new PyParseException($"不是数值：{value ?? "None"}"),
    };

    public static BigInteger ToInteger(object? value) => value switch
    {
        BigInteger big => big,
        long l => l,
        int i => i,
        bool b => b ? BigInteger.One : BigInteger.Zero,
        _ => throw new PyParseException($"不是整数：{value ?? "None"}"),
    };

    /// <summary>把整数收敛成 long（放不下时保留 BigInteger）。</summary>
    public static object Normalize(BigInteger value) =>
        value >= long.MinValue && value <= long.MaxValue ? (object)(long)value : value;

    public static string ToInvariantString(object? value) => value switch
    {
        null => "None",
        bool b => b ? "True" : "False",
        BigInteger big => big.ToString(CultureInfo.InvariantCulture),
        long l => l.ToString(CultureInfo.InvariantCulture),
        int i => i.ToString(CultureInfo.InvariantCulture),
        double d => FormatDouble(d),
        string s => s,
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    /// <summary>按最短往返表示输出浮点，并对齐小写指数写法（如 <c>1e-05</c>）。</summary>
    public static string FormatDouble(double d)
    {
        if (double.IsNaN(d))
        {
            return "nan";
        }

        if (double.IsInfinity(d))
        {
            return d > 0 ? "inf" : "-inf";
        }

        var text = d.ToString("R", CultureInfo.InvariantCulture);
        var exponentAt = text.IndexOfAny(new[] { 'E', 'e' });
        if (exponentAt < 0)
        {
            return text.Contains('.') ? text : text + ".0";
        }

        var mantissa = text[..exponentAt];
        var exponent = int.Parse(text[(exponentAt + 1)..], CultureInfo.InvariantCulture);
        var sign = exponent < 0 ? "-" : string.Empty;
        var digits = Math.Abs(exponent).ToString(CultureInfo.InvariantCulture);
        if (digits.Length < 2)
        {
            digits = "0" + digits;
        }

        return $"{mantissa}e{sign}{digits}";
    }
}

/// <summary>数据字面量不合法或超出支持范围时抛出。</summary>
internal sealed class PyParseException : Exception
{
    public PyParseException(string message) : base(message)
    {
    }
}

/// <summary>
/// 把值树写成 JSON。输出格式刻意与设备数据模块的既有序列化结果保持一致：
/// 紧凑、键按 Unicode 码位升序、非 ASCII 原样输出。
/// </summary>
internal static class PyJson
{
    public static string Serialize(object? value)
    {
        var builder = new StringBuilder();
        Write(builder, value);
        return builder.ToString();
    }

    private static void Write(StringBuilder builder, object? value)
    {
        switch (value)
        {
            case null:
                builder.Append("null");
                return;

            case bool flag:
                builder.Append(flag ? "true" : "false");
                return;

            case string text:
                WriteString(builder, text);
                return;

            case BigInteger big:
                builder.Append(big.ToString(CultureInfo.InvariantCulture));
                return;

            case long l:
                builder.Append(l.ToString(CultureInfo.InvariantCulture));
                return;

            case int i:
                builder.Append(i.ToString(CultureInfo.InvariantCulture));
                return;

            case double d:
                builder.Append(PyOps.FormatDouble(d));
                return;

            case PyDict dict:
                WriteDict(builder, dict);
                return;

            case PyList list:
                WriteSequence(builder, list.Items);
                return;

            case PyTuple tuple:
                builder.Append("{\"__tuple__\":");
                WriteSequence(builder, tuple.Items);
                builder.Append('}');
                return;

            case PySet set:
                builder.Append("{\"__set__\":");
                WriteSequence(builder, set.Items
                    .OrderBy(x => PyOps.ToInvariantString(x), CodePointComparer.Instance)
                    .ToList());
                builder.Append('}');
                return;

            case PyClassRef classRef:
                builder.Append("{\"__class__\":");
                WriteString(builder, classRef.Name);
                builder.Append('}');
                return;

            case PyCallbackRef callback:
                builder.Append('{');

                // 键按码位升序，"__args__" 排在 "__callback__" 之前
                builder.Append("\"__args__\":");
                WriteSequence(builder, callback.Args);
                builder.Append(",\"__callback__\":");
                WriteString(builder, callback.Name);
                builder.Append('}');
                return;

            case PyName name:
                throw new PyParseException($"序列化时仍有未解析的名字 '{name.Id}'");

            case PyCall call:
                throw new PyParseException($"序列化时不支持的调用 '{call.Name}(...)'");

            case PySubscript:
                throw new PyParseException("序列化时仍有未解析的下标访问");

            default:
                throw new PyParseException($"无法序列化的类型 {value.GetType().Name}");
        }
    }

    private static void WriteDict(StringBuilder builder, PyDict dict)
    {
        if (dict.Entries.Any(entry => entry is PyDictSpread))
        {
            throw new PyParseException("序列化时仍有未展开的 ** 条目");
        }

        var items = dict.Items
            .OrderBy(item => KeyText(item.Key), CodePointComparer.Instance)
            .ToList();

        builder.Append('{');
        for (var i = 0; i < items.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(',');
            }

            WriteString(builder, KeyText(items[i].Key));
            builder.Append(':');
            Write(builder, items[i].Value);
        }

        builder.Append('}');
    }

    private static void WriteSequence(StringBuilder builder, IReadOnlyList<object?> items)
    {
        builder.Append('[');
        for (var i = 0; i < items.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(',');
            }

            Write(builder, items[i]);
        }

        builder.Append(']');
    }

    private static string KeyText(object? key) => key switch
    {
        null => "null",
        bool flag => flag ? "true" : "false",
        string text => text,
        _ => PyOps.ToInvariantString(key),
    };

    private static void WriteString(StringBuilder builder, string text)
    {
        builder.Append('"');
        foreach (var c in text)
        {
            switch (c)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                case '\b': builder.Append("\\b"); break;
                case '\f': builder.Append("\\f"); break;
                default:
                    if (c < 0x20)
                    {
                        builder.Append("\\u");
                        builder.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        builder.Append('"');
    }

    /// <summary>按 Unicode 码位比较，与数据模块的字符串排序一致（代理对不会比错）。</summary>
    private sealed class CodePointComparer : IComparer<string>
    {
        public static readonly CodePointComparer Instance = new();

        public int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (x is null)
            {
                return -1;
            }

            if (y is null)
            {
                return 1;
            }

            var left = CodePoints(x).GetEnumerator();
            var right = CodePoints(y).GetEnumerator();

            while (true)
            {
                var hasLeft = left.MoveNext();
                var hasRight = right.MoveNext();

                if (!hasLeft || !hasRight)
                {
                    return hasLeft == hasRight ? 0 : hasLeft ? 1 : -1;
                }

                var diff = left.Current.CompareTo(right.Current);
                if (diff != 0)
                {
                    return diff;
                }
            }
        }

        private static IEnumerable<int> CodePoints(string text)
        {
            for (var i = 0; i < text.Length; i++)
            {
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    yield return char.ConvertToUtf32(text[i], text[i + 1]);
                    i++;
                }
                else
                {
                    yield return text[i];
                }
            }
        }
    }
}

internal enum PyTokenKind
{
    Name,
    Number,
    String,
    Operator,
    NewLine,
    End,
}

internal readonly struct PyToken
{
    public PyTokenKind Kind { get; init; }

    /// <summary>名字或运算符的原文；字符串为解码后的内容。</summary>
    public string Text { get; init; }

    /// <summary>数字字面量的值（long / BigInteger / double）。</summary>
    public object? Number { get; init; }

    /// <summary>字符串是否由三引号书写（用于识别"三引号当注释"的写法）。</summary>
    public bool TripleQuoted { get; init; }

    public int Line { get; init; }

    public int Column { get; init; }

    public override string ToString() =>
        $"{Kind}({(Kind == PyTokenKind.String ? "\"" + Text + "\"" : Text)}) @{Line}:{Column}";
}

/// <summary>
/// 字面量词法器。只覆盖数据表实际用到的语法：注释、换行、标识符（含字符串前缀）、
/// 数字、字符串（单/双/三引号、原始字符串）、少量运算符。
/// </summary>
internal sealed class PyLexer
{
    private static readonly char[] OperatorChars =
    {
        '{', '}', '[', ']', '(', ')', ',', ':', '=', '.', '+', '-', '*', '/', '%', ';',
        // 下面这些只为了让词法分析能安全跳过数据文件里夹带的普通代码
        '<', '>', '!', '&', '|', '^', '~', '@',
    };

    private readonly string _text;
    private int _pos;
    private int _line = 1;
    private int _lineStart;

    private PyLexer(string text) => _text = text;

    public static List<PyToken> Tokenize(string text)
    {
        var lexer = new PyLexer(text);
        return lexer.Run();
    }

    private int Column => _pos - _lineStart + 1;

    private bool AtEnd => _pos >= _text.Length;

    private char Current => _text[_pos];

    private char Peek(int offset) => _pos + offset < _text.Length ? _text[_pos + offset] : '\0';

    private List<PyToken> Run()
    {
        var tokens = new List<PyToken>();

        while (!AtEnd)
        {
            var c = Current;

            if (c == '\r')
            {
                _pos++;
                continue;
            }

            if (c == '\n')
            {
                tokens.Add(new PyToken { Kind = PyTokenKind.NewLine, Text = "\n", Line = _line, Column = Column });
                _pos++;
                _line++;
                _lineStart = _pos;
                continue;
            }

            if (c is ' ' or '\t' or '\f' or '\v')
            {
                _pos++;
                continue;
            }

            if (c == '#')
            {
                while (!AtEnd && Current != '\n')
                {
                    _pos++;
                }

                continue;
            }

            // 反斜杠续行
            if (c == '\\' && Peek(1) == '\n')
            {
                _pos += 2;
                _line++;
                _lineStart = _pos;
                continue;
            }

            if (c == '\\' && Peek(1) == '\r' && Peek(2) == '\n')
            {
                _pos += 3;
                _line++;
                _lineStart = _pos;
                continue;
            }

            if (char.IsDigit(c) || (c == '.' && char.IsDigit(Peek(1))))
            {
                tokens.Add(ReadNumber());
                continue;
            }

            if (IsIdentStart(c))
            {
                tokens.Add(ReadNameOrString());
                continue;
            }

            // 不带前缀的字符串字面量
            if (c is '\'' or '"')
            {
                tokens.Add(ReadString(rawString: false, _line, Column));
                continue;
            }

            if (Array.IndexOf(OperatorChars, c) >= 0)
            {
                tokens.Add(new PyToken
                {
                    Kind = PyTokenKind.Operator,
                    Text = c.ToString(),
                    Line = _line,
                    Column = Column,
                });
                _pos++;
                continue;
            }

            throw Error($"无法识别的字符 '{c}'");
        }

        tokens.Add(new PyToken { Kind = PyTokenKind.End, Text = "<eof>", Line = _line, Column = Column });
        return tokens;
    }

    private static bool IsIdentStart(char c) => char.IsLetter(c) || c == '_';

    private static bool IsIdentPart(char c) => char.IsLetterOrDigit(c) || c == '_';

    private PyToken ReadNumber()
    {
        var start = _pos;
        var line = _line;
        var column = Column;

        // 十六进制
        if (Current == '0' && (Peek(1) is 'x' or 'X'))
        {
            _pos += 2;
            while (!AtEnd && (Uri.IsHexDigit(Current) || Current == '_'))
            {
                _pos++;
            }

            var hex = _text[start.._pos].Replace("_", string.Empty, StringComparison.Ordinal);

            // HexNumber 会把最高位当符号位（"ff" -> -1），补一个前导 0 强制按正数解析
            var hexValue = BigInteger.Parse("0" + hex[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return new PyToken
            {
                Kind = PyTokenKind.Number,
                Text = hex,
                Number = PyOps.Normalize(hexValue),
                Line = line,
                Column = column,
            };
        }

        var isFloat = false;
        while (!AtEnd && (char.IsDigit(Current) || Current == '_'))
        {
            _pos++;
        }

        if (!AtEnd && Current == '.')
        {
            isFloat = true;
            _pos++;
            while (!AtEnd && (char.IsDigit(Current) || Current == '_'))
            {
                _pos++;
            }
        }

        if (!AtEnd && (Current is 'e' or 'E'))
        {
            var save = _pos;
            _pos++;
            if (!AtEnd && (Current is '+' or '-'))
            {
                _pos++;
            }

            if (!AtEnd && char.IsDigit(Current))
            {
                isFloat = true;
                while (!AtEnd && char.IsDigit(Current))
                {
                    _pos++;
                }
            }
            else
            {
                _pos = save;
            }
        }

        if (!AtEnd && (Current is 'j' or 'J'))
        {
            throw Error("不支持复数");
        }

        var raw = _text[start.._pos].Replace("_", string.Empty, StringComparison.Ordinal);
        object value;
        if (isFloat)
        {
            value = double.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        else
        {
            value = PyOps.Normalize(BigInteger.Parse(raw, CultureInfo.InvariantCulture));
        }

        return new PyToken
        {
            Kind = PyTokenKind.Number,
            Text = raw,
            Number = value,
            Line = line,
            Column = column,
        };
    }

    private PyToken ReadNameOrString()
    {
        var start = _pos;
        var line = _line;
        var column = Column;

        while (!AtEnd && IsIdentPart(Current))
        {
            _pos++;
        }

        var word = _text[start.._pos];

        if (!AtEnd && (Current is '\'' or '"'))
        {
            var raw = word.Length == 1 && word is "r" or "R" or "b" or "B" or "u" or "U" or "f" or "F";
            var pair = word.Length == 2 && word.ToLowerInvariant() is "rb" or "br" or "rf" or "fr";

            if (!raw && !pair)
            {
                throw Error($"无法识别的字符串前缀 '{word}'");
            }

            if (word.ToLowerInvariant().Contains('f'))
            {
                throw Error("不支持 f-string");
            }

            return ReadString(rawString: word.ToLowerInvariant().Contains('r'), line, column);
        }

        return new PyToken
        {
            Kind = PyTokenKind.Name,
            Text = word,
            Line = line,
            Column = column,
        };
    }

    private PyToken ReadString(bool rawString, int line, int column)
    {
        var quote = Current;
        var triple = Peek(1) == quote && Peek(2) == quote;
        _pos += triple ? 3 : 1;

        var builder = new StringBuilder();

        while (true)
        {
            if (AtEnd)
            {
                throw Error("字符串未闭合");
            }

            var c = Current;

            if (c == quote)
            {
                if (!triple)
                {
                    _pos++;
                    break;
                }

                if (Peek(1) == quote && Peek(2) == quote)
                {
                    _pos += 3;
                    break;
                }

                builder.Append(c);
                _pos++;
                continue;
            }

            if (c == '\\')
            {
                if (rawString)
                {
                    // 原始字符串里反斜杠不转义，但会阻止引号闭合
                    builder.Append(c);
                    _pos++;
                    if (!AtEnd)
                    {
                        builder.Append(Current);
                        if (Current == '\n')
                        {
                            _line++;
                            _lineStart = _pos + 1;
                        }

                        _pos++;
                    }

                    continue;
                }

                DecodeEscape(builder);
                continue;
            }

            if (c == '\n')
            {
                if (!triple)
                {
                    throw Error("单引号字符串不能跨行");
                }

                _line++;
                _lineStart = _pos + 1;
            }

            builder.Append(c);
            _pos++;
        }

        return new PyToken
        {
            Kind = PyTokenKind.String,
            Text = builder.ToString(),
            TripleQuoted = triple,
            Line = line,
            Column = column,
        };
    }

    private void DecodeEscape(StringBuilder builder)
    {
        _pos++; // 跳过反斜杠
        if (AtEnd)
        {
            builder.Append('\\');
            return;
        }

        var c = Current;
        _pos++;

        switch (c)
        {
            case '\n':
                _line++;
                _lineStart = _pos;
                return;
            case '\\': builder.Append('\\'); return;
            case '\'': builder.Append('\''); return;
            case '"': builder.Append('"'); return;
            case 'a': builder.Append('\a'); return;
            case 'b': builder.Append('\b'); return;
            case 'f': builder.Append('\f'); return;
            case 'n': builder.Append('\n'); return;
            case 'r': builder.Append('\r'); return;
            case 't': builder.Append('\t'); return;
            case 'v': builder.Append('\v'); return;
            case 'x':
                builder.Append((char)ReadHex(2));
                return;
            case 'u':
                builder.Append((char)ReadHex(4));
                return;
            case 'U':
                builder.Append(char.ConvertFromUtf32(ReadHex(8)));
                return;
            case 'N':
                throw Error("不支持 \\N{...} 转义");
            default:
                if (c is >= '0' and <= '7')
                {
                    var value = c - '0';
                    for (var i = 0; i < 2 && !AtEnd && Current is >= '0' and <= '7'; i++)
                    {
                        value = (value * 8) + (Current - '0');
                        _pos++;
                    }

                    builder.Append((char)value);
                    return;
                }

                // 未知转义：保留反斜杠
                builder.Append('\\');
                builder.Append(c);
                return;
        }
    }

    private int ReadHex(int digits)
    {
        var value = 0;
        for (var i = 0; i < digits; i++)
        {
            if (AtEnd || !Uri.IsHexDigit(Current))
            {
                throw Error("\\x / \\u 转义位数不足");
            }

            value = (value * 16) + Convert.ToInt32(Current.ToString(), 16);
            _pos++;
        }

        return value;
    }

    private PyParseException Error(string message) =>
        new($"{message}（第 {_line} 行第 {Column} 列）");
}

/// <summary>字面量表达式解析器。支持字典/列表/元组/集合、字符串隐式拼接、四则运算、名字与调用。</summary>
internal sealed partial class PyParser
{
    private readonly List<PyToken> _tokens;
    private readonly List<string> _notes;
    private int _index;
    private int _depth;

    public PyParser(List<PyToken> tokens, int index, List<string> notes)
    {
        _tokens = tokens;
        _index = index;
        _notes = notes;
    }

    public int Index => _index;

    public PyToken Current => Peek(0);

    public void EnterBracket() => _depth++;

    public void LeaveBracket() => _depth--;

    public PyToken Peek(int offset)
    {
        var i = _index;
        var seen = 0;
        while (true)
        {
            while (_depth > 0 && i < _tokens.Count - 1 && _tokens[i].Kind == PyTokenKind.NewLine)
            {
                i++;
            }

            if (seen == offset || i >= _tokens.Count - 1)
            {
                return _tokens[i];
            }

            i++;
            seen++;
        }
    }

    public PyToken Take()
    {
        while (_depth > 0 && _tokens[_index].Kind == PyTokenKind.NewLine)
        {
            _index++;
        }

        return _tokens[_index++];
    }

    public void ExpectOperator(string text)
    {
        var token = Take();
        if (token.Kind != PyTokenKind.Operator || token.Text != text)
        {
            throw Error($"期望 '{text}'，实际 {token}");
        }
    }

    public string ExpectName(string? text = null)
    {
        var token = Take();
        if (token.Kind != PyTokenKind.Name || (text is not null && token.Text != text))
        {
            throw Error($"期望名字 {text ?? "<任意>"}，实际 {token}");
        }

        return token.Text;
    }

    public bool TryConsumeOperator(string text)
    {
        if (Current.Kind == PyTokenKind.Operator && Current.Text == text)
        {
            Take();
            return true;
        }

        return false;
    }

    public bool TryConsumeName(string text)
    {
        if (Current.Kind == PyTokenKind.Name && Current.Text == text)
        {
            Take();
            return true;
        }

        return false;
    }

    public object? ParseExpression()
    {
        var left = ParseTerm();
        while (Current.Kind == PyTokenKind.Operator && Current.Text is "+" or "-")
        {
            var op = Take().Text;
            var right = ParseTerm();
            left = Binary(op, left, right);
        }

        return left;
    }

    private object? ParseTerm()
    {
        var left = ParseUnary();
        while (Current.Kind == PyTokenKind.Operator && Current.Text is "*" or "/" or "%")
        {
            var op = Take().Text;
            var right = ParseUnary();
            left = Binary(op, left, right);
        }

        return left;
    }

    private object? ParseUnary()
    {
        if (Current.Kind == PyTokenKind.Operator && Current.Text is "-" or "+")
        {
            var op = Take().Text;
            var operand = ParseUnary();
            if (op == "+")
            {
                return operand;
            }

            return operand switch
            {
                BigInteger big => PyOps.Normalize(-big),
                long l => l == long.MinValue ? (object)(-new BigInteger(l)) : (object)(-l),
                double d => -d,
                _ => throw Error("一元负号只能用于数字"),
            };
        }

        return ParseAtom();
    }

    private object? ParseAtom()
    {
        var token = Current;

        switch (token.Kind)
        {
            case PyTokenKind.Number:
                Take();
                return token.Number;

            case PyTokenKind.String:
                return ParseStrings();

            case PyTokenKind.Operator when token.Text == "{":
                return ParseDictOrSet();

            case PyTokenKind.Operator when token.Text == "[":
                return ParseList();

            case PyTokenKind.Operator when token.Text == "(":
                return ParseParen();

            case PyTokenKind.Name:
                Take();
                return token.Text switch
                {
                    "True" => true,
                    "False" => false,
                    "None" => null,
                    _ => ParseNameTail(token.Text),
                };

            default:
                throw Error($"无法解析的记号 {token}");
        }
    }

    private object? ParseNameTail(string name)
    {
        if (Current.Kind == PyTokenKind.Operator && Current.Text == "(")
        {
            Take();
            EnterBracket();
            var args = new List<object?>();
            if (!TryConsumeOperator(")"))
            {
                do
                {
                    args.Add(ParseExpression());
                }
                while (TryConsumeOperator(","));

                ExpectOperator(")");
            }
            else
            {
                LeaveBracket();
                return FinishCall(name, args);
            }

            LeaveBracket();
            return FinishCall(name, args);
        }

        if (Current.Kind == PyTokenKind.Operator && Current.Text == "[")
        {
            Take();
            EnterBracket();
            var key = ParseExpression();
            ExpectOperator("]");
            LeaveBracket();
            return new PySubscript(new PyName(name), key);
        }

        return new PyName(name);
    }

    private object? FinishCall(string name, List<object?> args) =>
        name == "set_callback_via_param_index"
            ? new PyCallbackRef(name, args)
            : new PyCall(name, args);

    private object? ParseStrings()
    {
        var parts = new List<PyToken>();
        while (Current.Kind == PyTokenKind.String)
        {
            parts.Add(Take());
        }

        if (parts.Count == 1)
        {
            return parts[0].Text;
        }

        // 数据文件里有一种"用三引号字符串当注释"的写法：
        //     """ 说明文字 """  'without_props'
        // 相邻字符串会隐式拼接成一个键，这里按作者本意把三引号部分当注释丢弃。
        var last = parts[^1];
        var hasTriple = parts.Take(parts.Count - 1).Any(p => p.TripleQuoted);
        if (hasTriple && !last.TripleQuoted && IdentifierLike().IsMatch(last.Text))
        {
            _notes.Add($"把三引号注释片段并入键：'{last.Text}'");
            return last.Text;
        }

        return string.Concat(parts.Select(p => p.Text));
    }

    private object? ParseDictOrSet()
    {
        ExpectOperator("{");
        EnterBracket();

        if (TryConsumeOperator("}"))
        {
            LeaveBracket();
            return new PyDict();
        }

        // 以 **other 开头的一定是字典
        if (IsDoubleStar())
        {
            var spread = new PyDict();
            AddDictEntry(spread);
            while (TryConsumeOperator(","))
            {
                if (Current.Kind == PyTokenKind.Operator && Current.Text == "}")
                {
                    break;
                }

                AddDictEntry(spread);
            }

            ExpectOperator("}");
            LeaveBracket();
            return spread;
        }

        var first = ParseExpression();

        if (Current.Kind == PyTokenKind.Name && Current.Text == "for")
        {
            throw Error("推导式只能出现在名称.update(...) 语句里");
        }

        if (TryConsumeOperator(":"))
        {
            var dict = new PyDict();
            dict.Set(first, ParseExpression());

            while (TryConsumeOperator(","))
            {
                if (Current.Kind == PyTokenKind.Operator && Current.Text == "}")
                {
                    break;
                }

                AddDictEntry(dict);
            }

            ExpectOperator("}");
            LeaveBracket();
            return dict;
        }

        var set = new PySet();
        set.Items.Add(first);
        while (TryConsumeOperator(","))
        {
            if (Current.Kind == PyTokenKind.Operator && Current.Text == "}")
            {
                break;
            }

            set.Items.Add(ParseExpression());
        }

        ExpectOperator("}");
        LeaveBracket();
        return set;
    }

    private void AddDictEntry(PyDict dict)
    {
        if (IsDoubleStar())
        {
            Take();
            Take();
            dict.AddSpread(ParseExpression());
            return;
        }

        var key = ParseExpression();
        ExpectOperator(":");
        dict.Set(key, ParseExpression());
    }

    private bool IsDoubleStar() =>
        Current.Kind == PyTokenKind.Operator && Current.Text == "*"
        && Peek(1).Kind == PyTokenKind.Operator && Peek(1).Text == "*";

    private object? ParseList()
    {
        ExpectOperator("[");
        EnterBracket();
        var list = new PyList();
        while (!TryConsumeOperator("]"))
        {
            list.Items.Add(ParseExpression());
            if (!TryConsumeOperator(","))
            {
                ExpectOperator("]");
                break;
            }
        }

        LeaveBracket();
        return list;
    }

    private object? ParseParen()
    {
        ExpectOperator("(");
        EnterBracket();

        if (TryConsumeOperator(")"))
        {
            LeaveBracket();
            return new PyTuple();
        }

        var first = ParseExpression();
        if (TryConsumeOperator(")"))
        {
            LeaveBracket();
            return first;
        }

        var tuple = new PyTuple();
        tuple.Items.Add(first);
        while (TryConsumeOperator(","))
        {
            if (Current.Kind == PyTokenKind.Operator && Current.Text == ")")
            {
                break;
            }

            tuple.Items.Add(ParseExpression());
        }

        ExpectOperator(")");
        LeaveBracket();
        return tuple;
    }

    private static object? Binary(string op, object? left, object? right)
    {
        switch (op)
        {
            case "+":
                if (left is string s1 && right is string s2)
                {
                    return s1 + s2;
                }

                if (left is PyList l1 && right is PyList l2)
                {
                    var merged = new PyList();
                    merged.Items.AddRange(l1.Items);
                    merged.Items.AddRange(l2.Items);
                    return merged;
                }

                if (PyOps.IsIntegral(left) && PyOps.IsIntegral(right))
                {
                    return PyOps.Normalize(PyOps.ToInteger(left) + PyOps.ToInteger(right));
                }

                return PyOps.ToDouble(left) + PyOps.ToDouble(right);

            case "-":
                if (PyOps.IsIntegral(left) && PyOps.IsIntegral(right))
                {
                    return PyOps.Normalize(PyOps.ToInteger(left) - PyOps.ToInteger(right));
                }

                return PyOps.ToDouble(left) - PyOps.ToDouble(right);

            case "*":
                if (left is string text && PyOps.IsIntegral(right))
                {
                    var times = (int)PyOps.ToInteger(right);
                    return times <= 0 ? string.Empty : string.Concat(Enumerable.Repeat(text, times));
                }

                if (PyOps.IsIntegral(left) && PyOps.IsIntegral(right))
                {
                    return PyOps.Normalize(PyOps.ToInteger(left) * PyOps.ToInteger(right));
                }

                return PyOps.ToDouble(left) * PyOps.ToDouble(right);

            case "/":
                return PyOps.ToDouble(left) / PyOps.ToDouble(right);

            case "%":
                if (PyOps.IsIntegral(left) && PyOps.IsIntegral(right))
                {
                    var divisor = PyOps.ToInteger(right);
                    var remainder = PyOps.ToInteger(left) % divisor;
                    if (!remainder.IsZero && remainder.Sign != divisor.Sign)
                    {
                        remainder += divisor;
                    }

                    return PyOps.Normalize(remainder);
                }

                var a = PyOps.ToDouble(left);
                var b = PyOps.ToDouble(right);
                var mod = a - (Math.Floor(a / b) * b);
                return mod;

            default:
                throw new PyParseException($"不支持的运算符 '{op}'");
        }
    }

    private PyParseException Error(string message) =>
        new($"{message}（第 {Current.Line} 行第 {Current.Column} 列）");

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex IdentifierLike();
}

/// <summary>
/// 把一个数据模块解析成值树。
/// 只关心模块级赋值语句，函数/导入/调用语句会被跳过；
/// 另外识别 <c>名称.update({...推导式...})</c> 这种"批量建别名"的写法。
/// </summary>
internal sealed class PyModule
{
    private readonly Dictionary<string, object?> _nodes = new(StringComparer.Ordinal);
    private readonly List<string> _order = new();
    private readonly Dictionary<string, object?> _resolved = new(StringComparer.Ordinal);
    private readonly HashSet<string> _resolving = new(StringComparer.Ordinal);
    private readonly List<UpdateStatement> _updates = new();
    private readonly List<string> _notes = new();

    private PyModule(string fileName) => FileName = fileName;

    public string FileName { get; }

    /// <summary>解析过程中做过的规范化（便于人工核对）。</summary>
    public IReadOnlyList<string> Notes => _notes;

    /// <summary>模块里所有模块级赋值的名字。</summary>
    public IReadOnlyList<string> Names => _order;

    public static PyModule Parse(string source, string fileName)
    {
        var module = new PyModule(fileName);
        var tokens = PyLexer.Tokenize(source);

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Kind != PyTokenKind.Name || token.Column != 1)
            {
                continue;
            }

            if (i + 1 >= tokens.Count)
            {
                break;
            }

            var next = tokens[i + 1];

            // 名称 = 表达式
            if (next.Kind == PyTokenKind.Operator && next.Text == "=")
            {
                var parser = new PyParser(tokens, i + 2, module._notes);
                var value = parser.ParseExpression();
                module._nodes[token.Text] = value;
                if (!module._resolved.ContainsKey(token.Text))
                {
                    module._order.Add(token.Text);
                }

                i = parser.Index - 1;
                continue;
            }

            // 名称.update({...})
            if (next.Kind == PyTokenKind.Operator && next.Text == ".")
            {
                var parser = new PyParser(tokens, i + 2, module._notes);
                var method = parser.ExpectName();
                if (method != "update")
                {
                    continue;
                }

                module._updates.Add(ParseUpdate(parser, token.Text));
                i = parser.Index - 1;
            }
        }

        return module;
    }

    private static UpdateStatement ParseUpdate(PyParser parser, string target)
    {
        parser.ExpectOperator("(");
        parser.EnterBracket();
        parser.ExpectOperator("{");

        var itemVar = parser.ExpectName();
        parser.ExpectOperator(":");
        var valueExpr = parser.ParseExpression();
        parser.ExpectName("for");
        var srcVar = parser.ExpectName();
        parser.ExpectOperator(",");
        var destVar = parser.ExpectName();
        parser.ExpectName("in");
        var mapping = parser.ParseExpression();
        parser.ExpectOperator(".");
        parser.ExpectName("items");
        parser.ExpectOperator("(");
        parser.ExpectOperator(")");
        parser.ExpectName("for");
        var iterVar = parser.ExpectName();
        parser.ExpectName("in");
        var iterSource = parser.ExpectName();
        parser.ExpectOperator("}");
        parser.LeaveBracket();
        parser.ExpectOperator(")");

        if (iterSource != destVar)
        {
            throw new PyParseException(
                $"{target}.update 的推导式形状不受支持（内层遍历了 '{iterSource}'）");
        }

        return new UpdateStatement(target, itemVar, valueExpr, srcVar, mapping);
    }

    public bool Contains(string name) => _nodes.ContainsKey(name);

    /// <summary>取已解析的值；名字不存在时返回 false。</summary>
    public bool TryGet(string name, out object? value)
    {
        if (!_nodes.ContainsKey(name))
        {
            value = null;
            return false;
        }

        value = ResolveName(name);
        return true;
    }

    public object? Get(string name)
    {
        if (!TryGet(name, out var value))
        {
            throw new PyParseException($"{FileName} 里没有模块级赋值 '{name}'");
        }

        return value;
    }

    private object? ResolveName(string name)
    {
        if (_resolved.TryGetValue(name, out var cached))
        {
            return cached;
        }

        if (!_resolving.Add(name))
        {
            throw new PyParseException($"'{name}' 存在循环引用");
        }

        var resolved = ResolveNode(_nodes[name]);

        foreach (var update in _updates.Where(u => u.Target == name))
        {
            ApplyUpdate(update, resolved);
        }

        _resolving.Remove(name);
        _resolved[name] = resolved;
        return resolved;
    }

    private void ApplyUpdate(UpdateStatement update, object? targetValue)
    {
        if (targetValue is not PyDict target)
        {
            throw new PyParseException($"{update.Target}.update 的目标不是字典");
        }

        var mapping = ResolveNode(update.Mapping) as PyDict
            ?? throw new PyParseException($"{update.Target}.update 的映射不是字典");

        var added = 0;
        foreach (var pair in mapping.Items)
        {
            if (pair.Value is not PyList aliases)
            {
                throw new PyParseException($"{update.Target}.update 的别名列表不是列表");
            }

            if (!target.TryGet(pair.Key, out var shared))
            {
                throw new PyParseException(
                    $"{update.Target}.update 引用了不存在的键 '{pair.Key}'");
            }

            foreach (var alias in aliases.Items)
            {
                if (!target.TryGet(alias, out _))
                {
                    added++;
                }

                target.Set(alias, shared);
            }
        }

        _notes.Add($"{update.Target}.update 展开 {mapping.Count} 组别名，新增 {added} 条");
    }

    private object? ResolveNode(object? node) => node switch
    {
        null => null,
        string or bool or long or double => node,
        BigInteger => node,
        PyName name => _nodes.ContainsKey(name.Id)
            ? ResolveName(name.Id)
            : new PyClassRef(name.Id),
        PySubscript subscript => ResolveSubscript(subscript),
        PyCallbackRef callback => new PyCallbackRef(
            callback.Name,
            callback.Args.Select(ResolveNode).ToList()),
        PyCall call => new PyCall(call.Name, call.Args.Select(ResolveNode).ToList()),
        PyDict dict => ResolveDict(dict),
        PyList list => ResolveList(list),
        PyTuple tuple => ResolveTuple(tuple),
        PySet set => ResolveSet(set),
        _ => throw new PyParseException($"无法解析的节点类型 {node.GetType().Name}"),
    };

    private object? ResolveSubscript(PySubscript subscript)
    {
        var target = ResolveNode(subscript.Target);
        var key = ResolveNode(subscript.Key);

        if (target is PyDict dict)
        {
            return dict.TryGet(key, out var value)
                ? value
                : throw new PyParseException($"下标 '{key}' 不存在");
        }

        throw new PyParseException("只支持对字面量字典做下标访问");
    }

    private PyDict ResolveDict(PyDict source)
    {
        var dict = new PyDict();
        foreach (var entry in source.Entries)
        {
            switch (entry)
            {
                case PyDictItem item:
                    dict.Set(ResolveNode(item.Key), ResolveNode(item.Value));
                    break;

                // {**other, ...}：把 other 的键值就地展开，后者覆盖前者
                case PyDictSpread spread:
                    var inner = ResolveNode(spread.Value) as PyDict
                        ?? throw new PyParseException("** 展开的目标不是字典");
                    foreach (var innerItem in inner.Items)
                    {
                        dict.Set(innerItem.Key, innerItem.Value);
                    }

                    break;
            }
        }

        return dict;
    }

    private PyList ResolveList(PyList source)
    {
        var list = new PyList();
        list.Items.AddRange(source.Items.Select(ResolveNode));
        return list;
    }

    private PyTuple ResolveTuple(PyTuple source)
    {
        var tuple = new PyTuple();
        tuple.Items.AddRange(source.Items.Select(ResolveNode));
        return tuple;
    }

    private PySet ResolveSet(PySet source)
    {
        var set = new PySet();
        set.Items.AddRange(source.Items.Select(ResolveNode));
        return set;
    }

    private sealed record UpdateStatement(
        string Target,
        string ItemVariable,
        object? ValueExpression,
        string SourceVariable,
        object? Mapping);
}
