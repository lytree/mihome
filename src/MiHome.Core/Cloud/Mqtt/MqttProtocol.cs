using System.Text;

namespace MiHome.Cloud.Mqtt;

/// <summary>MQTT 服务质量等级。</summary>
public enum MqttQos : byte
{
    /// <summary>至多一次（发完即忘）。</summary>
    AtMostOnce = 0,

    /// <summary>至少一次（需要 PUBACK 确认）。</summary>
    AtLeastOnce = 1,

    /// <summary>恰好一次（四次握手）。</summary>
    ExactlyOnce = 2,
}

/// <summary>MQTT CONNECT 报文参数。</summary>
public sealed class MqttConnectOptions
{
    /// <summary>客户端标识。</summary>
    public required string ClientId { get; init; }

    /// <summary>用户名（米家云 MQTT 使用 OAuth client_id）。</summary>
    public string? Username { get; init; }

    /// <summary>密码（米家云 MQTT 使用 OAuth access_token）。</summary>
    public string? Password { get; init; }

    /// <summary>心跳间隔（秒）。</summary>
    public ushort KeepAliveSeconds { get; init; } = 60;

    /// <summary>是否建立全新会话（MQTT 5 的 clean start）。</summary>
    public bool CleanStart { get; init; } = true;
}

/// <summary>收到的 PUBLISH 报文。</summary>
public sealed record MqttPublish
{
    /// <summary>主题。</summary>
    public required string Topic { get; init; }

    /// <summary>载荷。</summary>
    public required byte[] Payload { get; init; }

    /// <summary>QoS。</summary>
    public MqttQos Qos { get; init; }

    /// <summary>是否为保留消息。</summary>
    public bool Retain { get; init; }

    /// <summary>是否为重发消息。</summary>
    public bool Duplicate { get; init; }

    /// <summary>报文标识（QoS 0 时为 0）。</summary>
    public ushort PacketId { get; init; }

    /// <summary>按 UTF-8 解码载荷。</summary>
    public string Text => Encoding.UTF8.GetString(Payload);
}

/// <summary>CONNACK 报文。</summary>
public readonly record struct MqttConnAck(bool SessionPresent, byte ReasonCode);

/// <summary>SUBACK 报文。</summary>
public readonly record struct MqttSubAck(ushort PacketId, byte[] ReasonCodes);

/// <summary>
/// MQTT 5.0 报文编解码（仅覆盖本库用到的报文类型：CONNECT / CONNACK / SUBSCRIBE / SUBACK / PUBLISH / PUBACK / PING / DISCONNECT）。
/// </summary>
/// <remarks>
/// 属性（Properties）一律按「长度前缀 + 内容」处理：发送时写 0 长度，接收时整段跳过。
/// 本库不使用 MQTT 5 的属性，但必须正确跳过它们才能定位后续字段。
/// </remarks>
public static class MqttProtocol
{
    /// <summary>CONNECT 固定头。</summary>
    public const byte Connect = 0x10;

    /// <summary>CONNACK 固定头。</summary>
    public const byte ConnAck = 0x20;

    /// <summary>PUBLISH 固定头（低 4 位是标志位）。</summary>
    public const byte Publish = 0x30;

    /// <summary>PUBACK 固定头。</summary>
    public const byte PubAck = 0x40;

    /// <summary>PUBREC 固定头。</summary>
    public const byte PubRec = 0x50;

    /// <summary>PUBREL 固定头（低 4 位固定为 0x02）。</summary>
    public const byte PubRel = 0x62;

    /// <summary>PUBCOMP 固定头。</summary>
    public const byte PubComp = 0x70;

    /// <summary>SUBSCRIBE 固定头（低 4 位固定为 0x02）。</summary>
    public const byte Subscribe = 0x82;

    /// <summary>SUBACK 固定头。</summary>
    public const byte SubAck = 0x90;

    /// <summary>PINGREQ 固定头。</summary>
    public const byte PingReq = 0xC0;

    /// <summary>PINGRESP 固定头。</summary>
    public const byte PingResp = 0xD0;

    /// <summary>DISCONNECT 固定头。</summary>
    public const byte Disconnect = 0xE0;

