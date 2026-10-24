using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Cloud.Models;
using MiHome.Json;

namespace MiHome.Local;

/// <summary>
/// 局域网 miIO 客户端：握手、加解密、重试与属性/动作调用。
/// </summary>
/// <remarks>
/// 通过 UDP 54321 端口与设备通信，需要设备的 16 字节 token。
/// 首次调用会自动发送 HELLO 握手包获取 deviceId 与设备时间偏移。
/// </remarks>
public sealed class MiioClient
{
    private readonly string _token;
    private readonly IPEndPoint _endpoint;
    private double? _deltaTs;

    /// <summary>创建设备连接。</summary>
    /// <param name="host">设备 IP 或主机名。</param>
    /// <param name="token">32 位十六进制 token。</param>
    /// <param name="port">UDP 端口，默认 54321。</param>
    /// <param name="timeout">单次收发超时，默认 3 秒。</param>
    public MiioClient(string host, string token, int port = MiioProtocol.DefaultPort, TimeSpan? timeout = null)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new ArgumentException("host 不能为空", nameof(host));
        }

        Host = host;
        _token = token ?? throw new ArgumentNullException(nameof(token));
        Timeout = timeout ?? TimeSpan.FromSeconds(3);

        var address = Resolve(host);
        _endpoint = new IPEndPoint(address, port);
    }

    /// <summary>设备地址。</summary>
    public string Host { get; }

    /// <summary>UDP 端口。</summary>
    public int Port => _endpoint.Port;

    /// <summary>收发超时。</summary>
    public TimeSpan Timeout { get; set; }

    /// <summary>握手得到的设备 ID（未握手时为 <c>null</c>）。</summary>
    public int? DeviceId { get; private set; }

    /// <summary>是否已获取时间偏移。</summary>
    public bool IsHandshaked => _deltaTs is not null;

    /// <summary>调试日志回调。</summary>
    public Action<string>? Log { get; set; }

    /// <summary>发送 HELLO 并记录 deviceId / 时间偏移；设备无响应时返回 <c>false</c>。</summary>
    public async Task<bool> PingAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var buffer = await ExchangeAsync(MiioProtocol.Hello(), cancellationToken).ConfigureAwait(false);
            if (buffer is null || buffer.Length < 32 || buffer[0] != 0x21 || buffer[1] != 0x31)
            {
                return false;
            }

            var (deviceId, timestamp) = MiioProtocol.ReadHeader(buffer);
            DeviceId = deviceId;
            _deltaTs = NowSeconds() - timestamp;
            Log?.Invoke($"{Host} | ping ok, device_id={deviceId}, delta={_deltaTs:F1}s");
            return true;
        }
        catch (Exception ex)
        {
            Log?.Invoke($"{Host} | ping failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 发送命令并返回完整响应（可能包含 <c>error</c> 字段）。设备离线时返回 <c>null</c>。
    /// </summary>
    public async Task<JsonObject?> SendAsync(
        string method,
        JsonNode? parameters = null,
        int tries = 3,
        CancellationToken cancellationToken = default)
    {
        var pings = 0;

        for (var attempt = 1; attempt <= tries; attempt++)
        {
            try
            {
                if (_deltaTs is null && !await PingAsync(cancellationToken).ConfigureAwait(false))
                {
                    pings++;
                    continue;
                }

                var messageId = Random.Shared.Next(100_000_000, 1_000_000_000);
                var timestamp = (long)Math.Round(NowSeconds() - (_deltaTs ?? 0));
                var packet = MiioProtocol.Pack(_token, DeviceId ?? 0, messageId, timestamp, method, parameters);

                var buffer = await ExchangeAsync(packet, cancellationToken).ConfigureAwait(false);
                if (buffer is null)
                {
                    Log?.Invoke($"{Host} | timeout #{attempt} for {method}");
                    _deltaTs = null;
                    continue;
                }

                var data = MiioProtocol.Unpack(_token, buffer);
                if (data.Count == 0)
                {
                    // 部分固件在无外网时返回空响应
                    return new JsonObject { ["result"] = string.Empty };
                }

                if (data["id"]?.GetValue<int>() == messageId)
                {
                    Log?.Invoke($"{Host} | {method} -> ok");
                    return data;
                }

                Log?.Invoke($"{Host} | wrong message id");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log?.Invoke($"{Host} | {method} failed: {ex.Message}");
            }

            _deltaTs = null;
        }

        Log?.Invoke(pings >= 2 ? $"{Host} | device offline" : $"{Host} | no answer on {method}");
        return null;
    }

    /// <summary>发送命令并返回 <c>result</c> 节点；设备离线或返回错误时抛出异常。</summary>
    public async Task<JsonNode?> SendForResultAsync(
        string method,
        JsonNode? parameters = null,
        int tries = 3,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(method, parameters, tries, cancellationToken).ConfigureAwait(false);
        if (response is null)
        {
            throw new MiioException($"设备 {Host} 无响应（离线、IP 变更或 token 错误）") { IsOffline = true };
        }

        if (response["error"] is JsonObject error)
        {
            var code = error["code"]?.GetValue<int>() ?? 0;
            var message = error["message"]?.ToString() ?? "unknown";
            throw new MiioException($"设备 {Host} 返回错误：{message} (code={code})");
        }

        return response["result"];
    }

    /// <summary>发送大量参数，按 <paramref name="chunkSize"/> 分片（默认 15 条/包）。</summary>
    public async Task<JsonArray> SendBulkAsync(
        string method,
        IReadOnlyList<JsonObject> parameters,
        int chunkSize = 15,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (chunkSize <= 0)
        {
            chunkSize = 15;
        }

        var result = new JsonArray();
        for (var offset = 0; offset < parameters.Count; offset += chunkSize)
        {
            var chunk = new JsonArray();
            foreach (var item in parameters.Skip(offset).Take(chunkSize))
            {
                chunk.Add(item.DeepClone());
            }

            var response = await SendAsync(method, chunk, 3, cancellationToken).ConfigureAwait(false);
            if (response?["result"] is not JsonArray array)
            {
                throw new MiioException($"设备 {Host} 未返回有效结果（方法 {method}）");
            }

            foreach (var item in array.ToList())
            {
                if (item is not null)
                {
                    result.Add(item.DeepClone());
                }
            }
        }

        return result;
    }

    /// <summary>读取设备信息（相当于 <c>miIO.info</c>，可用于校验 token）。</summary>
    public async Task<JsonObject?> InfoAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendAsync("miIO.info", null, 3, cancellationToken).ConfigureAwait(false);
        return response?["result"] as JsonObject;
    }

    /// <summary>读取属性（局域网直连）。</summary>
    public async Task<List<PropertyResult>> GetPropertiesAsync(
        string did,
        IReadOnlyList<(int Siid, int Piid)> properties,
        CancellationToken cancellationToken = default)
    {
        var parameters = new JsonArray();
        foreach (var (siid, piid) in properties)
        {
            parameters.Add(new JsonObject { ["did"] = did, ["siid"] = siid, ["piid"] = piid });
        }

        var result = await SendForResultAsync("get_properties", parameters, 3, cancellationToken).ConfigureAwait(false);
        return ToList<PropertyResult>(result);
    }

    /// <summary>写入属性（局域网直连，单条）。</summary>
    public Task<JsonNode?> SetPropertyAsync(string did, int siid, int piid, object? value, CancellationToken cancellationToken = default)
        => SetPropertiesAsync(did, new[] { new PropertyWrite(did, siid, piid, value) }, cancellationToken);

    /// <summary>批量写入属性（局域网直连，自动分片）。</summary>
    public async Task<JsonNode?> SetPropertiesAsync(string did, IReadOnlyList<PropertyWrite> writes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writes);

        var parameters = writes.Select(write => new JsonObject
        {
            ["did"] = string.IsNullOrEmpty(write.Did) ? did : write.Did,
            ["siid"] = write.Siid,
            ["piid"] = write.Piid,
            ["value"] = JsonClr.FromClr(write.Value),
        }).ToList();

        return await SendBulkAsync("set_properties", parameters, 15, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>执行动作（局域网直连）。</summary>
    public async Task<JsonNode?> RunActionAsync(
        string did,
        int siid,
        int aiid,
        IReadOnlyList<object?>? arguments = null,
        CancellationToken cancellationToken = default)
    {
        var parameter = new JsonObject
        {
            ["did"] = did,
            ["siid"] = siid,
            ["aiid"] = aiid,
        };

        if (arguments is { Count: > 0 })
        {
            var array = new JsonArray();
            foreach (var argument in arguments)
            {
                array.Add(JsonClr.FromClr(argument));
            }

            parameter["in"] = array;
        }

        var parameters = new JsonArray { parameter };
        return await SendForResultAsync("action", parameters, 3, cancellationToken).ConfigureAwait(false);
    }

    private async Task<byte[]?> ExchangeAsync(byte[] payload, CancellationToken cancellationToken)
    {
        using var udp = new UdpClient(_endpoint.AddressFamily);
        udp.Connect(_endpoint);

        try
        {
            await udp.SendAsync(payload, cancellationToken).ConfigureAwait(false);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(Timeout);
            var received = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
            return received.Buffer;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (SocketException)
        {
            return null;
        }
    }

    private static List<T> ToList<T>(JsonNode? node) where T : class
    {
        var list = new List<T>();
        if (node is not JsonArray array)
        {
            return list;
        }

        foreach (var item in array)
        {
            if (item.Deserialize<T>(JsonDefaults.Model) is { } value)
            {
                list.Add(value);
            }
        }

        return list;
    }

    private static double NowSeconds() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    private static IPAddress Resolve(string host)
    {
        if (IPAddress.TryParse(host, out var address))
        {
            return address;
        }

        var addresses = Dns.GetHostAddresses(host);
        var ipv4 = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
        return ipv4 ?? addresses.FirstOrDefault() ?? throw new MiioException($"无法解析主机名 {host}");
    }
}
