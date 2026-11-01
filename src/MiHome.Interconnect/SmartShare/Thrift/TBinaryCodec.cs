using System.Buffers.Binary;
using System.Text;

namespace MiHome.Interconnect.SmartShare.Thrift;

/// <summary>Thrift 字段类型编号（TType）。</summary>
public static class ThriftType
{
    public const byte Stop = 0;
    public const byte Void = 1;
    public const byte Bool = 2;
    public const byte Byte = 3;
    public const byte Double = 4;
    public const byte I16 = 6;
    public const byte I32 = 8;
    public const byte I64 = 10;
    public const byte String = 11;
    public const byte Struct = 12;
    public const byte Map = 13;
    public const byte Set = 14;
    public const byte List = 15;
}

/// <summary>Thrift 消息类型（TMessageType）。</summary>
public enum ThriftMessageType
{
    Call = 1,
    Reply = 2,
    Exception = 3,
    Oneway = 4,
}

/// <summary>一个 Thrift 结构体字段；<see cref="Value"/> 按 <see cref="Type"/> 装箱。</summary>
public readonly record struct ThriftField(short Id, byte Type, object? Value);

/// <summary>
/// 解码后的 Thrift 消息。<see cref="Name"/> 是方法名，<see cref="Fields"/> 是结构体字段列表；
/// 参数与返回值的字段编号在 Thrift IDL 里从 1 开始（**不是** 0）。
/// </summary>
public sealed class ThriftMessage
{
    public required string Name { get; init; }

    public required ThriftMessageType Type { get; init; }

    public required int SequenceId { get; init; }

    public required IReadOnlyList<ThriftField> Fields { get; init; }

    /// <summary>取字符串字段；不存在或类型不符时返回 null。</summary>
    public string? GetString(short id)
        => TryGetField(id, ThriftType.String, out var field) ? (string?)field.Value : null;

    /// <summary>取 i32 字段；不存在或类型不符时返回 null。</summary>
    public int? GetInt32(short id)
        => TryGetField(id, ThriftType.I32, out var field) ? (int?)field.Value : null;

    /// <summary>TApplicationException 的 message（字段 1）。</summary>
    public string? ExceptionMessage => Type == ThriftMessageType.Exception ? GetString(1) : null;

    /// <summary>TApplicationException 的 type（字段 2）。</summary>
    public int? ExceptionType => Type == ThriftMessageType.Exception ? GetInt32(2) : null;

    public bool TryGetField(short id, byte expectedType, out ThriftField field)
    {
        foreach (var candidate in Fields)
        {
            if (candidate.Id == id && candidate.Type == expectedType)
            {
                field = candidate;
                return true;
            }
        }

        field = default;
        return false;
    }
}

/// <summary>Thrift 编解码配置。默认值与电脑管家的 <c>TConfiguration</c> 一致。</summary>
public sealed class ThriftCodecOptions
{
    /// <summary>单条消息上限 4 MiB（<c>MaxMessageSize</c>）。</summary>
    public int MaxMessageSize { get; init; } = 4 * 1024 * 1024;

    /// <summary>结构体嵌套上限（<c>RecursionLimit</c>）。</summary>
    public int RecursionLimit { get; init; } = 64;

    /// <summary>写消息时使用严格版本头（Thrift 0.9+ 默认；电脑管家用 0.24 托管版，是严格模式）。</summary>
    public bool StrictWrite { get; init; } = true;
}

/// <summary>
/// 最小 Thrift <c>TBinaryProtocol</c> 实现：只覆盖电脑管家实际用到的类型
/// （message begin/end、stop、bool、byte、double、i16、i32、i64、string）。
/// <para>
/// 逆向依据：<c>docs/xiaomipcmanager/03-smartshare-rpc.md</c> §3.1/§3.2 —— <c>TBinaryProtocol</c>、
/// <c>MaxMessageSize=4194304</c>、<c>RecursionLimit=64</c>；三个方法都是纯字符串签名。
/// </para>
/// <para>
/// 实测依据（2026-11-01 P-1 探针）：严格版本头 + string 字段的请求被真实宿主正确解析并回包，
/// 详见 <c>_re/XiaomiPCManager/07-data/p1-thrift-probe.md</c>。
/// </para>
/// </summary>
public static class TBinaryCodec
{
    /// <summary>严格模式版本字（高位版本 + 低位消息类型）。</summary>
    public static readonly uint Version1 = 0x80010000u;

