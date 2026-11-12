using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;

namespace MiHome.Interconnect.Client;

/// <summary>
/// HC 官方客户端的本地设备历史（<c>%LOCALAPPDATA%\MI\ContinuityApp\interconnect\device-history.json</c>）。
/// </summary>
/// <remarks>
/// <para>
/// 为什么需要它：原生 <c>interconnect.listDevices</c> 只回「此刻发现到的设备」，
/// 对端离线、或承载发现逻辑的互联运行时（<c>XiaoMi Continuity Service</c>）没起来时一律
/// <c>{"devices":[]}</c>。HC 自己的界面还会把这份历史里的设备合并进列表、显示成离线，
/// 于是同一台手机在官方客户端里看得见，在我们这里「一台都没有」。
/// </para>
/// <para>
/// 只读：不写回、不改 HC 的任何状态；文件不存在或格式变化时一律返回空列表，不影响主流程。
/// </para>
/// </remarks>
public static class DeviceHistoryArchive
{
    /// <summary>拼出历史文件的绝对路径（<paramref name="localAppData"/> 为空时返回 null）。</summary>
    public static string? PathFor(string? localAppData)
        => string.IsNullOrWhiteSpace(localAppData)
            ? null
            : Path.Combine(localAppData, "MI", "ContinuityApp", "interconnect", "device-history.json");

    /// <summary>读文件并解析；文件不存在或读不了时返回空列表。</summary>
    public static IReadOnlyList<InterconnectDevice> Load(string? path, string? accountId)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return [];
        }

        try
        {
            return File.Exists(path) ? Parse(File.ReadAllText(path), accountId) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// 解析历史文件里的设备。只取<b>当前账号</b>那一组：文件按 uid 分组
    /// （<c>accounts:{ "2218394416": [...] }</c>），换过账号的机器上混着别人的设备，
    /// 全量合并会把不相干的手机也列出来。
    /// </summary>
    /// <param name="json">文件全文。</param>
    /// <param name="accountId">
    /// 当前小米账号 uid（<c>getAccountStatus</c> 的 <c>userId</c>）。
    /// 为空时只在文件里恰好只有一个账号时才采用，否则不合并——宁可少列，不列错人。
    /// </param>
    public static IReadOnlyList<InterconnectDevice> Parse(string json, string? accountId)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return [];
        }

        if (root?["accounts"] is not JsonObject accounts)
        {
            return [];
        }

        var list = SelectAccount(accounts, accountId);
        if (list is null)
        {
            return [];
        }

        var devices = new List<InterconnectDevice>(list.Count);
        foreach (var node in list)
        {
            if (node is not JsonObject entry)
            {
                continue;
            }

            // 历史条目与 listDevices 元素同形，缺的只是「在线」这个事实：
            // 补上 online=false / history=true 再交给同一个解析器，字段口径不会分叉。
            var snapshot = entry.DeepClone().AsObject();
            snapshot["online"] = false;
            snapshot["history"] = true;

            if (InterconnectDevice.FromJson(snapshot) is { } device)
            {
                devices.Add(device);
            }
        }

        return devices;
    }

    private static JsonArray? SelectAccount(JsonObject accounts, string? accountId)
    {
        if (!string.IsNullOrWhiteSpace(accountId))
        {
            foreach (var (key, value) in accounts)
            {
                if (string.Equals(key.Trim(), accountId.Trim(), StringComparison.Ordinal) && value is JsonArray matched)
                {
                    return matched;
                }
            }

            // 有 uid 但文件里没有这个账号：说明当前账号还没留下历史，不要拿别人的顶上。
            return null;
        }

        return accounts.Count == 1 && accounts.First().Value is JsonArray single ? single : null;
    }
}

/// <summary>
/// 原生设备列表与本地设备历史的合并。
/// </summary>
/// <remarks>
/// 原生列表是权威：同一个 id 只保留原生那条（它带此刻的能力位与在线态），
/// 历史只用来补齐「原生没发现、但确实配对过」的设备，并统一标成离线。
/// </remarks>
public static class DeviceListMerge
{
    /// <summary>最多补多少台历史设备（防止历史文件越积越多把列表撑爆）。</summary>
    public const int DefaultHistoryLimit = 20;

    /// <summary>按「原生优先、历史补位」合并两份列表。</summary>
    public static IReadOnlyList<InterconnectDevice> Merge(
        IReadOnlyList<InterconnectDevice> devices,
        IReadOnlyList<InterconnectDevice> history,
        int historyLimit = DefaultHistoryLimit)
    {
        if (history.Count == 0)
        {
            return devices;
        }

        var limit = Math.Max(0, historyLimit);
        var merged = new List<InterconnectDevice>(devices.Count + Math.Min(history.Count, limit));
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var device in devices)
        {
            if (seen.Add(KeyOf(device.Id)))
            {
                merged.Add(device);
            }
        }

        // 最近见过的排前面：历史列表按最后在线时间倒序补齐，用户找的还是刚用过的那台。
        var additions = 0;
        foreach (var device in history.OrderByDescending(device => device.LastSeenAt ?? 0))
        {
            if (additions >= limit)
            {
                break;
            }

            if (seen.Add(KeyOf(device.Id)))
            {
                merged.Add(device);
                additions++;
            }
        }

        return merged;
    }

    /// <summary>
    /// 设备号归一化后的比较键：原生回 <c>7A6B12A2</c>，历史里可能写成 <c>7a6b12a2</c> 或短位
    /// （见 <see cref="DeviceIdCodec"/>），不归一化就会把同一台设备列两遍。
    /// </summary>
    private static string KeyOf(string id) => DeviceIdCodec.Normalize(id) ?? id.Trim();
}
