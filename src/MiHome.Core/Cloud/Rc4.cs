namespace MiHome.Cloud;

/// <summary>
/// RC4 流加密（与 PyCryptodome 的 <c>ARC4</c> 行为一致：先丢弃前 1024 字节密钥流）。
/// .NET 的 <c>System.Security.Cryptography</c> 不提供 RC4，因此这里实现标准 KSA + PRGA。
/// </summary>
internal static class Rc4
{
    private const int DiscardBytes = 1024;

    /// <summary>对 <paramref name="data"/> 做 RC4 变换（加密与解密相同）。</summary>
    public static byte[] Transform(ReadOnlySpan<byte> key, ReadOnlySpan<byte> data)
    {
        if (key.IsEmpty)
        {
            throw new ArgumentException("RC4 密钥不能为空。", nameof(key));
        }

        var s = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            s[i] = (byte)i;
        }

        var j = 0;
        for (var i = 0; i < 256; i++)
        {
            j = (j + s[i] + key[i % key.Length]) & 0xFF;
            (s[i], s[j]) = (s[j], s[i]);
        }

        int x = 0, y = 0;
        for (var i = 0; i < DiscardBytes; i++)
        {
            NextKeystreamByte(s, ref x, ref y);
        }

        var output = new byte[data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            output[i] = (byte)(data[i] ^ NextKeystreamByte(s, ref x, ref y));
        }

        return output;
    }

    private static byte NextKeystreamByte(byte[] s, ref int x, ref int y)
    {
        x = (x + 1) & 0xFF;
        y = (y + s[x]) & 0xFF;
        (s[x], s[y]) = (s[y], s[x]);
        return s[(s[x] + s[y]) & 0xFF];
    }
}
