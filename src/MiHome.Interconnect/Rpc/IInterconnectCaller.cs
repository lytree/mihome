using System.Text.Json.Nodes;

namespace MiHome.Interconnect.Rpc;

/// <summary>RPC 调用入口（真实原生宿主与测试用进程内实现都实现它）。</summary>
public interface IInterconnectCaller
{
    Task<JsonNode?> CallAsync(
        string method,
        JsonObject? parameters,
        int? timeoutMs,
        CancellationToken cancellationToken);
}
