using System.Text.Json.Nodes;

namespace MiHome.Interconnect.Rpc;

/// <summary>
/// 互联 RPC 通道抽象。两种实现都满足同一套方法/事件语义：
/// <list type="bullet">
///   <item>客户端方向：本进程连接到已有服务端（<see cref="JsonRpcClientLink"/>，适配为 <see cref="JsonRpcClientChannel"/>）。</item>
///   <item>宿主方向：本进程作为服务端，等待原生宿主 MiPcContinuity.exe 连入并反向调用
///         （<see cref="Hosting.NativeInterconnectHost"/>）。真实安装环境就是这一方向。</item>
/// </list>
/// </summary>
public interface IInterconnectChannel : IAsyncDisposable
{
    /// <summary>通道可用（已握手）。</summary>
    bool IsConnected { get; }

    /// <summary>通道可用性变化（true=已握手）。</summary>
    event Action<bool>? ConnectionChanged;

    /// <summary>对端推送的事件（topic + payload）。</summary>
    event Func<string, JsonNode?, Task>? Notification;

    /// <summary>建立通道；宿主方向会同时拉起原生进程并等待握手。</summary>
    Task ConnectAsync(CancellationToken cancellationToken = default);

    /// <summary>调用对端方法，返回原始结果。</summary>
    Task<JsonNode?> CallAsync(
        string method,
        JsonNode? parameters = null,
        CancellationToken cancellationToken = default);
}

/// <summary>把 <see cref="JsonRpcClientLink"/> 适配成 <see cref="IInterconnectChannel"/>。</summary>
public sealed class JsonRpcClientChannel(JsonRpcClientLink link) : IInterconnectChannel
{
    public bool IsConnected => link.IsConnected && link.IsHandshaked;

    public event Action<bool>? ConnectionChanged
    {
        add => link.ConnectionChanged += value;
        remove => link.ConnectionChanged -= value;
    }

    public event Func<string, JsonNode?, Task>? Notification
    {
        add => link.Notification += value;
        remove => link.Notification -= value;
    }

    public Task ConnectAsync(CancellationToken cancellationToken = default)
        => link.ConnectAsync(cancellationToken);

    public Task<JsonNode?> CallAsync(
        string method,
        JsonNode? parameters = null,
        CancellationToken cancellationToken = default)
        => link.CallAsync(method, parameters, null, cancellationToken);

    public ValueTask DisposeAsync() => link.DisposeAsync();
}
