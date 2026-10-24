using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Json;

namespace MiHome.Central;

/// <summary>网关下挂设备（局域网的 <c>proxy/getDevList</c> 结果）。</summary>
public sealed record MipsDeviceInfo
{
    /// <summary>设备 did。</summary>
    public required string Did { get; init; }

    /// <summary>设备名称。</summary>
    public string? Name { get; init; }

    /// <summary>型号。</summary>
    public string? Model { get; init; }

    /// <summary>MIoT-Spec 规格 URN。</summary>
    public string? Urn { get; init; }

    /// <summary>是否在线。</summary>
    public bool Online { get; init; }

    /// <summary>是否支持 Spec V2 访问。</summary>
    public bool SpecV2Access { get; init; }

    /// <summary>是否支持推送。</summary>
    public bool PushAvailable { get; init; }

    /// <inheritdoc />
    public override string ToString() => $"{Name ?? Model} ({Did}){(Online ? "" : " 离线")}";
}

/// <summary>RPC 回复。</summary>
public sealed record MipsReply
{
    /// <summary>状态码，<c>0</c> 成功、<c>1</c> 已受理但结果未知。</summary>
    public int Code { get; init; }

    /// <summary>错误信息。</summary>
    public string? Message { get; init; }

    /// <summary>原始 <c>result</c> 节点，便于取动作返回值。</summary>
    public JsonNode? Result { get; init; }

    /// <summary>是否成功。</summary>
    public bool IsSuccess => Code is 0 or 1;

    /// <summary>构造一个本地错误（超时、解析失败等）。</summary>
    public static MipsReply Failure(int code, string message) => new() { Code = code, Message = message };

    /// <summary>
    /// 解析回复载荷。兼容三种形态：
    /// <c>{"code":0,...}</c>、<c>{"result":{"code":0,...}}</c>、<c>{"result":[{"code":0,...}]}</c>，
    /// 以及 <c>{"error":{"code":-10006,"message":"timeout"}}</c>。
    /// </summary>
    public static MipsReply Parse(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return Failure(-1, "空回复");
        }

        JsonObject? root;
        try
        {
            root = JsonNode.Parse(payload) as JsonObject;
        }
        catch (JsonException ex)
        {
            return Failure(-1, $"回复不是合法 JSON：{ex.Message}");
        }

        if (root is null)
        {
            return Failure(-1, "回复不是 JSON 对象");
        }

        if (root["error"] is JsonObject error)
        {
            return new MipsReply
            {
                Code = MipsJson.ReadInt(error["code"]) ?? -1,
                Message = MipsJson.ReadString(error["message"]),
            };
        }

        var result = root["result"];

        // {"result":[{"did":"...","code":0}]}
        if (result is JsonArray array && array.Count > 0 && array[0] is JsonObject firstItem)
        {
            return new MipsReply
            {
                Code = MipsJson.ReadInt(firstItem["code"]) ?? MipsJson.ReadInt(root["code"]) ?? 0,
                Message = MipsJson.ReadString(firstItem["message"]) ?? MipsJson.ReadString(root["message"]),
                Result = firstItem,
            };
        }

        // {"result":{"code":0,...}}
        if (result is JsonObject resultObject && resultObject.ContainsKey("code"))
        {
            return new MipsReply
            {
                Code = MipsJson.ReadInt(resultObject["code"]) ?? 0,
                Message = MipsJson.ReadString(resultObject["message"]),
                Result = resultObject,
            };
        }

        return new MipsReply
        {
            Code = MipsJson.ReadInt(root["code"]) ?? 0,
            Message = MipsJson.ReadString(root["message"]),
            Result = result,
        };
    }

    /// <summary>
    /// 从回复里取属性值。兼容 <c>{"value":…}</c>、<c>{"result":{"value":…}}</c>、
    /// <c>{"result":[{"value":…}]}</c>。
    /// </summary>
    public static bool TryReadValue(string payload, out object? value)
    {
        value = null;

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

        if (root.ContainsKey("value"))
        {
            value = MipsJson.Unwrap(root["value"]);
            return true;
        }

        if (root["result"] is JsonObject result && result.ContainsKey("value"))
        {
            value = MipsJson.Unwrap(result["value"]);
            return true;
        }

        if (root["result"] is JsonArray array && array.Count > 0
            && array[0] is JsonObject item && item.ContainsKey("value"))
        {
            value = MipsJson.Unwrap(item["value"]);
            return true;
        }

        return false;
    }
}

