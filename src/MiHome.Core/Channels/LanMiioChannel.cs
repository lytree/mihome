using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Cloud.Models;
using MiHome.Json;
using MiHome.Local;

namespace MiHome.Channels;

/// <summary>
/// 局域网 miIO 通道：按 did 维护「IP + token」，直接通过 UDP 54321 读写属性与执行动作。
/// </summary>
/// <remarks>
/// 只服务已登记的设备（<see cref="CanHandle"/> 为 <c>true</c>），BLE / Zigbee 子设备没有 IP，不能走这条通道。
/// 设备离线时抛出 <see cref="MiioException"/>（<see cref="MiioException.IsOffline"/> 为 <c>true</c>），
/// 路由器据此切换到云端。
/// </remarks>
public sealed class LanMiioChannel : IDeviceChannel
{
    private readonly Dictionary<string, MiioClient> _clients = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <inheritdoc />
    public ChannelKind Kind => ChannelKind.LanMiio;

    /// <inheritdoc />
    public string Name => "局域网 miIO";

    /// <inheritdoc />
    public IObservable<DeviceEvent>? Events => null;

    /// <summary>已登记的设备 did。</summary>
    public IReadOnlyCollection<string> DeviceIds
    {
        get
        {
            lock (_gate)
            {
                return _clients.Keys.ToArray();
            }
        }
    }

    /// <summary>登记设备。</summary>
    public LanMiioChannel Add(
        string did,
        string host,
        string token,
        int port = MiioProtocol.DefaultPort,
        TimeSpan? timeout = null,
        Action<string>? log = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(did);
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        var client = new MiioClient(host, token, port, timeout);
        if (log is not null)
        {
            client.Log = log;
        }

        lock (_gate)
        {
            _clients[did] = client;
        }

        return this;
    }

    /// <summary>从云端设备信息登记（读取 <c>localip</c> 与 <c>token</c> 字段）。</summary>
    public LanMiioChannel Add(DeviceInfo device, string? token = null, TimeSpan? timeout = null, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(device);

        var did = device.Did ?? throw new ArgumentException("设备信息缺少 did", nameof(device));
        var host = GetLocalIp(device) ?? throw new ArgumentException($"设备 {did} 没有局域网地址（localip）", nameof(device));
        var actualToken = token ?? GetToken(device) ?? throw new ArgumentException($"设备 {did} 没有 token，请在参数中显式提供", nameof(device));

        return Add(did, host, actualToken, MiioProtocol.DefaultPort, timeout, log);
    }

    /// <summary>批量登记。</summary>
    public LanMiioChannel AddRange(IEnumerable<DeviceInfo> devices, TimeSpan? timeout = null, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(devices);

        foreach (var device in devices)
        {
            if (device.Did is { Length: > 0 } && GetLocalIp(device) is not null && GetToken(device) is not null)
            {
                Add(device, timeout: timeout, log: log);
            }
        }

        return this;
    }

    /// <summary>移除设备。</summary>
    public bool Remove(string did)
    {
        lock (_gate)
        {
            return _clients.Remove(did);
        }
    }

    /// <summary>清空登记。</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _clients.Clear();
        }
    }

    /// <summary>取底层客户端（未登记时为 <c>null</c>）。</summary>
    public MiioClient? GetClient(string did)
    {
        lock (_gate)
        {
            return _clients.TryGetValue(did, out var client) ? client : null;
        }
    }

    /// <inheritdoc />
    public bool CanHandle(string did)
    {
        lock (_gate)
        {
            return _clients.ContainsKey(did);
        }
    }

    /// <inheritdoc />
    public async Task<List<PropertyResult>> GetPropertiesAsync(
        IReadOnlyList<PropertyRequest> requests,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var results = new List<PropertyResult>(requests.Count);

        foreach (var group in requests.GroupBy(r => r.Did, StringComparer.Ordinal))
        {
            var client = GetClient(group.Key)
                         ?? throw new ChannelUnavailableException(Kind, $"设备 {group.Key} 未配置局域网地址或 token");

            var properties = group.Select(r => (r.Siid, r.Piid)).ToList();
            var values = await client.GetPropertiesAsync(group.Key, properties, cancellationToken).ConfigureAwait(false);

            foreach (var value in values)
            {
                value.Did ??= group.Key;
                results.Add(value);
            }

            // 设备漏回的属性补一条失败结果，保持「请求 → 结果」一一对应
            foreach (var request in group)
            {
                if (!values.Any(v => v.Siid == request.Siid && v.Piid == request.Piid))
                {
                    results.Add(new PropertyResult
                    {
                        Did = group.Key,
                        Siid = request.Siid,
                        Piid = request.Piid,
                        Code = -1,
                    });
                }
            }
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<List<ActionResult>> SetPropertiesAsync(
        IReadOnlyList<PropertyWrite> writes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writes);
        var results = new List<ActionResult>(writes.Count);

        foreach (var group in writes.GroupBy(w => w.Did, StringComparer.Ordinal))
        {
            var client = GetClient(group.Key)
                         ?? throw new ChannelUnavailableException(Kind, $"设备 {group.Key} 未配置局域网地址或 token");

            var node = await client.SetPropertiesAsync(group.Key, group.ToList(), cancellationToken).ConfigureAwait(false);
            if (node is not JsonArray array)
            {
                throw new ChannelUnavailableException(Kind, $"设备 {group.Key} 未返回写入结果");
            }

            foreach (var item in array)
            {
                results.Add(ToActionResult(item, group.Key));
            }
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<ActionResult> RunActionAsync(
        string did,
        int siid,
        int aiid,
        IReadOnlyList<object?>? arguments = null,
        CancellationToken cancellationToken = default)
    {
        var client = GetClient(did)
                     ?? throw new ChannelUnavailableException(Kind, $"设备 {did} 未配置局域网地址或 token");

        var node = await client.RunActionAsync(did, siid, aiid, arguments, cancellationToken).ConfigureAwait(false);
        var first = node is JsonArray array ? array.FirstOrDefault() : node;

        var result = ToActionResult(first, did, siid);
        result.Aiid ??= aiid;
        return result;
    }

    /// <summary>读取设备信息中的局域网地址（<c>localip</c>）。</summary>
    public static string? GetLocalIp(DeviceInfo device)
        => GetAdditional(device, "localip") ?? GetAdditional(device, "local_ip");

    /// <summary>读取设备信息中的 token。</summary>
    public static string? GetToken(DeviceInfo device)
        => GetAdditional(device, "token");

    private static ActionResult ToActionResult(JsonNode? node, string did, int siid = 0)
    {
        if (node is JsonObject obj && obj.Deserialize<ActionResult>(JsonDefaults.Model) is { } parsed)
        {
            parsed.Did ??= did;
            if (parsed.Siid == 0)
            {
                parsed.Siid = siid;
            }

            return parsed;
        }

        return new ActionResult
        {
            Did = did,
            Siid = siid,
            Code = -1,
            Message = "设备返回了无法解析的结果",
        };
    }

    private static string? GetAdditional(DeviceInfo device, string key)
        => device.Additional is not null && device.Additional.TryGetValue(key, out var value)
            ? value.ToString()
            : null;
}
