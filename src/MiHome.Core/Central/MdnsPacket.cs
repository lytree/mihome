using System.Text;

namespace MiHome.Central;

/// <summary>
/// mDNS 报文读写小工具：名称编码 / 压缩指针解析、TXT 键值拆分。
/// </summary>
/// <remarks>
/// 中枢网关发现（<see cref="MipsDiscovery"/>）解析 SRV / TXT / A 记录时共用这几个方法，
/// 与具体的服务类型无关。
/// </remarks>
internal static class MdnsPacket
{
    /// <summary>读取大端 16 位整数。</summary>
    public static int ReadU16(ReadOnlySpan<byte> data, int offset)
        => (data[offset] << 8) | data[offset + 1];

    /// <summary>把域名编码成 DNS 名称（各段长度前缀 + 结尾 0）。</summary>
    public static byte[] EncodeName(string name)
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
    public static string ReadName(ReadOnlySpan<byte> data, ref int offset)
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

    /// <summary>解析 TXT 记录：每段是 <c>key=value</c> 或单独一个 <c>key</c>。</summary>
    public static Dictionary<string, string> ParseTxt(ReadOnlySpan<byte> data)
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
}
