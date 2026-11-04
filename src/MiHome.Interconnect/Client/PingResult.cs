using System.Text.Json.Nodes;

namespace MiHome.Interconnect.Client;

/// <summary>HC <c>interconnect.ping</c> 的返回：宿主时间戳 + 原样回传的 <c>clientTs</c>。</summary>
public sealed record PingResult(long? HostTimestamp, long ClientTimestamp, long RoundTripMs)
{
    /// <summary>宿主是否回了可用时间戳（个别版本只回 <c>clientTs</c>，不算失败）。</summary>
    public bool HasHostTimestamp => HostTimestamp is > 0;

    public static PingResult FromJson(JsonNode? node, long clientTs, long roundTripMs)
        => new(JsonHelpers.Long(node?["ts"]), JsonHelpers.Long(node?["clientTs"]) ?? clientTs, roundTripMs);
}
