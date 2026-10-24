using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace MiHome.Local;

/// <summary>发现到的局域网 miIO 设备。</summary>
public sealed record DiscoveredMiioDevice
{
    /// <summary>miIO 设备 ID（广播握手得到；mDNS 发现时为 0）。</summary>
    public int DeviceId { get; init; }

    /// <summary>IPv4 地址。</summary>
    public required string Address { get; init; }

    /// <summary>UDP 端口。</summary>
    public int Port { get; init; } = MiioProtocol.DefaultPort;

    /// <summary>32 位十六进制 token；设备已绑定小米账号时握手不返回（为 <c>null</c>）。</summary>
    public string? Token { get; init; }

    /// <summary>mDNS 实例名（如 <c>lamp</c>）。</summary>
    public string? Name { get; init; }

    /// <summary>mDNS TXT 记录中的型号。</summary>
    public string? Model { get; init; }

    /// <summary>是否已绑定账号（握手未回传 token 即视为已绑定，token 需要从云端获取）。</summary>
    public bool IsBound => Token is null;

    /// <inheritdoc />
    public override string ToString() => $"{Address}:{Port} id={DeviceId} {(IsBound ? "(已绑定)" : Token)}";
}

/// <summary>
/// 局域网设备发现：UDP 广播 HELLO 握手，以及 mDNS（<c>_miio._udp.local</c>）查询。
/// </summary>
/// <remarks>
/// 两种方式互补：握手能得到 deviceId 与（未绑定设备的）token，
/// mDNS 能得到实例名、型号与端口；已绑定设备的 token 只能从米家云设备列表获取。
/// </remarks>
public static class MiioDiscovery
{
    /// <summary>miIO 的 mDNS 服务类型。</summary>
    public const string MdnsService = "_miio._udp.local";

    /// <summary>mDNS 组播地址。</summary>
    public static readonly IPAddress MdnsGroup = IPAddress.Parse("224.0.0.251");

    /// <summary>mDNS 端口。</summary>
    public const int MdnsPort = 5353;

