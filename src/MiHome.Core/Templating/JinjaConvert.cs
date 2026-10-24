using System.Collections;
using System.Text.Json;

namespace MiHome.Templating;

/// <summary>把 C# / JSON 值转换成模板引擎认识的值类型（<c>long/double/string/bool/List/JinjaDict</c>）。</summary>
public static class JinjaConvert
{
    public static object? FromJson(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var dict = new JinjaDict();
                foreach (var property in element.EnumerateObject())
                {
                    dict.Set(property.Name, FromJson(property.Value));
                }

                return dict;
            case JsonValueKind.Array:
                return element.EnumerateArray().Select(FromJson).ToList();
            case JsonValueKind.String:
                return element.GetString();
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return null;
            default:
                return element.TryGetInt64(out var l) ? (object)l : element.GetDouble();
        }
    }

    public static object? ToJinja(object? value)
    {
        switch (value)
        {
            case null:
            case JinjaDict:
            case JinjaUndefined:
            case long:
            case int:
            case double:
            case bool:
            case string:
                return value is int i ? (long)i : value;
            case JsonElement element:
                return FromJson(element);
            case JsonDocument document:
                return FromJson(document.RootElement);
            case IDictionary<string, object?> map:
                {
                    var dict = new JinjaDict();
                    foreach (var (k, v) in map)
                    {
                        dict.Set(k, ToJinja(v));
                    }

                    return dict;
                }

            case IEnumerable<KeyValuePair<string, object?>> pairs:
                {
                    var dict = new JinjaDict();
                    foreach (var (k, v) in pairs)
                    {
                        dict.Set(k, ToJinja(v));
                    }

                    return dict;
                }

            case IEnumerable seq:
                return seq.Cast<object?>().Select(ToJinja).ToList();
            default:
                return value;
        }
    }
}
