using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MiHome.Json;

/// <summary>全局 JSON 序列化选项。</summary>
public static class JsonDefaults
{
    /// <summary>紧凑输出：唯一的空白是字符串内部的内容。</summary>
    public static readonly JsonSerializerOptions Compact = new()
    {
        WriteIndented = false,
    };

    /// <summary>缩进输出：2 空格缩进，非 ASCII 原样输出，便于人读。</summary>
    public static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>用于反序列化API 模型。</summary>
    public static readonly JsonSerializerOptions Model = new()
    {
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new LenientStringConverter() },
    };
}

/// <summary>
/// 宽松的字符串转换器：把 JSON 中的数字、布尔、对象等统一读成字符串。
/// 米家接口里同一个字段（如 <c>did</c>、<c>userId</c>）有时是字符串、有时是数字。
/// </summary>
public sealed class LenientStringConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return reader.GetString();
            case JsonTokenType.Number:
                return reader.TryGetInt64(out var l)
                    ? l.ToString(CultureInfo.InvariantCulture)
                    : reader.GetDouble().ToString("R", CultureInfo.InvariantCulture);
            case JsonTokenType.True:
                return "true";
            case JsonTokenType.False:
                return "false";
            case JsonTokenType.Null:
                return null;
            default:
                using (var doc = JsonDocument.ParseValue(ref reader))
                {
                    return doc.RootElement.GetRawText();
                }
        }
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStringValue(value);
        }
    }

    public override string? ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.GetString();

    public override void WriteAsPropertyName(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
        => writer.WritePropertyName(value ?? string.Empty);
}

/// <summary>JSON 与 CLR 值之间的转换helpers。</summary>
public static class JsonClr
{
    /// <summary>把 <see cref="JsonNode"/> 转成 CLR 值（bool / long / double / string / object[] / Dictionary）。</summary>
    public static object? ToClr(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonArray array:
                var list = new List<object?>(array.Count);
                foreach (var item in array)
                {
                    list.Add(ToClr(item));
                }
                return list.ToArray();
            case JsonObject obj:
                var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var (key, value) in obj)
                {
                    dict[key] = ToClr(value);
                }
                return dict;
            case JsonValue value:
                var element = value.GetValue<JsonElement>();
                switch (element.ValueKind)
                {
                    case JsonValueKind.True: return true;
                    case JsonValueKind.False: return false;
                    case JsonValueKind.Null:
                    case JsonValueKind.Undefined: return null;
                    case JsonValueKind.Number:
                        return element.TryGetInt64(out var l) ? (object)l : element.GetDouble();
                    default:
                        return element.GetString();
                }
            default:
                return node.ToJsonString();
        }
    }

    /// <summary>把 CLR 值转成 <see cref="JsonNode"/>。</summary>
    /// <summary>把 <see cref="JsonElement"/> 转成 CLR 对象（长整数保持 <c>long</c>）。</summary>
    public static object? ToClr(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject()
            .ToDictionary(p => p.Name, p => ToClr(p.Value), StringComparer.Ordinal),
        JsonValueKind.Array => element.EnumerateArray().Select(ToClr).ToList(),
        JsonValueKind.String => element.GetString(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => element.TryGetInt64(out var l) ? (object)l : element.GetDouble(),
    };

    public static JsonNode? FromClr(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case JsonNode node:
                return node;
            case string s:
                return JsonValue.Create(s);
            case bool b:
                return JsonValue.Create(b);
            case int i:
                return JsonValue.Create(i);
            case long l:
                return JsonValue.Create(l);
            case short sh:
                return JsonValue.Create((long)sh);
            case byte by:
                return JsonValue.Create((long)by);
            case uint ui:
                return JsonValue.Create((long)ui);
            case float f:
                return JsonValue.Create((double)f);
            case double d:
                return JsonValue.Create(d);
            case decimal m:
                return JsonValue.Create((double)m);
            case IEnumerable<object?> items:
                var arr = new JsonArray();
                foreach (var item in items)
                {
                    arr.Add(FromClr(item));
                }
                return arr;
            case System.Collections.IDictionary map:
                var obj = new JsonObject();
                foreach (System.Collections.DictionaryEntry entry in map)
                {
                    obj[entry.Key?.ToString() ?? string.Empty] = FromClr(entry.Value);
                }
                return obj;
            default:
                return JsonNode.Parse(JsonSerializer.Serialize(value, JsonDefaults.Model));
        }
    }
}