/// <summary>
/// 中枢网关局域网 RPC 的载荷构造。
/// </summary>
/// <remarks>
/// 读属性走快速路径 <c>master/proxy/get</c>，载荷是扁平的 <c>{did,siid,piid}</c>；
/// 写属性与动作走 <c>master/proxy/rpcReq</c>，载荷外面套一层 <c>rpc</c> 对象。
/// 这两条路径与官方实现完全一致。
/// </remarks>
public static class MipsRpc
{
    /// <summary>构造读属性载荷。</summary>
    public static string GetProperty(string did, int siid, int piid)
    {
        ArgumentException.ThrowIfNullOrEmpty(did);

        var root = new JsonObject
        {
            ["did"] = did,
            ["siid"] = siid,
            ["piid"] = piid,
        };

        return root.ToJsonString(JsonDefaults.Compact);
    }

    /// <summary>构造写属性载荷。</summary>
    public static string SetProperty(string did, int siid, int piid, object? value)
    {
        ArgumentException.ThrowIfNullOrEmpty(did);

        var root = new JsonObject
        {
            ["did"] = did,
            ["rpc"] = new JsonObject
            {
                ["id"] = MipsIds.Next(),
                ["method"] = "set_properties",
                ["params"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["did"] = did,
                        ["siid"] = siid,
                        ["piid"] = piid,
                        ["value"] = ToNode(value),
                    },
                },
            },
        };

