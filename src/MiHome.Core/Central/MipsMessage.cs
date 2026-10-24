using System.Buffers.Binary;
using System.Text;

namespace MiHome.Central;

/// <summary>MIPS 帧内的字段类型。</summary>
public enum MipsFieldType : byte
{
    /// <summary>消息 ID（4 字节小端无符号整数），用于关联回复。</summary>
    Id = 0,

    /// <summary>回复主题（字符串）。</summary>
    RetTopic = 1,

    /// <summary>消息体（UTF-8 JSON 字符串）。</summary>
    Payload = 2,

    /// <summary>来源标识（局域网固定为 <c>local</c>）。</summary>
    From = 3,
}

/// <summary>
/// 中枢网关局域网的 <c>_MipsMessage</c> 帧：TLV 自描述格式，无 magic、无版本号、无校验和。
/// </summary>
/// <remarks>
/// <para>
/// 每个字段的布局固定为「4 字节小端长度 + 1 字节类型 + 数据」，字符串数据末尾带一个 <c>0x00</c>，
/// 因此长度字段等于「UTF-8 字节数 + 1」。ID 字段是例外：长度固定 4，数据就是 4 字节小端整数，没有结尾补零。
/// </para>
/// <para>
/// 字段的出现顺序为 ID、FROM、RET_TOPIC、PAYLOAD；解析时必须按类型分派而不是按位置，
/// 因为 FROM / RET_TOPIC 都是可选的。
/// </para>
/// </remarks>
public sealed class MipsMessage
{
    /// <summary>单个 TLV 头部的字节数（4 字节长度 + 1 字节类型）。</summary>
    public const int HeaderSize = 5;

    /// <summary>局域网发布时的固定来源标识。</summary>
    public const string LocalFrom = "local";

    /// <summary>消息 ID；<c>0</c> 表示未设置。</summary>
    public uint Id { get; init; }

    /// <summary>来源标识，通常为 <c>local</c>。</summary>
    public string? From { get; init; }

    /// <summary>回复主题，请求消息里为 <c>{虚拟did}/reply</c>。</summary>
    public string? RetTopic { get; init; }

    /// <summary>消息体（JSON 文本）。</summary>
    public string Payload { get; init; } = string.Empty;

    /// <summary>构造一条消息，未指定 ID 时自动分配。</summary>
    public static MipsMessage Create(
        string payload,
        uint? id = null,
        string? from = LocalFrom,
        string? retTopic = null)
        => new()
        {
            Id = id ?? MipsIds.Next(),
            Payload = payload ?? throw new ArgumentNullException(nameof(payload)),
            From = from,
            RetTopic = retTopic,
        };

    /// <summary>编码为可直接作为 MQTT 载荷的字节。</summary>
    public byte[] ToArray()
    {
        using var stream = new MemoryStream(Payload.Length + 32);

        WriteUInt32(stream, 4);
        stream.WriteByte((byte)MipsFieldType.Id);
        WriteUInt32(stream, Id);

        if (!string.IsNullOrEmpty(From))
        {
            WriteField(stream, MipsFieldType.From, From!);
        }

        if (!string.IsNullOrEmpty(RetTopic))
        {
            WriteField(stream, MipsFieldType.RetTopic, RetTopic!);
        }

        WriteField(stream, MipsFieldType.Payload, Payload);
        return stream.ToArray();
    }

    /// <summary>解析一帧；格式非法时抛 <see cref="MipsException"/>。</summary>
    public static MipsMessage Parse(ReadOnlySpan<byte> data)
    {
        uint id = 0;
        string? from = null;
        string? retTopic = null;
        string? payload = null;

        var offset = 0;
        while (offset < data.Length)
        {
            if (offset + HeaderSize > data.Length)
            {
                throw new MipsException($"帧长度不足：偏移 {offset} 处读不到 TLV 头部");
            }

            var length = BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
            var type = (MipsFieldType)data[offset + 4];
            offset += HeaderSize;

            if (length > int.MaxValue || offset + (int)length > data.Length)
            {
                throw new MipsException($"字段长度越界：type={(byte)type} length={length}");
            }

            var value = data.Slice(offset, (int)length);
            offset += (int)length;

            switch (type)
            {
                case MipsFieldType.Id:
                    if (length != 4)
                    {
                        throw new MipsException($"ID 字段长度应为 4，实际 {length}");
                    }

                    id = BinaryPrimitives.ReadUInt32LittleEndian(value);
                    break;

                case MipsFieldType.From:
                    from = DecodeString(value);
                    break;

                case MipsFieldType.RetTopic:
                    retTopic = DecodeString(value);
                    break;

                case MipsFieldType.Payload:
                    payload = DecodeString(value);
                    break;

                // 未知类型按 TLV 规则跳过，便于兼容后续新增字段
                default:
                    break;
            }
        }

        if (payload is null)
        {
            throw new MipsException("帧内缺少 PAYLOAD 字段");
        }

        return new MipsMessage
        {
            Id = id,
            From = from,
            RetTopic = retTopic,
            Payload = payload,
        };
    }

    /// <summary>尝试解析；失败时返回 <c>false</c>。</summary>
    public static bool TryParse(ReadOnlySpan<byte> data, out MipsMessage? message)
    {
        try
        {
            message = Parse(data);
            return true;
        }
        catch (MipsException)
        {
            message = null;
            return false;
        }
    }

    /// <inheritdoc />
    public override string ToString()
        => $"#{Id} from={From ?? "-"} ret={RetTopic ?? "-"} payload={Payload}";

    private static string DecodeString(ReadOnlySpan<byte> value)
        => Encoding.UTF8.GetString(value.TrimEnd((byte)0));

    private static void WriteField(Stream stream, MipsFieldType type, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteUInt32(stream, (uint)bytes.Length + 1);
        stream.WriteByte((byte)type);
        stream.Write(bytes);
        stream.WriteByte(0);
    }

    private static void WriteUInt32(Stream stream, uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
        stream.Write(buffer);
    }
}

/// <summary>MIPS 消息 ID 分配器：随机起点 + 递增，避免与网关已用 ID 撞车。</summary>
public static class MipsIds
{
    private static int _current = Random.Shared.Next(1, int.MaxValue);

    /// <summary>取下一个 ID（跳过 0）。</summary>
    public static uint Next()
    {
        var value = Interlocked.Increment(ref _current);
        return value == 0 ? 1u : (uint)value;
    }
}

/// <summary>MIPS 帧或 RPC 协议异常。</summary>
public class MipsException : MiHomeException
{
    public MipsException(string message) : base(message)
    {
    }

    public MipsException(string message, Exception inner) : base(message, inner)
    {
    }
}