    // ---- 写 ----

    /// <summary>编码一条 Call 消息（带版本头）。</summary>
    public static byte[] EncodeCall(string method, int sequenceId, IReadOnlyList<ThriftField>? fields, ThriftCodecOptions? options = null)
        => Encode(method, ThriftMessageType.Call, sequenceId, fields, options ?? new ThriftCodecOptions());

    /// <summary>编码一条 Oneway 消息（服务端不回包，例如 <c>UiService.LaunchHosts</c>）。</summary>
    public static byte[] EncodeOneway(string method, int sequenceId, IReadOnlyList<ThriftField>? fields, ThriftCodecOptions? options = null)
        => Encode(method, ThriftMessageType.Oneway, sequenceId, fields, options ?? new ThriftCodecOptions());

    /// <summary>编码一条 Reply 消息（本进程作为服务端收事件时回包用）。</summary>
    public static byte[] EncodeReply(string method, int sequenceId, IReadOnlyList<ThriftField>? fields, ThriftCodecOptions? options = null)
        => Encode(method, ThriftMessageType.Reply, sequenceId, fields, options ?? new ThriftCodecOptions());

    /// <summary>编码 <c>InvokeJson(method, requestJson) -&gt; string</c> 调用（电脑管家唯一的业务传输方法）。</summary>
    public static byte[] EncodeInvokeJson(string thriftMethod, string requestJson, int sequenceId = 1, ThriftCodecOptions? options = null)
        => EncodeCall(
            ThriftContract.InvokeJson,
            sequenceId,
            [new ThriftField(1, ThriftType.String, thriftMethod), new ThriftField(2, ThriftType.String, requestJson)],
            options);

    private static byte[] Encode(string name, ThriftMessageType type, int sequenceId, IReadOnlyList<ThriftField>? fields, ThriftCodecOptions options)
    {
        var buffer = new MemoryStream();
        WriteMessageBegin(buffer, name, type, sequenceId, options.StrictWrite);

        if (fields is not null)
        {
            foreach (var field in fields)
            {
                WriteField(buffer, field);
            }
        }

        buffer.WriteByte(ThriftType.Stop);

        if (buffer.Length > options.MaxMessageSize)
        {
            throw new ThriftException($"Thrift message too large: {buffer.Length} > {options.MaxMessageSize}");
        }

        return buffer.ToArray();
    }

    /// <summary>写消息头：严格模式为 <c>0x8001tttt</c> + name + seqid，否则为 name 长度 + name + 类型 + seqid。</summary>
    public static void WriteMessageBegin(Stream buffer, string name, ThriftMessageType type, int sequenceId, bool strict = true)
    {
        if (strict)
        {
            WriteI32(buffer, unchecked((int)(Version1 | (uint)type)));
            WriteString(buffer, name);
        }
        else
        {
            WriteString(buffer, name);
            buffer.WriteByte((byte)type);
        }

        WriteI32(buffer, sequenceId);
    }

