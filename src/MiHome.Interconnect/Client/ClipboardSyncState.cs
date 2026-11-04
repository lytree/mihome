using System.Text.Json;
using System.Text.Json.Nodes;

namespace MiHome.Interconnect.Client;

/// <summary>
/// 跨设备剪贴板的上次确认状态（落盘 + 重启恢复）。
/// <para>
/// 只记录「原生回读确认过的值」和当时的目标设备，不用来推断当前是否生效：
/// 重启后仍以 <c>getFeatureSettings</c> 回读为准，回读不可得时才把它当作「上次状态」展示。
/// </para>
/// </summary>
public sealed record ClipboardSyncState(bool Enabled, string? DeviceId, string? DeviceName)
{
    public static ClipboardSyncState Empty { get; } = new(false, null, null);

    public string ToJson() => new JsonObject
    {
        ["enabled"] = Enabled,
        ["deviceId"] = DeviceId,
        ["deviceName"] = DeviceName,
    }.ToJsonString();

    /// <summary>容错解析：空串 / 非法 JSON / 字段类型不对时退回 <see cref="Empty"/>。</summary>
    public static ClipboardSyncState FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Empty;
        }

        try
        {
            if (JsonNode.Parse(json) is not JsonObject obj)
            {
                return Empty;
            }

            return new ClipboardSyncState(
                obj["enabled"]?.GetValue<bool>() ?? false,
                obj["deviceId"]?.GetValue<string>(),
                obj["deviceName"]?.GetValue<string>());
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return Empty;
        }
    }
}
