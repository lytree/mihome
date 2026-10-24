using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace MiHome.Cloud;

/// <summary>
/// 米家云 API 的加密与签名工具集。
/// </summary>
/// <remarks>
/// 请求流程：
/// <list type="number">
/// <item>随机生成 <c>nonce</c>；</item>
/// <item><c>signed_nonce = base64(sha256(base64_decode(ssecurity) + base64_decode(nonce)))</c>；</item>
/// <item>对明文参数签名得到 <c>rc4_hash__</c>，再用 RC4(signed_nonce) 逐项加密；</item>
/// <item>对加密后的参数再次签名得到 <c>signature</c>，并附带 <c>ssecurity</c> 与 <c>_nonce</c>。</item>
/// </list>
/// </remarks>
public static class MiCrypto
{
    /// <summary>生成请求 <c>nonce</c>：8 字节随机数 + 以分钟为单位的当前时间（大端，最短字节数）。</summary>
    public static string GenNonce()
    {
        var buffer = new byte[16];
        RandomNumberGenerator.Fill(buffer.AsSpan(0, 8));

        long millis = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long minutes = millis / 60000;

        var length = 0;
        for (var v = minutes; v > 0; v >>= 8)
        {
            length++;
        }

        for (var i = 0; i < length; i++)
        {
            buffer[8 + i] = (byte)(minutes >> (8 * (length - 1 - i)));
        }

        return Convert.ToBase64String(buffer, 0, 8 + length);
    }

    /// <summary>由 <paramref name="ssecurity"/> 与 <paramref name="nonce"/> 派生签名密钥。</summary>
    public static string GetSignedNonce(string ssecurity, string nonce)
    {
        ArgumentNullException.ThrowIfNull(ssecurity);
        ArgumentNullException.ThrowIfNull(nonce);

        var key = Convert.FromBase64String(ssecurity);
        var n = Convert.FromBase64String(nonce);

        var payload = new byte[key.Length + n.Length];
        key.CopyTo(payload, 0);
        n.CopyTo(payload, key.Length);

        return Convert.ToBase64String(SHA256.HashData(payload));
    }

    /// <summary>
    /// 计算签名：<c>base64(sha1("METHOD&amp;uri&amp;k1=v1&amp;k2=v2...&amp;signed_nonce"))</c>。
    /// </summary>
    public static string Sign(string uri, string method, string signedNonce, IEnumerable<KeyValuePair<string, string>> parameters)
    {
        var sb = new StringBuilder();
        sb.Append(method.ToUpperInvariant()).Append('&').Append(uri);

        foreach (var (key, value) in parameters)
        {
            sb.Append('&').Append(key).Append('=').Append(value);
        }

        sb.Append('&').Append(signedNonce);
        return Convert.ToBase64String(SHA1.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    /// <summary>
    /// 组装加密后的表单参数（顺序由服务端两级校验决定，不可调整：<c>data</c>、<c>rc4_hash__</c>、<c>signature</c>、<c>ssecurity</c>、<c>_nonce</c>）。
    /// </summary>
    public static List<KeyValuePair<string, string>> GenerateEncParams(
        string uri,
        string method,
        string signedNonce,
        string nonce,
        IEnumerable<KeyValuePair<string, string>> parameters,
        string ssecurity)
    {
        var encrypted = new List<KeyValuePair<string, string>>();
        foreach (var (key, value) in parameters)
        {
            encrypted.Add(new KeyValuePair<string, string>(key, value));
        }

        var rc4Hash = Sign(uri, method, signedNonce, encrypted);
        encrypted.Add(new KeyValuePair<string, string>("rc4_hash__", rc4Hash));

        for (var i = 0; i < encrypted.Count; i++)
        {
            encrypted[i] = new KeyValuePair<string, string>(encrypted[i].Key, EncryptRc4(signedNonce, encrypted[i].Value));
        }

        var signature = Sign(uri, method, signedNonce, encrypted);
        encrypted.Add(new KeyValuePair<string, string>("signature", signature));
        encrypted.Add(new KeyValuePair<string, string>("ssecurity", ssecurity));
        encrypted.Add(new KeyValuePair<string, string>("_nonce", nonce));
        return encrypted;
    }

    /// <summary>RC4 加密并按 Base64 输出。</summary>
    public static string EncryptRc4(string password, string payload)
    {
        var key = Convert.FromBase64String(password);
        var data = Encoding.UTF8.GetBytes(payload);
        return Convert.ToBase64String(Rc4.Transform(key, data));
    }

    /// <summary>RC4 解密，返回原始字节。</summary>
    public static byte[] DecryptRc4Bytes(string password, string payloadBase64)
    {
        var key = Convert.FromBase64String(password);
        var data = Convert.FromBase64String(payloadBase64);
        return Rc4.Transform(key, data);
    }

    /// <summary>RC4 解密，按 UTF-8 解码。</summary>
    public static string DecryptRc4(string password, string payloadBase64)
        => Encoding.UTF8.GetString(DecryptRc4Bytes(password, payloadBase64));

    /// <summary>
    /// 解密响应体：先用 <c>signed_nonce</c> 做 RC4 解密，若结果是 gzip 流则先解压，最终返回 UTF-8 文本。
    /// </summary>
    public static string Decrypt(string ssecurity, string nonce, string payloadBase64)
    {
        var signedNonce = GetSignedNonce(ssecurity, nonce);
        var raw = DecryptRc4Bytes(signedNonce, payloadBase64);

        if (raw.Length >= 2 && raw[0] == 0x1F && raw[1] == 0x8B)
        {
            using var input = new MemoryStream(raw);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);
            return Encoding.UTF8.GetString(output.ToArray());
        }

        return Encoding.UTF8.GetString(raw);
    }
}