    /// <summary>写一个字段（类型 + 字段编号 + 值）；未支持的类型直接抛异常（编码方向不做猜测）。</summary>
    public static void WriteField(Stream buffer, ThriftField field)
    {
        buffer.WriteByte(field.Type);
        WriteI16(buffer, field.Id);

        switch (field.Type)
        {
            case ThriftType.String:
                WriteString(buffer, (string?)field.Value ?? string.Empty);
                break;
            case ThriftType.I32:
                WriteI32(buffer, Convert.ToInt32(field.Value, System.Globalization.CultureInfo.InvariantCulture));
                break;
            case ThriftType.I64:
                WriteI64(buffer, Convert.ToInt64(field.Value, System.Globalization.CultureInfo.InvariantCulture));
                break;
            case ThriftType.I16:
                WriteI16(buffer, Convert.ToInt16(field.Value, System.Globalization.CultureInfo.InvariantCulture));
                break;
            case ThriftType.Bool:
                buffer.WriteByte(Convert.ToBoolean(field.Value, System.Globalization.CultureInfo.InvariantCulture) ? (byte)1 : (byte)0);
                break;
            case ThriftType.Byte:
                buffer.WriteByte(Convert.ToByte(field.Value, System.Globalization.CultureInfo.InvariantCulture));
                break;
            case ThriftType.Double:
            {
                var bytes = BitConverter.GetBytes(Convert.ToDouble(field.Value, System.Globalization.CultureInfo.InvariantCulture));
                if (BitConverter.IsLittleEndian)
                {
                    Array.Reverse(bytes);
                }

                buffer.Write(bytes);
                break;
            }

            default:
                throw new ThriftException($"Cannot encode field type {field.Type} (id {field.Id})");
        }
    }

    private static void WriteI16(Stream buffer, short value)
    {
        Span<byte> span = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(span, value);
        buffer.Write(span);
    }

    private static void WriteI32(Stream buffer, int value)
    {
        Span<byte> span = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(span, value);
        buffer.Write(span);
    }

    private static void WriteI64(Stream buffer, long value)
    {
        Span<byte> span = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(span, value);
        buffer.Write(span);
    }

    private static void WriteString(Stream buffer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteI32(buffer, bytes.Length);
        buffer.Write(bytes);
    }

    // ---- 读 ----

