using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MiHome.Channels;

namespace MiHome.Central;

/// <summary>
/// 中枢网关局域网的 MQTT 主题约定。
/// </summary>
/// <remarks>
/// <para>
/// 客户端用「虚拟 did」标识自己（<c>{虚拟did}/...</c>），网关把所有回包发到 <c>{虚拟did}/reply</c>；
/// 请求统一发到 <c>master/proxy/*</c>，通知则发到 <c>master/appMsg/notify/iot/{设备did}/...</c>。
/// </para>
/// <para>
/// 官方实现在订阅 <c>master/...</c> 的同时，也会在自己的 did 命名空间下订阅同样的后缀，
/// 因为不同固件对广播主题的改写方式不完全一致。这里两套都订阅，解析时以载荷里的 <c>did</c> 为准，
/// 避免依赖主题前缀。
/// </para>
/// </remarks>
public static class MipsTopics
{
    /// <summary>设备列表变更的广播主题。</summary>
    public const string DevListChange = "master/appMsg/devListChange";

    /// <summary>读属性（快速路径）。</summary>
    public const string ProxyGet = "proxy/get";

    /// <summary>通用 RPC（写属性、执行动作）。</summary>
    public const string ProxyRpc = "proxy/rpcReq";

    /// <summary>取网关下挂设备列表。</summary>
    public const string ProxyDevList = "proxy/getDevList";

    /// <summary>取网关本地保存的米家场景（动作组）列表。</summary>
    public const string ProxyActionGroupList = "proxy/getMijiaActionGroupList";

    /// <summary>本地执行米家场景（动作组）。</summary>
    public const string ProxyExecActionGroup = "proxy/execMijiaActionGroup";

    /// <summary>请求主题：<c>master/{suffix}</c>。</summary>
    public static string Publish(string suffix) => $"master/{suffix}";

    /// <summary>回复主题：<c>{虚拟did}/reply</c>。</summary>
    public static string Reply(string virtualDid) => $"{virtualDid}/reply";

    /// <summary>自身命名空间下的全部主题。</summary>
    public static string SelfWildcard(string virtualDid) => $"{virtualDid}/#";

    /// <summary>设备属性通知的订阅过滤器。</summary>
    public static string PropertyFilter(string did) => $"master/appMsg/notify/iot/{did}/property/#";

    /// <summary>设备事件通知的订阅过滤器。</summary>
    public static string EventFilter(string did) => $"master/appMsg/notify/iot/{did}/event/#";

    /// <summary>设备命名空间下的通知（部分固件直接下发到设备 did 下）。</summary>
    public static string DeviceNotifyWildcard(string did) => $"{did}/appMsg/notify/#";

    /// <summary>判断主题是否为回复主题。</summary>
    public static bool IsReplyTopic(string topic, string virtualDid)
        => string.Equals(topic, Reply(virtualDid), StringComparison.Ordinal);

    /// <summary>
    /// 解析一条通知。载荷里必须带 <c>did</c>，属性变化还需要 <c>siid</c>/<c>piid</c>/<c>value</c>，
    /// 事件需要 <c>siid</c>/<c>eiid</c>。不匹配时返回 <c>false</c>。
    /// </summary>
    public static bool TryParseNotification(string topic, string payload, out DeviceEvent? result)
    {
        result = null;

        if (string.IsNullOrWhiteSpace(payload))
        {
            return false;
        }

        JsonObject? root;
        try
        {
            root = JsonNode.Parse(payload) as JsonObject;
        }
        catch (JsonException)
        {
            return false;
        }

        if (root is null)
        {
            return false;
        }

        var did = MipsJson.ReadString(root["did"]) ?? MipsJson.DidFromTopic(topic);
        if (string.IsNullOrEmpty(did))
        {
            return false;
        }

        var siid = MipsJson.ReadInt(root["siid"]);
        if (siid is null)
        {
            return false;
        }

        var timestamp = MipsJson.ReadTimestamp(root);

        if (MipsJson.ReadInt(root["piid"]) is { } piid && root.ContainsKey("value"))
        {
            result = new DeviceEvent
            {
                Did = did,
                Kind = DeviceEventKind.PropertyChanged,
                Siid = siid.Value,
                Piid = piid,
                Value = MipsJson.Unwrap(root["value"]),
                Timestamp = timestamp,
            };
            return true;
        }

        if (MipsJson.ReadInt(root["eiid"]) is { } eiid)
        {
            result = new DeviceEvent
            {
                Did = did,
                Kind = DeviceEventKind.Event,
                Siid = siid.Value,
                Piid = eiid,
                Arguments = (root["arguments"] as JsonArray)?.Select(MipsJson.Unwrap).ToArray()
                             ?? Array.Empty<object?>(),
                Timestamp = timestamp,
            };
            return true;
        }

        return false;
    }
}

/// <summary>MIPS 载荷里 JSON 读写的小工具。</summary>
internal static partial class MipsJson
{
    /// <summary>读取整数（兼容字符串形式）。</summary>
    public static int? ReadInt(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<int>(out var number))
        {
            return number;
        }

        return value.TryGetValue<string>(out var text) && int.TryParse(text, out var parsed) ? parsed : null;
    }

    /// <summary>读取字符串（兼容数字形式）。</summary>
    public static string? ReadString(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<string>(out var text))
        {
            return text;
        }

        return value.TryGetValue<long>(out var number) ? number.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    /// <summary>读取时间戳（毫秒），缺省时取当前时间。</summary>
    public static DateTimeOffset ReadTimestamp(JsonObject root)
    {
        if (ReadLong(root["timestamp"]) is { } ms && ms > 0)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(ms);
        }

        return DateTimeOffset.UtcNow;
    }

    private static long? ReadLong(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<long>(out var number))
        {
            return number;
        }

        return value.TryGetValue<string>(out var text) && long.TryParse(text, out var parsed) ? parsed : null;
    }

    /// <summary>把 JSON 节点转换为 CLR 值（bool / long / double / string / 数组 / 字典）。</summary>
    public static object? Unwrap(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return node?.ToJsonString();
        }

        return value.GetValueKind() switch
        {
            JsonValueKind.String => value.GetValue<string>(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => value.TryGetValue<long>(out var integer)
                ? integer
                : value.TryGetValue<double>(out var real) ? real : value.ToJsonString(),
            JsonValueKind.Null => null,
            _ => value.ToJsonString(),
        };
    }

    /// <summary>从 <c>.../iot/{did}/...</c> 或 <c>{did}/...</c> 主题里取 did。</summary>
    public static string? DidFromTopic(string topic)
    {
        if (string.IsNullOrEmpty(topic))
        {
            return null;
        }

        var iot = IotDidRegex().Match(topic);
        if (iot.Success)
        {
            return iot.Groups[1].Value;
        }

        var dot = topic.IndexOf('/', StringComparison.Ordinal);
        if (dot > 0)
        {
            var head = topic[..dot];
            if (head is not ("master" or "appMsg" or "notify" or "device"))
            {
                return head;
            }
        }

        return null;
    }

    [GeneratedRegex(@"/iot/([^/]+)/")]
    private static partial Regex IotDidRegex();
}
