using System.Text.Json.Nodes;
using MiHome.Devices;
using MiHome.Json;

namespace MiHome.Local;

/// <summary>
/// 用局域网 <see cref="MiioClient"/> 实现 <see cref="IMiioTransport"/>，
/// 让 miio2miot 适配层可以直接对真机读写原始 miIO 属性。
/// </summary>
public sealed class MiioClientTransport : IMiioTransport
{
    private readonly MiioClient _client;

    public MiioClientTransport(MiioClient client) =>
        _client = client ?? throw new ArgumentNullException(nameof(client));

    /// <summary>底层的 miIO 客户端。</summary>
    public MiioClient Client => _client;

    /// <inheritdoc />
    public async Task<IReadOnlyList<object?>> GetMiioPropsAsync(
        IReadOnlyList<string> properties,
        int? maxProperties = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(properties);
        if (properties.Count == 0)
        {
            return Array.Empty<object?>();
        }

        // 按 maxProperties 分片，避免单个 UDP 包过大被设备丢弃
        var chunkSize = maxProperties is > 0 and var size ? size : properties.Count;
        var result = new List<object?>(properties.Count);

        for (var offset = 0; offset < properties.Count; offset += chunkSize)
        {
            var chunk = properties.Skip(offset).Take(chunkSize).ToList();
            var parameters = new JsonArray();
            foreach (var property in chunk)
            {
                parameters.Add(property);
            }

            var node = await _client
                .SendForResultAsync("get_prop", parameters, 3, cancellationToken)
                .ConfigureAwait(false);

            var values = ToList(node);
            for (var i = 0; i < chunk.Count; i++)
            {
                result.Add(i < values.Count ? values[i] : null);
            }
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<object?> SendMiioCommandAsync(
        string method,
        IReadOnlyList<object?> parameters,
        CancellationToken cancellationToken = default)
    {
        JsonNode? payload = null;
        if (parameters.Count > 0)
        {
            var array = new JsonArray();
            foreach (var parameter in parameters)
            {
                array.Add(JsonClr.FromClr(parameter));
            }

            payload = array;
        }

        var node = await _client
            .SendForResultAsync(method, payload, 3, cancellationToken)
            .ConfigureAwait(false);
        return ToClr(node);
    }

    private static object? ToClr(JsonNode? node) => node switch
    {
        null => null,
        JsonArray array => array.Select(ToClr).ToList(),
        JsonObject obj => obj.ToDictionary(kv => kv.Key, kv => ToClr(kv.Value), StringComparer.Ordinal),
        _ => JsonClr.ToClr(node),
    };

    private static List<object?> ToList(JsonNode? node) => node switch
    {
        JsonArray array => array.Select(ToClr).ToList(),
        null => new List<object?>(),
        _ => new List<object?> { ToClr(node) },
    };
}