    /// <summary>广播 HELLO 并收集响应。</summary>
    /// <param name="timeout">收集时长，默认 5 秒。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static async Task<IReadOnlyList<DiscoveredMiioDevice>> DiscoverAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var wait = timeout ?? TimeSpan.FromSeconds(5);
        var hello = MiioProtocol.Hello();
        var found = new Dictionary<string, DiscoveredMiioDevice>(StringComparer.Ordinal);

        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.EnableBroadcast = true;
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));

        foreach (var target in BroadcastAddresses())
        {
            try
            {
                await udp.SendAsync(hello, new IPEndPoint(target, MiioProtocol.DefaultPort), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (SocketException)
            {
                // 该网卡不支持广播，换下一个
            }
        }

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

            var device = ParseHelloResponse(
                received.Buffer,
                received.RemoteEndPoint.Address.ToString(),
                received.RemoteEndPoint.Port);

            if (device is not null)
            {
                found[$"{device.DeviceId}@{device.Address}"] = device;
            }
        }

        return found.Values.OrderBy(d => d.Address, StringComparer.Ordinal).ToList();
    }

    /// <summary>通过 mDNS 查询 <c>_miio._udp.local</c>。</summary>
    /// <param name="timeout">收集时长，默认 3 秒。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static async Task<IReadOnlyList<DiscoveredMiioDevice>> DiscoverMdnsAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var wait = timeout ?? TimeSpan.FromSeconds(3);
        var query = BuildMdnsQuery();
        var found = new Dictionary<string, DiscoveredMiioDevice>(StringComparer.Ordinal);

        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));

        try
        {
            udp.JoinMulticastGroup(MdnsGroup);
        }
        catch (SocketException)
        {
            // 部分虚拟网卡不支持加入组播，仍可发送查询并接收单播响应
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

            foreach (var device in ParseMdnsResponse(received.Buffer))
            {
                found[device.Address] = device;
            }
        }

        return found.Values.OrderBy(d => d.Address, StringComparer.Ordinal).ToList();
    }

    /// <summary>解析 HELLO 响应（32 字节头）。非 miIO 报文或哨兵 deviceId 返回 <c>null</c>。</summary>
    public static DiscoveredMiioDevice? ParseHelloResponse(
        ReadOnlySpan<byte> packet,
        string address,
        int port = MiioProtocol.DefaultPort)
    {
        if (packet.Length < 32 || packet[0] != 0x21 || packet[1] != 0x31)
        {
            return null;
        }

        var (deviceId, _) = MiioProtocol.ReadHeader(packet);
        if (deviceId is 0 or -1)
        {
            return null;
        }

        string? token = null;
        var tokenBytes = packet.Slice(16, 16);
        var allOnes = true;
        foreach (var b in tokenBytes)
        {
            if (b != 0xFF)
            {
                allOnes = false;
                break;
            }
        }

        if (!allOnes)
        {
            token = Convert.ToHexString(tokenBytes).ToLowerInvariant();
        }

        return new DiscoveredMiioDevice
        {
            DeviceId = deviceId,
            Address = address,
            Port = port,
            Token = token,
        };
    }

    /// <summary>构造 mDNS PTR 查询报文（<c>_miio._udp.local</c>）。</summary>
    public static byte[] BuildMdnsQuery()
    {
        var name = EncodeName(MdnsService);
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

    /// <summary>解析 mDNS 响应，组装成设备列表（SRV 提供端口，A 提供地址，TXT 提供型号）。</summary>
    /// <param name="packet">DNS 报文。</param>
    /// <param name="resolve">找不到 A 记录时的兜底解析（参数为 SRV 目标名）。</param>
    public static IReadOnlyList<DiscoveredMiioDevice> ParseMdnsResponse(
        ReadOnlySpan<byte> packet,
        Func<string, IPAddress?>? resolve = null)
    {
        var devices = new List<DiscoveredMiioDevice>();
        if (packet.Length < 12)
        {
            return devices;
        }

        var questions = ReadU16(packet, 4);
        var answers = ReadU16(packet, 6);
        var offset = 12;
        for (var i = 0; i < questions && offset < packet.Length; i++)
        {
            ReadName(packet, ref offset);
            offset += 4;
        }

        var services = new List<(string Name, string Target, int Port)>();
        var addresses = new Dictionary<string, IPAddress>(StringComparer.OrdinalIgnoreCase);
        var texts = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < answers && offset + 10 <= packet.Length; i++)
        {
            var name = ReadName(packet, ref offset);
            if (offset + 10 > packet.Length)
            {
                break;
            }

            var type = ReadU16(packet, offset);
            var length = ReadU16(packet, offset + 8);
            var dataStart = offset + 10;
            if (dataStart + length > packet.Length)
            {
                break;
            }

            switch (type)
            {
                case 1 when length >= 4:
                    addresses[name] = new IPAddress(packet.Slice(dataStart, 4));
                    break;

                case 16:
                    texts[name] = ParseTxt(packet.Slice(dataStart, length));
                    break;

                case 33 when length >= 7:
                {
                    var port = ReadU16(packet, dataStart + 4);
                    var targetOffset = dataStart + 6;
                    var target = ReadName(packet, ref targetOffset);
                    services.Add((name, target, port));
                    break;
                }
            }

            offset = dataStart + length;
        }

        foreach (var (name, target, port) in services)
        {
            var address = FindAddress(addresses, target)
                          ?? FindAddress(addresses, name)
                          ?? resolve?.Invoke(target)
                          ?? resolve?.Invoke(name);

            if (address is null)
            {
                continue;
            }

            texts.TryGetValue(name, out var txt);
            devices.Add(new DiscoveredMiioDevice
            {
                Address = address.ToString(),
                Port = port,
                Name = ShortName(name),
                Model = txt is not null && txt.TryGetValue("model", out var model) ? model : null,
            });
        }

        return devices;
    }

    /// <summary>枚举参与广播的地址：受限广播地址 + 各网卡的定向广播地址。</summary>
    public static IReadOnlyList<IPAddress> BroadcastAddresses()
    {
        var result = new List<IPAddress> { IPAddress.Broadcast };

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                foreach (var unicast in ni.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || unicast.IPv4Mask is null)
                    {
                        continue;
                    }

                    var ip = unicast.Address.GetAddressBytes();
                    var mask = unicast.IPv4Mask.GetAddressBytes();
                    if (ip.Length != 4 || mask.Length != 4)
                    {
                        continue;
                    }

                    var broadcast = new byte[4];
                    for (var i = 0; i < 4; i++)
                    {
                        broadcast[i] = (byte)(ip[i] | ~mask[i]);
                    }

                    var address = new IPAddress(broadcast);
                    if (!address.Equals(IPAddress.Broadcast) && !result.Contains(address))
                    {
                        result.Add(address);
                    }
                }
            }
        }
        catch (NetworkInformationException)
        {
            // 拿不到网卡信息时仅用受限广播
        }

        return result;
    }

    private static IPAddress? FindAddress(Dictionary<string, IPAddress> addresses, string name)
        => addresses.TryGetValue(name, out var address) ? address : null;

    internal static int ReadU16(ReadOnlySpan<byte> data, int offset)
        => (data[offset] << 8) | data[offset + 1];

    private static string ShortName(string instance)
    {
        var dot = instance.IndexOf('.', StringComparison.Ordinal);
        return dot > 0 ? instance[..dot] : instance;
    }

    internal static Dictionary<string, string> ParseTxt(ReadOnlySpan<byte> data)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var offset = 0;

        while (offset < data.Length)
        {
            var length = data[offset++];
            if (length == 0 || offset + length > data.Length)
            {
                break;
            }

            var text = Encoding.UTF8.GetString(data.Slice(offset, length));
            offset += length;

            var equals = text.IndexOf('=', StringComparison.Ordinal);
            if (equals > 0)
            {
                result[text[..equals]] = text[(equals + 1)..];
            }
            else if (text.Length > 0)
            {
                result[text] = string.Empty;
            }
        }

        return result;
    }

    internal static byte[] EncodeName(string name)
    {
        using var stream = new MemoryStream();
        foreach (var part in name.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bytes = Encoding.UTF8.GetBytes(part);
            if (bytes.Length > 63)
            {
                throw new ArgumentException($"DNS 标签过长：{part}", nameof(name));
            }

            stream.WriteByte((byte)bytes.Length);
            stream.Write(bytes);
        }

        stream.WriteByte(0);
        return stream.ToArray();
    }

    /// <summary>读取 DNS 名称，支持压缩指针；<paramref name="offset"/> 停在名称之后。</summary>
    internal static string ReadName(ReadOnlySpan<byte> data, ref int offset)
    {
        var builder = new StringBuilder();
        var position = offset;
        var jumped = false;
        var guard = 0;

        while (position < data.Length && guard++ < 128)
        {
            var length = data[position];

            if (length == 0)
            {
                position++;
                if (!jumped)
                {
                    offset = position;
                }

                break;
            }

            if ((length & 0xC0) == 0xC0)
            {
                if (position + 1 >= data.Length)
                {
                    break;
                }

                var pointer = ((length & 0x3F) << 8) | data[position + 1];
                if (!jumped)
                {
                    offset = position + 2;
                }

                jumped = true;
                position = pointer;
                continue;
            }

            if (position + 1 + length > data.Length)
            {
                break;
            }

            if (builder.Length > 0)
            {
                builder.Append('.');
            }

            builder.Append(Encoding.UTF8.GetString(data.Slice(position + 1, length)));
            position += 1 + length;
        }

        if (!jumped)
        {
            offset = position;
        }

        return builder.ToString();
    }
}
