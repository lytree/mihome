using System.Globalization;
using System.Text.Json;
using MiHome.Json;

namespace MiHome.Spec;

/// <summary>
/// 属性/枚举名称的多语言翻译表，支持全局词条与服务/属性作用域叠加。
/// </summary>
public static class MiTranslations
{
    private static readonly Lazy<Dictionary<string, Dictionary<string, object?>>> Data = new(Load);

    /// <summary>可用语言代码，例如 <c>zh</c>、<c>en</c>、<c>de</c>。</summary>
    public static IReadOnlyList<string> Languages => Data.Value.Keys.ToList();

    /// <summary>某语言的原始字典（未合并 <c>_globals</c>）。</summary>
    public static IReadOnlyDictionary<string, object?> GetDictionary(string language) =>
        Data.Value.TryGetValue(language, out var dict)
            ? dict
            : new Dictionary<string, object?>();

    /// <summary>
    /// 翻译一个描述。查找顺序：小写 → 原文 → 连字符换空格（小写 / 原文）。
    /// </summary>
    /// <param name="description">待翻译文本（通常是 spec 里的 <c>description</c>）。</param>
    /// <param name="language">语言代码，默认 <c>zh</c>。</param>
    /// <param name="scopeKeys">额外合并的字典键，例如服务名、属性名。</param>
    public static string Translate(
        string description,
        string language = "zh",
        params string[] scopeKeys)
    {
        if (string.IsNullOrEmpty(description))
        {
            return description;
        }

        var table = BuildTable(language, scopeKeys);
        foreach (var candidate in Candidates(description))
        {
            if (!table.TryGetValue(candidate, out var value))
            {
                continue;
            }

            if (value is Dictionary<string, object?> nested)
            {
                // 再按同名键取一层，取不到则跳过
                if (!nested.TryGetValue(candidate, out var inner))
                {
                    continue;
                }

                value = inner;
            }

            return value?.ToString() ?? description;
        }

        return description;
    }

    /// <summary>翻译属性名（自动带上服务名/属性名作为 scope）。</summary>
    public static string TranslateProperty(MiotProperty property, string language = "zh") =>
        Translate(property.Description, language, "_globals", property.Service.Name, property.Name);

    /// <summary>翻译服务名。</summary>
    public static string TranslateService(MiotService service, string language = "zh") =>
        Translate(service.Description, language, "_globals", service.Name);

    /// <summary>取枚举值的展示文本。</summary>
    public static string? ListDescription(
        MiotProperty property,
        object? value,
        string language = "zh",
        bool lower = false)
    {
        if (property.ValueList.Count > 0)
        {
            foreach (var item in property.ValueList)
            {
                if (!ValuesEqual(item.Value, value))
                {
                    continue;
                }

                var text = Translate(item.Description, language, "_globals", property.Service.Name, property.Name);
                return lower ? text.ToLowerInvariant() : text;
            }

            return null;
        }

        if (property.ValueRange is not null)
        {
            return value is null
                ? null
                : Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        return null;
    }

    /// <summary>枚举属性的全部展示文本（数值型属性展开成范围列表）。</summary>
    public static IReadOnlyList<string> ListDescriptions(
        MiotProperty property,
        string language = "zh",
        bool lower = false,
        int maxLength = 200)
    {
        if (property.ValueList.Count > 0)
        {
            return property.ValueList
                .Select(item =>
                {
                    var text = Translate(item.Description, language, "_globals", property.Service.Name, property.Name);
                    if (string.IsNullOrEmpty(text))
                    {
                        text = Convert.ToString(item.Value, CultureInfo.InvariantCulture) ?? string.Empty;
                    }

                    return lower ? text.ToLowerInvariant() : text;
                })
                .ToList();
        }

        if (property.ValueRange is { } range)
        {
            var result = new List<string>();
            var current = range.Min;
            var count = 0;
            while (current <= range.Max)
            {
                count++;
                if (count > maxLength)
                {
                    result.Add(Format(range.Max));
                    break;
                }

                result.Add(Format(current));
                current += range.Step <= 0 ? 1 : range.Step;
            }

            return result;
        }

        return Array.Empty<string>();
    }

    private static string Format(double value) =>
        Math.Abs(value - Math.Round(value)) < 1e-9
            ? ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture)
            : value.ToString("0.###", CultureInfo.InvariantCulture);

    private static IEnumerable<string> Candidates(string description)
    {
        yield return description.ToLowerInvariant();
        yield return description;

        var spaced = description.Replace('-', ' ');
        if (spaced != description)
        {
            yield return spaced.ToLowerInvariant();
            yield return spaced;
        }
    }

    private static Dictionary<string, object?> BuildTable(string language, IReadOnlyList<string> scopeKeys)
    {
        var table = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (!Data.Value.TryGetValue(language, out var languageDict))
        {
            return table;
        }

        foreach (var (key, value) in languageDict)
        {
            table[key] = value;
        }

        foreach (var key in new[] { "_globals" }.Concat(scopeKeys))
        {
            if (!languageDict.TryGetValue(key, out var value) || value is not Dictionary<string, object?> nested)
            {
                continue;
            }

            // 子字典的键值直接摊平进来
            foreach (var (innerKey, innerValue) in nested)
            {
                table[innerKey] = innerValue;
            }
        }

        return table;
    }

    private static bool ValuesEqual(object? a, object? b)
    {
        if (a is null || b is null)
        {
            return a is null && b is null;
        }

        return a switch
        {
            string sa when b is string sb => string.Equals(sa, sb, StringComparison.Ordinal),
            bool ba when b is bool bb => ba == bb,
            _ => Convert.ToDouble(a, CultureInfo.InvariantCulture)
                .Equals(Convert.ToDouble(b, CultureInfo.InvariantCulture)),
        };
    }

    private static Dictionary<string, Dictionary<string, object?>> Load()
    {
        var result = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var language in MiHomeData.TranslationLanguages.EnumerateObject())
        {
            if (language.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var entry in language.Value.EnumerateObject())
            {
                dict[entry.Name] = JsonClr.ToClr(entry.Value);
            }

            result[language.Name] = dict;
        }

        return result;
    }
}