    /// <summary>
    /// 从流中读取一条消息；流已结束时返回 null。
    /// <para>严格头与旧式头（先写 name 长度）都支持——旧式头在「首 4 字节为正数」时判定。</para>
    /// </summary>
    public static async Task<ThriftMessage?> ReadAsync(
        Stream stream,
        ThriftCodecOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new ThriftCodecOptions();

        var head = await ReadExactlyAsync(stream, 4, cancellationToken).ConfigureAwait(false);
        if (head is null)
        {
            return null;
        }

        var first = BinaryPrimitives.ReadInt32BigEndian(head);

        string name;
        ThriftMessageType type;
        int sequenceId;

        if (first < 0)
        {
            var version = (uint)first & 0xffff0000u;
            if (version != Version1)
            {
                throw new ThriftException($"Bad Thrift protocol version: 0x{first:X8}");
            }

            type = (ThriftMessageType)((uint)first & 0xffu);
            name = await ReadStringAsync(stream, options, cancellationToken).ConfigureAwait(false);
            sequenceId = await ReadInt32Async(stream, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // 旧式头：首 4 字节就是 name 长度
            name = first == 0 ? string.Empty : Encoding.UTF8.GetString(
                await ReadExactlyAsync(stream, first, cancellationToken).ConfigureAwait(false)
                ?? throw new ThriftException("Thrift message name truncated"));
            type = (ThriftMessageType)(await ReadExactlyAsync(stream, 1, cancellationToken).ConfigureAwait(false)
                ?? throw new ThriftException("Thrift message type truncated"))[0];
            sequenceId = await ReadInt32Async(stream, cancellationToken).ConfigureAwait(false);
        }

        var fields = new List<ThriftField>();
        var remaining = options.MaxMessageSize;

        while (true)
        {
            var typeByte = (await ReadExactlyAsync(stream, 1, cancellationToken).ConfigureAwait(false)
                ?? throw new ThriftException("Thrift field header truncated"))[0];

            if (typeByte == ThriftType.Stop)
            {
                break;
            }

            var id = (short)BinaryPrimitives.ReadInt16BigEndian(
                await ReadExactlyAsync(stream, 2, cancellationToken).ConfigureAwait(false)
                ?? throw new ThriftException("Thrift field id truncated"));

            var (value, consumed) = await ReadValueAsync(stream, typeByte, options, 0, cancellationToken).ConfigureAwait(false);
            remaining -= consumed;
            if (remaining < 0)
            {
                throw new ThriftException($"Thrift message exceeds {options.MaxMessageSize} bytes");
            }

            if (value is not null)
            {
                fields.Add(new ThriftField(id, typeByte, value));
            }
        }

        return new ThriftMessage { Name = name, Type = type, SequenceId = sequenceId, Fields = fields };
    }

    /// <summary>读取一个值；<paramref name="depth"/> 用于结构体/容器嵌套的递归上限。</summary>
    private static async Task<(object? Value, int Consumed)> ReadValueAsync(
        Stream stream,
        byte type,
        ThriftCodecOptions options,
        int depth,
        CancellationToken cancellationToken)
    {
        if (depth > options.RecursionLimit)
        {
            throw new ThriftException($"Thrift recursion limit exceeded ({options.RecursionLimit})");
        }

        switch (type)
        {
            case ThriftType.Bool:
            {
                var b = await ReadExactlyAsync(stream, 1, cancellationToken).ConfigureAwait(false)
                    ?? throw new ThriftException("Thrift bool truncated");
                return (b[0] != 0, 1);
            }

            case ThriftType.Byte:
            {
                var b = await ReadExactlyAsync(stream, 1, cancellationToken).ConfigureAwait(false)
                    ?? throw new ThriftException("Thrift byte truncated");
                return (b[0], 1);
            }

            case ThriftType.I16:
                return (BinaryPrimitives.ReadInt16BigEndian(
                    await ReadExactlyAsync(stream, 2, cancellationToken).ConfigureAwait(false)
                    ?? throw new ThriftException("Thrift i16 truncated")), 2);

            case ThriftType.I32:
                return (BinaryPrimitives.ReadInt32BigEndian(
                    await ReadExactlyAsync(stream, 4, cancellationToken).ConfigureAwait(false)
                    ?? throw new ThriftException("Thrift i32 truncated")), 4);

            case ThriftType.I64:
                return (BinaryPrimitives.ReadInt64BigEndian(
                    await ReadExactlyAsync(stream, 8, cancellationToken).ConfigureAwait(false)
                    ?? throw new ThriftException("Thrift i64 truncated")), 8);

            case ThriftType.Double:
            {
                var bytes = await ReadExactlyAsync(stream, 8, cancellationToken).ConfigureAwait(false)
                    ?? throw new ThriftException("Thrift double truncated");
                if (BitConverter.IsLittleEndian)
                {
                    Array.Reverse(bytes);
                }

                return (BitConverter.ToDouble(bytes), 8);
            }

            case ThriftType.String:
            {
                var text = await ReadStringAsync(stream, options, cancellationToken).ConfigureAwait(false);
                return (text, Encoding.UTF8.GetByteCount(text) + 4);
            }

            case ThriftType.Struct:
                return await SkipStructAsync(stream, options, depth, cancellationToken).ConfigureAwait(false);

            case ThriftType.List:
            case ThriftType.Set:
                return await SkipListAsync(stream, options, depth, cancellationToken).ConfigureAwait(false);

            case ThriftType.Map:
                return await SkipMapAsync(stream, options, depth, cancellationToken).ConfigureAwait(false);

            default:
                throw new ThriftException($"Unsupported Thrift field type {type}");
        }
    }

    /// <summary>
    /// 未知结构体：读到 Stop 为止。返回 null 表示「跳过、不保留」——
    /// 这样解码端不会因为宿主新增了字段而整体失败（向前兼容）。
    /// </summary>
    private static async Task<(object? Value, int Consumed)> SkipStructAsync(
        Stream stream,
        ThriftCodecOptions options,
        int depth,
        CancellationToken cancellationToken)
    {
        var consumed = 0;
        while (true)
        {
            var type = (await ReadExactlyAsync(stream, 1, cancellationToken).ConfigureAwait(false)
                ?? throw new ThriftException("Thrift struct truncated"))[0];
            consumed++;

            if (type == ThriftType.Stop)
            {
                return (null, consumed);
            }

            consumed += 2; // 字段编号
            _ = await ReadExactlyAsync(stream, 2, cancellationToken).ConfigureAwait(false);

            var (_, inner) = await ReadValueAsync(stream, type, options, depth + 1, cancellationToken).ConfigureAwait(false);
            consumed += inner;
        }
    }

    private static async Task<(object? Value, int Consumed)> SkipListAsync(
        Stream stream,
        ThriftCodecOptions options,
        int depth,
        CancellationToken cancellationToken)
    {
        var elementType = (await ReadExactlyAsync(stream, 1, cancellationToken).ConfigureAwait(false)
            ?? throw new ThriftException("Thrift list header truncated"))[0];
        var count = BinaryPrimitives.ReadInt32BigEndian(
            await ReadExactlyAsync(stream, 4, cancellationToken).ConfigureAwait(false)
            ?? throw new ThriftException("Thrift list size truncated"));

        var consumed = 5;
        for (var i = 0; i < count; i++)
        {
            var (_, inner) = await ReadValueAsync(stream, elementType, options, depth + 1, cancellationToken).ConfigureAwait(false);
            consumed += inner;
        }

        return (null, consumed);
    }

    private static async Task<(object? Value, int Consumed)> SkipMapAsync(
        Stream stream,
        ThriftCodecOptions options,
        int depth,
        CancellationToken cancellationToken)
    {
        var header = await ReadExactlyAsync(stream, 3, cancellationToken).ConfigureAwait(false)
            ?? throw new ThriftException("Thrift map header truncated");
        var keyType = header[0];
        var valueType = header[1];
        var count = BinaryPrimitives.ReadInt32BigEndian(
            await ReadExactlyAsync(stream, 4, cancellationToken).ConfigureAwait(false)
            ?? throw new ThriftException("Thrift map size truncated"));

        var consumed = 7;
        for (var i = 0; i < count; i++)
        {
            var (_, key) = await ReadValueAsync(stream, keyType, options, depth + 1, cancellationToken).ConfigureAwait(false);
            var (_, value) = await ReadValueAsync(stream, valueType, options, depth + 1, cancellationToken).ConfigureAwait(false);
            consumed += key + value;
        }

        return (null, consumed);
    }

    private static async Task<string> ReadStringAsync(Stream stream, ThriftCodecOptions options, CancellationToken cancellationToken)
    {
        var length = await ReadInt32Async(stream, cancellationToken).ConfigureAwait(false);
        if (length <= 0)
        {
            return string.Empty;
        }

        if (length > options.MaxMessageSize)
        {
            throw new ThriftException($"Thrift string too large: {length} > {options.MaxMessageSize}");
        }

        var bytes = await ReadExactlyAsync(stream, length, cancellationToken).ConfigureAwait(false)
            ?? throw new ThriftException("Thrift string truncated");
        return Encoding.UTF8.GetString(bytes);
    }

    private static async Task<int> ReadInt32Async(Stream stream, CancellationToken cancellationToken)
        => BinaryPrimitives.ReadInt32BigEndian(
            await ReadExactlyAsync(stream, 4, cancellationToken).ConfigureAwait(false)
            ?? throw new ThriftException("Thrift i32 truncated"));

    private static async Task<byte[]?> ReadExactlyAsync(Stream stream, int count, CancellationToken cancellationToken)
    {
        if (count == 0)
        {
            return [];
        }

        var buffer = new byte[count];
        var offset = 0;
        while (offset < count)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, count - offset), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return offset == 0 ? null : throw new ThriftException($"Thrift stream ended after {offset}/{count} bytes");
            }

            offset += read;
        }

        return buffer;
    }
}

/// <summary>Thrift 协议级异常（帧损坏 / 版本不符 / 超限 / 不支持的类型）。</summary>
public sealed class ThriftException(string message) : Exception(message);
