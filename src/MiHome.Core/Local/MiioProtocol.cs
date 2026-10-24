using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Json;

namespace MiHome.Local;

/// <summary>miIO 协议错误。</summary>
public class MiioException : MiHomeException
{
    public MiioException(string message) : base(message)
    {
    }

    public MiioException(string message, Exception inner) : base(message, inner)
    {
    }

    /// <summary>设备无响应（离线 / IP 变更 / token 错误）时为 <c>true</c>。</summary>
    public bool IsOffline { get; init; }
}

/// <summary>
/// 局域网 miIO 协议的报文封装：HELLO 握手、封包/解包与校验。
/// </summary>
/// <remarks>
/// 报文结构：<c>21 31 | length(2) | 00000000 | deviceId(4) | timestamp(4) | md5(16) | AES-128-CBC(JSON + 0x00)</c>。
/// 密钥为 <c>md5(token)</c>，IV 为 <c>md5(key + token)</c>。
/// </remarks>
public static class MiioProtocol
{
    /// <summary>miIO 默认 UDP 端口。</summary>
    public const int DefaultPort = 54321;

    /// <summary>握手包（HELLO）：用于获取 deviceId 与时间偏移，不需要 token。</summary>
    public static byte[] Hello()
    {
        var packet = new byte[32];
        packet[0] = 0x21;
        packet[1] = 0x31;
        packet[2] = 0x00;
        packet[3] = 0x20;
        for (var i = 4; i < 32; i++)
        {
            packet[i] = 0xFF;
        }

        return packet;
    }

    /// <summary>封装一条 miIO 命令。</summary>
    public static byte[] Pack(string tokenHex, int deviceId, int messageId, long timestamp, string method, JsonNode? parameters)
    {
        var token = ParseToken(tokenHex);

        var payload = new JsonObject
        {
            ["id"] = messageId,
            ["method"] = method,
            ["params"] = parameters?.DeepClone() ?? new JsonArray(),
        };

        var json = payload.ToJsonString(JsonDefaults.Compact);
        var plain = new byte[Encoding.UTF8.GetByteCount(json) + 1];
        Encoding.UTF8.GetBytes(json, plain);
        plain[^1] = 0x00;

        var data = Encrypt(token, plain);

        var header = new byte[16];
        header[0] = 0x21;
        header[1] = 0x31;
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(2, 2), (ushort)(32 + data.Length));
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(8, 4), deviceId);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(12, 4), (uint)timestamp);

        var checksumInput = new byte[header.Length + token.Length + data.Length];
        header.CopyTo(checksumInput, 0);
        token.CopyTo(checksumInput, header.Length);
        data.CopyTo(checksumInput, header.Length + token.Length);
        var checksum = MD5.HashData(checksumInput);

        var packet = new byte[32 + data.Length];
        header.CopyTo(packet, 0);
        checksum.CopyTo(packet, 16);
        data.CopyTo(packet, 32);

        if (packet.Length >= 1024)
        {
            throw new MiioException($"miIO 报文超长（{packet.Length} 字节），请减少单次请求的属性数量");
        }

        return packet;
    }

    /// <summary>解析 miIO 响应，返回完整 JSON（含 <c>id</c>、<c>result</c> 或 <c>error</c>）。</summary>
    public static JsonObject Unpack(string tokenHex, ReadOnlySpan<byte> raw)
    {
        if (raw.Length < 32 || raw[0] != 0x21 || raw[1] != 0x31)
        {
            throw new MiioException("无效的 miIO 响应报文");
        }

        var token = ParseToken(tokenHex);
        var plain = Decrypt(token, raw[32..]);

        var end = plain.Length;
        while (end > 0 && plain[end - 1] == 0x00)
        {
            end--;
        }

        if (end == 0)
        {
            return new JsonObject();
        }

        try
        {
            return JsonNode.Parse(plain.AsSpan(0, end)) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            // 部分固件（如 mgl03 1.4.6_0012）会在无外网时返回空响应
            return new JsonObject();
        }
    }

    /// <summary>解析设备 ID 与时间戳（从任意响应头中读取）。</summary>
    public static (int DeviceId, uint Timestamp) ReadHeader(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < 16)
        {
            throw new MiioException("miIO 响应长度不足");
        }

        return (BinaryPrimitives.ReadInt32BigEndian(raw.Slice(8, 4)), BinaryPrimitives.ReadUInt32BigEndian(raw.Slice(12, 4)));
    }

    /// <summary>AES-128-CBC 加密（PKCS7 填充）。</summary>
    public static byte[] Encrypt(byte[] token, ReadOnlySpan<byte> plain)
    {
        using var aes = Aes.Create();
        aes.Key = DeriveKey(token);
        aes.IV = DeriveIv(token, aes.Key);
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var encryptor = aes.CreateEncryptor();
        return encryptor.TransformFinalBlock(plain.ToArray(), 0, plain.Length);
    }

    /// <summary>AES-128-CBC 解密（PKCS7 填充）。</summary>
    public static byte[] Decrypt(byte[] token, ReadOnlySpan<byte> cipher)
    {
        using var aes = Aes.Create();
        aes.Key = DeriveKey(token);
        aes.IV = DeriveIv(token, aes.Key);
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var decryptor = aes.CreateDecryptor();
        return decryptor.TransformFinalBlock(cipher.ToArray(), 0, cipher.Length);
    }

    private static byte[] DeriveKey(byte[] token) => MD5.HashData(token);

    private static byte[] DeriveIv(byte[] token, byte[] key)
    {
        var buffer = new byte[key.Length + token.Length];
        key.CopyTo(buffer, 0);
        token.CopyTo(buffer, key.Length);
        return MD5.HashData(buffer);
    }

    private static byte[] ParseToken(string tokenHex)
    {
        if (string.IsNullOrWhiteSpace(tokenHex) || tokenHex.Trim().Length != 32)
        {
            throw new MiioException("token 必须是 32 位十六进制字符串（16 字节）");
        }

        try
        {
            return Convert.FromHexString(tokenHex.Trim());
        }
        catch (FormatException ex)
        {
            throw new MiioException("token 不是合法的十六进制字符串", ex);
        }
    }
}
