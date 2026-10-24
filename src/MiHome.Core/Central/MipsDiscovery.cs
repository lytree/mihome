using System.Net;
using System.Net.Sockets;
using System.Numerics;
using MiHome.Local;

namespace MiHome.Central;

/// <summary>从 mDNS <c>profile</c> 字段解出的网关身份。</summary>
/// <param name="Did">网关 did。</param>
/// <param name="GroupId">家庭 group id（小写十六进制）。</param>
/// <param name="Role">1 表示主网关。</param>
/// <param name="SuiteMqtt">是否支持本地 MQTT 套件。</param>
public sealed record MipsProfile(string Did, string GroupId, int Role, bool SuiteMqtt);

/// <summary>发现到的中枢网关。</summary>
public sealed record MipsServiceInfo
{
    /// <summary>mDNS 实例名。</summary>
    public required string Name { get; init; }

    /// <summary>IPv4 地址。</summary>
    public required string Address { get; init; }

    /// <summary>MQTT over TLS 端口。</summary>
    public required int Port { get; init; }

    /// <summary>网关 did。</summary>
    public required string Did { get; init; }

    /// <summary>家庭 group id。</summary>
    public required string GroupId { get; init; }

    /// <summary>网关角色，1 为主网关。</summary>
    public int Role { get; init; }

    /// <summary>是否支持本地 MQTT。</summary>
    public bool SuiteMqtt { get; init; }

    /// <summary>mDNS 主机名。</summary>
    public string? Server { get; init; }

    /// <summary>能否作为本地控制入口（必须同时是主网关且支持 MQTT）。</summary>
    public bool IsUsable => Role == 1 && SuiteMqtt;

    /// <inheritdoc />
    public override string ToString()
        => $"{Address}:{Port} group={GroupId} did={Did} role={Role} mqtt={SuiteMqtt}";
}

/// <summary>
/// 中枢网关发现：mDNS 查询 <c>_miot-central._tcp.local</c>，从 TXT 的 <c>profile</c> 字段解出身份。
/// </summary>
/// <remarks>
/// <para>
/// <c>profile</c> 是 Base64 编码的 24 字节二进制块，布局（与官方实现一致）：
/// </para>
/// <list type="number">
/// <item>字节 1–8：网关 did，大端无符号整数</item>
/// <item>字节 9–16：group id，倒序后转十六进制</item>
/// <item>字节 20 高 4 位：网关角色（1 = 主网关）</item>
/// <item>字节 22 的第 1 位：是否支持 MQTT 套件</item>
/// </list>
/// </remarks>
public static class MipsDiscovery
{
    /// <summary>中枢网关的 mDNS 服务类型。</summary>
    public const string MdnsService = "_miot-central._tcp.local";

    /// <summary>mDNS 组播地址。</summary>
    public static readonly IPAddress MdnsGroup = IPAddress.Parse("224.0.0.251");

    /// <summary>mDNS 端口。</summary>
    public const int MdnsPort = 5353;

    /// <summary>查询指定设备的事件流。</summary>
    /// <param name="timeout">收集时长，默认 5 秒（mDNS 常分多个包回应）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static async Task<IReadOnlyList<MipsServiceInfo>> DiscoverAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var wait = timeout ?? TimeSpan.FromSeconds(5);
        var query = BuildQuery();
        var collector = new MipsDnsCollector();

        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));

        try
        {
            udp.JoinMulticastGroup(MdnsGroup);
        }
        catch (SocketException)
        {
            // 虚拟网卡可能不支持加入组播，仍可收单播响应
        }

        await udp.SendAsync(query, new IPEndPoint(MdnsGroup, MdnsPort), cancellationToken).ConfigureAwait(false);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(wait);

        while (true)
        {
            UdpReceiveResult received;
            try
            {
                received = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }

            collector.Add(received.Buffer);
        }

        return collector.Build(Resolve);
    }

    /// <summary>构造 <c>_miot-central._tcp.local</c> 的 PTR 查询报文。</summary>
    public static byte[] BuildQuery()
    {
        var name = MiioDiscovery.EncodeName(MdnsService);
        var packet = new byte[12 + name.Length + 4];

        packet[5] = 0x01; // QDCOUNT = 1
        name.CopyTo(packet, 12);

        var tail = packet.Length - 4;
        packet[tail] = 0x00;
        packet[tail + 1] = 0x0C; // PTR
        packet[tail + 2] = 0x00;
        packet[tail + 3] = 0x01; // IN

        return packet;
    }

    /// <summary>解析单个 mDNS 报文（测试用；实际发现会合并多个报文）。</summary>
    public static IReadOnlyList<MipsServiceInfo> ParseResponse(
        ReadOnlySpan<byte> packet,
        Func<string, IPAddress?>? resolve = null)
    {
        var collector = new MipsDnsCollector();
        collector.Add(packet);
        return collector.Build(resolve);
    }

    /// <summary>解码 TXT 里的 <c>profile</c> 字段。</summary>
    public static MipsProfile DecodeProfile(string base64)
    {
        ArgumentException.ThrowIfNullOrEmpty(base64);

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64);
        }
        catch (FormatException ex)
        {
            throw new MipsException($"profile 不是合法 Base64：{ex.Message}", ex);
        }

        if (bytes.Length < 23)
        {
            throw new MipsException($"profile 长度不足：{bytes.Length} 字节");
        }

        var did = new BigInteger(bytes.AsSpan(1, 8), isUnsigned: true, isBigEndian: true).ToString();

        var group = bytes.AsSpan(9, 8).ToArray();
        Array.Reverse(group);
        var groupId = Convert.ToHexString(group).ToLowerInvariant();

        var role = bytes[20] >> 4;
        var suiteMqtt = ((bytes[22] >> 1) & 0x01) == 0x01;

        return new MipsProfile(did, groupId, role, suiteMqtt);
    }

    private static IPAddress? Resolve(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return null;
        }

        try
        {
            foreach (var address in Dns.GetHostAddresses(host))
            {
                if (address.AddressFamily == AddressFamily.InterNetwork)
                {
                    return address;
                }
            }
        }
        catch (SocketException)
        {
            // 解析失败按没有地址处理，调用方会跳过该条目
        }

        return null;
    }
}