        return root.ToJsonString(JsonDefaults.Compact);
    }

    /// <summary>构造执行动作载荷。</summary>
    public static string RunAction(string did, int siid, int aiid, IReadOnlyList<object?>? arguments = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(did);

        var argumentsNode = new JsonArray();
        if (arguments is not null)
        {
            foreach (var argument in arguments)
            {
                argumentsNode.Add(ToNode(argument));
            }
        }

        var root = new JsonObject
        {
            ["did"] = did,
            ["rpc"] = new JsonObject
            {
                ["id"] = MipsIds.Next(),
                ["method"] = "action",
                ["params"] = new JsonObject
                {
                    ["did"] = did,
                    ["siid"] = siid,
                    ["aiid"] = aiid,
                    ["in"] = argumentsNode,
                },
            },
        };

        return root.ToJsonString(JsonDefaults.Compact);
    }

    /// <summary>构造取设备列表载荷（网关只认空对象）。</summary>
    public static string GetDeviceList() => "{}";

    /// <summary>
    /// 构造「只取指定设备」的列表载荷：<c>{"filter":{"did":[…]},"info":[…]}</c>。
    /// </summary>
    /// <remarks>
    /// <see cref="MipsTopics.DevListChange"/> 只给出发生变化的 did，网关不会附带详情，
    /// 必须再发一次带 filter 的请求才能拿到名称/在线状态。did 为空时退化为全量请求。
    /// </remarks>
    public static string GetDeviceList(IReadOnlyCollection<string> dids)
    {
        ArgumentNullException.ThrowIfNull(dids);
        if (dids.Count == 0)
        {
            return GetDeviceList();
        }

        var filter = new JsonArray();
        foreach (var did in dids)
        {
            if (!string.IsNullOrWhiteSpace(did))
            {
                filter.Add(did);
            }
        }

        var root = new JsonObject
        {
            ["filter"] = new JsonObject { ["did"] = filter },
            ["info"] = new JsonArray("name", "model", "urn", "online", "specV2Access", "pushAvailable"),
        };

        return root.ToJsonString(JsonDefaults.Compact);
    }

    /// <summary>
    /// 解析 <see cref="MipsTopics.DevListChange"/> 载荷，取出发生变化的 did。
    /// </summary>
    /// <remarks>
    /// 官方载荷形如 <c>{"devList":["123","456"]}</c>（变化列表，不是完整设备表）；
    /// 这里同时兼容元素为 <c>{"did":…}</c> 的写法，以及 <c>devList</c> 直接是
    /// 设备映射（键为 did）的写法——后者按「这些 did 有变化」处理，语义仍然安全：
    /// 后续带 filter 的查询会带回最新详情，未返回的才删除。
    /// </remarks>
    public static bool TryReadDeviceListChanges(string payload, out List<string> dids)
    {
        dids = new List<string>();

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(payload);
        }
        catch (JsonException)
        {
            return false;
        }

        var devList = root is JsonObject obj ? obj["devList"] : root;

        switch (devList)
        {
            case JsonArray array:
                foreach (var item in array)
                {
                    var did = item switch
                    {
                        JsonValue value => MipsJson.ReadString(value),
                        JsonObject entry => MipsJson.ReadString(entry["did"]),
                        _ => null,
                    };

                    if (!string.IsNullOrWhiteSpace(did) && !dids.Contains(did))
                    {
                        dids.Add(did);
                    }
                }

                return true;

            case JsonObject map:
                foreach (var (did, _) in map)
                {
                    if (!string.IsNullOrWhiteSpace(did) && !dids.Contains(did))
                    {
                        dids.Add(did);
                    }
                }

                return true;

            default:
                return false;
        }
    }

    /// <summary>构造取场景（动作组）列表载荷（网关只认空对象）。</summary>
    public static string GetActionGroupList() => "{}";

    /// <summary>构造执行场景载荷，形如 <c>{"id":"..."}</c>。</summary>
    public static string ExecActionGroup(string actionGroupId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionGroupId);

        var root = new JsonObject { ["id"] = actionGroupId };
        return root.ToJsonString(JsonDefaults.Compact);
    }

    /// <summary>
    /// 解析场景列表。回复形如 <c>{"result":["123","456"]}</c>，也兼容
    /// <c>["123"]</c> 与 <c>{"result":[{"id":"123"}]}</c> 两种变体。
    /// 返回 <c>false</c> 表示载荷里没有列表。
    /// </summary>
    public static bool TryReadActionGroupList(string payload, out List<string> ids)
    {
        ids = new List<string>();

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(payload);
        }
        catch (JsonException)
        {
            return false;
        }

        var list = root switch
        {
            JsonArray bare => bare,
            JsonObject obj when obj["result"] is JsonArray array => array,
            JsonObject obj when obj["result"] is JsonObject inner && inner["list"] is JsonArray nested => nested,
            _ => null,
        };

        if (list is null)
        {
            return false;
        }

        foreach (var item in list)
        {
            var id = item switch
            {
                JsonValue value => MipsJson.ReadString(value),
                JsonObject obj => MipsJson.ReadString(obj["id"]) ?? MipsJson.ReadString(obj["ag_id"]),
                _ => null,
            };

            if (!string.IsNullOrWhiteSpace(id) && !ids.Contains(id))
            {
                ids.Add(id);
            }
        }

        return true;
    }

    /// <summary>
    /// 解析设备列表。返回 <c>false</c> 表示载荷里没有 <c>devList</c>。
    /// </summary>
    public static bool TryReadDeviceList(string payload, out List<MipsDeviceInfo> devices)
    {
        devices = new List<MipsDeviceInfo>();

        JsonObject? root;
        try
        {
            root = JsonNode.Parse(payload) as JsonObject;
        }
        catch (JsonException)
        {
            return false;
        }

        if (root?["devList"] is not JsonObject list)
        {
            return false;
        }

        foreach (var (did, node) in list)
        {
            if (node is not JsonObject info)
            {
                continue;
            }

            devices.Add(new MipsDeviceInfo
            {
                Did = did,
                Name = MipsJson.ReadString(info["name"]),
                Model = MipsJson.ReadString(info["model"]),
                Urn = MipsJson.ReadString(info["urn"]),
                Online = ReadBool(info["online"]),
                SpecV2Access = ReadBool(info["specV2Access"]),
                PushAvailable = ReadBool(info["pushAvailable"]),
            });
        }

        return true;
    }

    private static bool ReadBool(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return false;
        }

        if (value.TryGetValue<bool>(out var flag))
        {
            return flag;
        }

        return value.TryGetValue<string>(out var text) && bool.TryParse(text, out var parsed) && parsed;
    }

    private static JsonNode? ToNode(object? value)
        => value is null ? null : JsonSerializer.SerializeToNode(value, value.GetType(), JsonDefaults.Compact);
}
