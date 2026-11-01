using System.Text.Json.Nodes;

namespace MiHome.Interconnect.SmartShare;

/// <summary>
/// <c>smartshare.distributedFile.*</c>（Lyra 虚拟盘）补全。
/// 这 5 个方法在反编译的客户端里只以常量形式出现（<c>DistributedFileProtocol.cs</c>），
/// 没有调用点；参数按宿主命名与同族（<c>server.enable</c> / <c>miTrust.*</c>）推断，属 B 级。
/// 真实生效依赖 Lyra / VFS 驱动与 <c>distfile.exe</c>，宿主未就绪时会返回错误或静默降级。
/// </summary>
public sealed partial class SmartShareGateway
{
    /// <summary>初始化分布式文件服务（B 级，无参数）。</summary>
    public Task<bool> InitDistributedFileServerAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.DistributedFileServerInit, null, cancellationToken);

    /// <summary>开/关分布式文件服务（B 级：<c>{enabled}</c>）。</summary>
    public Task<bool> EnableDistributedFileServerAsync(bool enabled, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.DistributedFileServerEnable,
            new JsonObject { ["enabled"] = enabled },
            cancellationToken);

    /// <summary>发起远端访问鉴权（B 级：<c>{deviceId}</c>）。</summary>
    public Task<bool> StartDistributedFileAccessAuthenticationAsync(
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.DistributedFileStartAccessAuthentication,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken);
    }

    /// <summary>取消远端访问鉴权（B 级，无参数）。</summary>
    public Task<bool> CancelDistributedFileAccessAuthenticationAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.DistributedFileCancelAuthentication, null, cancellationToken);

    /// <summary>回传文件共享提示结果（B 级：<c>{requestId, accept}</c>）。</summary>
    public Task<bool> RespondDistributedFileToastAsync(
        string requestId,
        bool accept,
        CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.DistributedFileToastResponse,
            new JsonObject { ["requestId"] = requestId ?? string.Empty, ["accept"] = accept },
            cancellationToken);
}
