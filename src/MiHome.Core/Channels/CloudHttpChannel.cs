using MiHome.Cloud;
using MiHome.Cloud.Models;

namespace MiHome.Channels;

/// <summary>
/// 米家云 HTTP 通道：包装 <see cref="MijiaApiClient"/>，覆盖全部设备，通常作为最后的兜底。
/// </summary>
public sealed class CloudHttpChannel : IDeviceChannel
{
    private readonly MijiaApiClient _api;

    public CloudHttpChannel(MijiaApiClient api) =>
        _api = api ?? throw new ArgumentNullException(nameof(api));

    /// <inheritdoc />
    public ChannelKind Kind => ChannelKind.CloudHttp;

    /// <inheritdoc />
    public string Name => "米家云 HTTP";

    /// <summary>底层的云客户端。</summary>
    public MijiaApiClient Api => _api;

    /// <inheritdoc />
    public IObservable<DeviceEvent>? Events => null;

    /// <inheritdoc />
    public bool CanHandle(string did) => true;

    /// <inheritdoc />
    public async Task<List<PropertyResult>> GetPropertiesAsync(
        IReadOnlyList<PropertyRequest> requests,
        CancellationToken cancellationToken = default)
    {
        var results = await _api.GetPropertiesAsync(requests, cancellationToken).ConfigureAwait(false);
        FillDid(results, requests.Select(r => r.Did));
        return results;
    }

    /// <inheritdoc />
    public Task<List<ActionResult>> SetPropertiesAsync(
        IReadOnlyList<PropertyWrite> writes,
        CancellationToken cancellationToken = default)
        => _api.SetPropertiesAsync(writes, cancellationToken);

    /// <inheritdoc />
    public Task<ActionResult> RunActionAsync(
        string did,
        int siid,
        int aiid,
        IReadOnlyList<object?>? arguments = null,
        CancellationToken cancellationToken = default)
        => _api.RunActionAsync(did, siid, aiid, arguments, cancellationToken);

    /// <summary>单设备请求时补齐响应里缺失的 did（云端通常已返回）。</summary>
    internal static void FillDid(IEnumerable<PropertyResult> results, IEnumerable<string> dids)
    {
        var distinct = dids.Distinct(StringComparer.Ordinal).Take(2).ToList();
        if (distinct.Count != 1)
        {
            return;
        }

        foreach (var result in results)
        {
            result.Did ??= distinct[0];
        }
    }
}