    /// <summary>编码 CONNECT 报文。</summary>
    public static byte[] EncodeConnect(MqttConnectOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var body = new List<byte>(64);
        WriteString(body, "MQTT");
        body.Add(5); // 协议版本：MQTT 5.0

        byte flags = 0;
        if (options.CleanStart)
        {
            flags |= 0x02;
        }

        if (options.Username is not null)
        {
            flags |= 0x80;
        }

        if (options.Password is not null)
        {
            flags |= 0x40;
        }

        body.Add(flags);
        body.Add((byte)(options.KeepAliveSeconds >> 8));
        body.Add((byte)(options.KeepAliveSeconds & 0xFF));
        body.Add(0x00); // 属性长度 0

        WriteString(body, options.ClientId);
        if (options.Username is not null)
        {
            WriteString(body, options.Username);
        }

        if (options.Password is not null)
        {
            WriteString(body, options.Password);
        }

        return BuildPacket(Connect, body);
    }

    /// <summary>编码 SUBSCRIBE 报文（一次订阅多个主题）。</summary>
    public static byte[] EncodeSubscribe(ushort packetId, IEnumerable<(string Topic, MqttQos Qos)> filters)
    {
        ArgumentNullException.ThrowIfNull(filters);

        var body = new List<byte>(64);
        WriteUInt16(body, packetId);
        body.Add(0x00); // 属性长度 0

        var count = 0;
        foreach (var (topic, qos) in filters)
        {
            WriteString(body, topic);
            body.Add((byte)qos);
            count++;
        }

        if (count == 0)
        {
            throw new ArgumentException("至少需要一个订阅主题", nameof(filters));
        }

        return BuildPacket(Subscribe, body);
    }

    /// <summary>编码 PUBLISH 报文（本库只用于测试与诊断）。</summary>
    public static byte[] EncodePublish(
        string topic,
        ReadOnlySpan<byte> payload,
        MqttQos qos = MqttQos.AtMostOnce,
        bool retain = false,
        bool duplicate = false,
        ushort packetId = 0)
    {
        var body = new List<byte>(payload.Length + topic.Length + 8);
        WriteString(body, topic);

        if (qos != MqttQos.AtMostOnce)
        {
            WriteUInt16(body, packetId);
        }

        body.Add(0x00); // 属性长度 0
        body.AddRange(payload.ToArray());

        var header = (byte)(Publish | ((byte)qos << 1));
        if (retain)
        {
            header |= 0x01;
        }

        if (duplicate)
        {
            header |= 0x08;
        }

        return BuildPacket(header, body);
    }

    /// <summary>编码 PUBACK 报文。</summary>
    public static byte[] EncodePubAck(ushort packetId)
    {
        var body = new List<byte>(4);
        WriteUInt16(body, packetId);
        return BuildPacket(PubAck, body);
    }

    /// <summary>编码 PUBREC 报文。</summary>
    public static byte[] EncodePubRec(ushort packetId)
    {
        var body = new List<byte>(4);
        WriteUInt16(body, packetId);
        return BuildPacket(PubRec, body);
    }

    /// <summary>编码 PUBREL 报文（QoS 2 的第三段）。</summary>
    public static byte[] EncodePubRel(ushort packetId)
    {
        var body = new List<byte>(4);
        WriteUInt16(body, packetId);
        body.Add(0x00); // 属性长度 0
        return BuildPacket(PubRel, body);
    }

    /// <summary>编码 PUBCOMP 报文（QoS 2 的第四段）。</summary>
    public static byte[] EncodePubComp(ushort packetId)
    {
        var body = new List<byte>(4);
        WriteUInt16(body, packetId);
        return BuildPacket(PubComp, body);
    }

    /// <summary>解析 PUBACK / PUBREC / PUBREL / PUBCOMP 里的报文标识。</summary>
    public static ushort ParseAckPacketId(ReadOnlySpan<byte> body)
    {
        var offset = 0;
        return ReadUInt16(body, ref offset);
    }

    /// <summary>编码 PINGREQ 报文。</summary>
    public static byte[] EncodePingReq() => new[] { PingReq, (byte)0x00 };

    /// <summary>编码 DISCONNECT 报文。</summary>
    public static byte[] EncodeDisconnect() => new[] { Disconnect, (byte)0x00 };

    /// <summary>拼装固定头（首字节 + 变长剩余长度）与报文体。</summary>
    public static byte[] BuildPacket(byte header, IReadOnlyList<byte> body)
    {
        var packet = new byte[body.Count + 5];
        packet[0] = header;

        var offset = 1;
        offset += WriteVariableLength(packet.AsSpan(offset), body.Count);

        for (var i = 0; i < body.Count; i++)
        {
            packet[offset + i] = body[i];
        }

        Array.Resize(ref packet, offset + body.Count);
        return packet;
    }