/// <summary>
/// mDNS 报文累加器：把分散在多个响应包里的 PTR / SRV / TXT / A 记录拼成完整的服务条目。
/// </summary>
internal sealed class MipsDnsCollector
{
    private readonly Dictionary<string, (string Target, int Port)> _srv = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, string>> _txt = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IPAddress> _addresses = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _instances = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>吸收一个 DNS 报文；格式异常时安静跳过（mDNS 允许无关报文）。</summary>
    public void Add(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 12)
        {
            return;
        }

        var questions = MiioDiscovery.ReadU16(packet, 4);
        var answers = MiioDiscovery.ReadU16(packet, 6);
        var offset = 12;

        for (var i = 0; i < questions && offset < packet.Length; i++)
        {
            MiioDiscovery.ReadName(packet, ref offset);
            offset += 4;
        }

        for (var i = 0; i < answers && offset + 10 <= packet.Length; i++)
        {
            var name = MiioDiscovery.ReadName(packet, ref offset);
            if (offset + 10 > packet.Length)
            {
                break;
            }

            var type = MiioDiscovery.ReadU16(packet, offset);
            var length = MiioDiscovery.ReadU16(packet, offset + 8);
            var dataStart = offset + 10;
            if (dataStart + length > packet.Length)
            {
                break;
            }

            var data = packet.Slice(dataStart, length);
            switch (type)
            {
                case 1 when length == 4:
                    _addresses[name] = new IPAddress(data);
                    break;

                case 12 when length > 0: // PTR
                {
                    var pointerOffset = dataStart;
                    var instance = MiioDiscovery.ReadName(packet, ref pointerOffset);
                    if (!string.IsNullOrEmpty(instance))
                    {
                        _instances.Add(instance);
                    }

                    break;
                }

                case 16: // TXT
                    _txt[name] = MiioDiscovery.ParseTxt(data);
                    break;

                case 33 when length >= 7: // SRV
                {
                    var port = MiioDiscovery.ReadU16(packet, dataStart + 4);
                    var targetOffset = dataStart + 6;
                    var target = MiioDiscovery.ReadName(packet, ref targetOffset);
                    _srv[name] = (target, port);
                    break;
                }
            }

            offset = dataStart + length;
        }
    }

    /// <summary>把已收集的记录组装成服务条目。</summary>
    public IReadOnlyList<MipsServiceInfo> Build(Func<string, IPAddress?>? resolve = null)
    {
        var result = new List<MipsServiceInfo>();

        foreach (var (name, (target, port)) in _srv)
        {
            if (!_txt.TryGetValue(name, out var txt) || !txt.TryGetValue("profile", out var profile))
            {
                continue;
            }

            MipsProfile decoded;
            try
            {
                decoded = MipsDiscovery.DecodeProfile(profile);
            }
            catch (MipsException)
            {
                continue;
            }

            var address = Find(target) ?? Find(name) ?? resolve?.Invoke(target) ?? resolve?.Invoke(name);
            if (address is null)
            {
                continue;
            }

            result.Add(new MipsServiceInfo
            {
                Name = ShortName(name),
                Address = address.ToString(),
                Port = port,
                Did = decoded.Did,
                GroupId = decoded.GroupId,
                Role = decoded.Role,
                SuiteMqtt = decoded.SuiteMqtt,
                Server = target,
            });
        }

        return result
            .GroupBy(s => s.GroupId, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(s => s.GroupId, StringComparer.Ordinal)
            .ToList();
    }

    private IPAddress? Find(string name) => _addresses.TryGetValue(name, out var address) ? address : null;

    private static string ShortName(string instance)
    {
        var dot = instance.IndexOf('.', StringComparison.Ordinal);
        return dot > 0 ? instance[..dot] : instance;
    }
}
