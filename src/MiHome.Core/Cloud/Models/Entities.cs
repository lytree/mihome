using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MiHome.Json;

namespace MiHome.Cloud.Models;

/// <summary>家庭信息。</summary>
public sealed class HomeInfo
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("uid")]
    public string? Uid { get; set; }

    /// <summary>房间列表等未建模字段。</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Additional { get; set; }
}

/// <summary>设备信息（米家云 <c>home_device_list</c> 的条目）。</summary>
public sealed class DeviceInfo
{
    [JsonPropertyName("did")]
    public string? Did { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("model")]
    public string? Model { get; set; }

    /// <summary>MIoT-Spec 规格 URN，例如 <c>urn:miot-spec-v2:device:light:0000A001:yeelink-lamp4:1</c>。</summary>
    [JsonPropertyName("spec_type")]
    public string? SpecType { get; set; }

    [JsonPropertyName("home_id")]
    public string? HomeId { get; set; }

    [JsonPropertyName("uid")]
    public string? Uid { get; set; }

    [JsonPropertyName("isOnline")]
    public bool? IsOnline { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Additional { get; set; }

    /// <summary>规格 URN。若服务端使用驼峰字段（<c>specType</c>）则回退读取。</summary>
    [JsonIgnore]
    public string? EffectiveSpecType
        => !string.IsNullOrEmpty(SpecType)
            ? SpecType
            : Additional is not null && Additional.TryGetValue("specType", out var v) ? v.ToString() : null;

    /// <summary>唯一标识（优先 did，其次 mac）。</summary>
    [JsonIgnore]
    public string Key
        => Did
           ?? (Additional is not null && Additional.TryGetValue("mac", out var mac) ? mac.ToString() : null)
           ?? Name
           ?? string.Empty;
}

/// <summary>手动场景。</summary>
public sealed class SceneInfo
{
    [JsonPropertyName("scene_id")]
    public string? SceneId { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("home_id")]
    public string? HomeId { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Additional { get; set; }
}

/// <summary>耗材项。</summary>
public sealed class ConsumableItem
{
    [JsonPropertyName("did")]
    public string? Did { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("home_id")]
    public string? HomeId { get; set; }

    [JsonPropertyName("details")]
    public JsonElement? Details { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Additional { get; set; }
}

/// <summary>属性读取结果。</summary>
public sealed class PropertyResult
{
    [JsonPropertyName("did")]
    public string? Did { get; set; }

    [JsonPropertyName("siid")]
    public int Siid { get; set; }

    [JsonPropertyName("piid")]
    public int Piid { get; set; }

    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("updateTime")]
    public long? UpdateTime { get; set; }

    [JsonPropertyName("value")]
    public JsonElement? ValueElement { get; set; }

    /// <summary>属性值（自动转换为 bool / long / double / string / 数组 / 字典）。</summary>
    [JsonIgnore]
    public object? Value
        => ValueElement is { } element ? JsonClr.ToClr(JsonNode.Parse(element.GetRawText())) : null;

    /// <summary>属性值的字符串表示。</summary>
    public override string ToString() => Value?.ToString() ?? "null";
}

/// <summary>属性写入 / 动作执行结果。</summary>
public sealed class ActionResult
{
    [JsonPropertyName("did")]
    public string? Did { get; set; }

    [JsonPropertyName("siid")]
    public int Siid { get; set; }

    [JsonPropertyName("piid")]
    public int? Piid { get; set; }

    [JsonPropertyName("aiid")]
    public int? Aiid { get; set; }

    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Additional { get; set; }

    /// <summary>是否成功（<c>0</c> 成功；<c>1</c> 表示网关已接收但无法确认结果）。</summary>
    [JsonIgnore]
    public bool IsSuccess => Code is 0 or 1;

    public override string ToString() => $"code: {Code}, message: {Message}";
}

/// <summary>统计数据项。</summary>
public sealed class StatisticsItem
{
    [JsonPropertyName("value")]
    public string? Value { get; set; }

    [JsonPropertyName("time")]
    public long Time { get; set; }

    /// <summary>统计时间。</summary>
    [JsonIgnore]
    public DateTimeOffset Timestamp => DateTimeOffset.FromUnixTimeSeconds(Time);

    public override string ToString() => $"{Timestamp:yyyy-MM-dd HH:mm}: {Value}";
}

/// <summary>统计查询条件。</summary>
public sealed class StatisticsQuery
{
    /// <summary>设备 did。</summary>
    public required string Did { get; init; }

    /// <summary>统计键，格式为 <c>siid.piid</c>，例如 <c>7.1</c>。</summary>
    public required string Key { get; init; }

    /// <summary>统计粒度：<c>stat_hour_v3</c> / <c>stat_day_v3</c> / <c>stat_week_v3</c> / <c>stat_month_v3</c>。</summary>
    public string DataType { get; init; } = "stat_day_v3";

    /// <summary>最多返回条目数。</summary>
    public int Limit { get; init; } = 30;

    /// <summary>开始时间（默认 30 天前）。</summary>
    public DateTimeOffset? TimeStart { get; init; }

    /// <summary>结束时间（默认当前时间）。</summary>
    public DateTimeOffset? TimeEnd { get; init; }
}