    /// <summary>把整数编码为 MQTT 变长整数，返回写入的字节数（1–4）。</summary>
    public static int WriteVariableLength(Span<byte> destination, int value)
    {
        if (value < 0 || value > 268_435_455)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "MQTT 变长整数范围为 0–268435455");
        }

        var index = 0;
        do
        {
            var digit = (byte)(value % 128);
            value /= 128;
            if (value > 0)
            {
                digit |= 0x80;
            }

            destination[index++] = digit;
        }
        while (value > 0 && index < 4);

        return index;
    }

    /// <summary>读取 MQTT 变长整数。</summary>
    public static int ReadVariableLength(ReadOnlySpan<byte> source, ref int offset)
    {
        var multiplier = 1;
        var value = 0;

        for (var i = 0; i < 4; i++)
        {
            if (offset >= source.Length)
            {
                throw new MqttException("变长整数越界");
            }

            var digit = source[offset++];
            value += (digit & 0x7F) * multiplier;

            if ((digit & 0x80) == 0)
            {
                return value;
            }

            multiplier *= 128;
        }

        throw new MqttException("变长整数超过 4 字节");
    }

    /// <summary>解析 PUBLISH 报文。</summary>
    public static MqttPublish ParsePublish(byte header, ReadOnlySpan<byte> body)
    {
        var qos = (MqttQos)((header >> 1) & 0x03);
        var retain = (header & 0x01) != 0;
        var duplicate = (header & 0x08) != 0;

        var offset = 0;
        var topic = ReadString(body, ref offset);

        ushort packetId = 0;
        if (qos != MqttQos.AtMostOnce)
        {
            packetId = ReadUInt16(body, ref offset);
        }

        SkipProperties(body, ref offset);

        return new MqttPublish
        {
            Topic = topic,
            Payload = body[offset..].ToArray(),
            Qos = qos,
            Retain = retain,
            Duplicate = duplicate,
            PacketId = packetId,
        };
    }

    /// <summary>解析 CONNACK 报文。</summary>
    public static MqttConnAck ParseConnAck(ReadOnlySpan<byte> body)
    {
        if (body.Length < 2)
        {
            throw new MqttException("CONNACK 报文长度不足");
        }

        var sessionPresent = (body[0] & 0x01) != 0;
        var reason = body[1];
        return new MqttConnAck(sessionPresent, reason);
    }

    /// <summary>解析 SUBACK 报文。</summary>
    public static MqttSubAck ParseSubAck(ReadOnlySpan<byte> body)
    {
        var offset = 0;
        var packetId = ReadUInt16(body, ref offset);
        SkipProperties(body, ref offset);
        return new MqttSubAck(packetId, body[offset..].ToArray());
    }

    /// <summary>读取 UTF-8 字符串（2 字节长度前缀）。</summary>
    public static string ReadString(ReadOnlySpan<byte> body, ref int offset)
    {
        var length = ReadUInt16(body, ref offset);
        if (offset + length > body.Length)
        {
            throw new MqttException("字符串长度越界");
        }

        var value = Encoding.UTF8.GetString(body.Slice(offset, length));
        offset += length;
        return value;
    }

    /// <summary>写入 UTF-8 字符串（2 字节长度前缀）。</summary>
    public static void WriteString(List<byte> buffer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length > ushort.MaxValue)
        {
            throw new ArgumentException("字符串过长", nameof(value));
        }

        WriteUInt16(buffer, (ushort)bytes.Length);
        buffer.AddRange(bytes);
    }

    private static void WriteUInt16(List<byte> buffer, ushort value)
    {
        buffer.Add((byte)(value >> 8));
        buffer.Add((byte)(value & 0xFF));
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> body, ref int offset)
    {
        if (offset + 2 > body.Length)
        {
            throw new MqttException("报文长度不足，无法读取 16 位整数");
        }

        var value = (ushort)((body[offset] << 8) | body[offset + 1]);
        offset += 2;
        return value;
    }

    private static void SkipProperties(ReadOnlySpan<byte> body, ref int offset)
    {
        var length = ReadVariableLength(body, ref offset);
        if (offset + length > body.Length)
        {
            throw new MqttException("属性长度越界");
        }

        offset += length;
    }
}

/// <summary>MQTT 协议或连接异常。</summary>
public class MqttException : MiHomeException
{
    public MqttException(string message) : base(message)
    {
    }

    public MqttException(string message, Exception inner) : base(message, inner)
    {
    }
}
