using System.Security.Cryptography;

namespace MiHome.Ble.Beacon;

/// <summary>
/// MiBeacon v2–v5 广播加密的 AES-CCM 解密。
/// </summary>
/// <remarks>
/// <para>
/// v4/v5（推荐路径）用平台自带的 <see cref="AesCcm"/>：nonce 12 字节、MIC 4 字节、AAD 固定
/// <c>0x11</c>，带完整标签校验，key 错误会直接抛 <see cref="MiBleException"/>。
/// </para>
/// <para>
/// v2/v3（旧版）历史上有两种实现：带标签校验与不带。官方固件不总校验标签，且 Home Assistant
/// 同样走「解密不校验 + 载荷合法性检查」的路径，因此这里用手工实现的 CCM-CTR 解密（跳过标签），
/// 解出来再由解析器检查 TLV 结构是否合理。手工 CCM 的正确性由测试对拍平台
/// <see cref="AesCcm"/> 保证（见 <c>MiBeaconCryptoTests</c>）。
/// </para>
/// </remarks>
public static class MiBeaconCrypto
{
    private const int MicLength = 4;
    private const byte AssociatedData = 0x11;

    /// <summary>
    /// 解密 MiBeacon v4/v5 载荷（AES-CCM，校验标签）。
    /// </summary>
    /// <param name="frame">完整 service data。</param>
    /// <param name="payloadStart">加密载荷的起始偏移（MAC / capability 之后）。</param>
    /// <param name="macReversed">设备 MAC 的反序形式（6 字节）。帧里带 MAC 时就是帧内原字节；
    /// 不带时取广播源地址的反序。</param>
    /// <param name="key">16 字节 bindkey（即米家 token）。</param>
    /// <returns>解密后的明文 object 数据。</returns>
    /// <exception cref="MiBleException">标签校验失败（token 错误或帧被篡改）。</exception>
    public static byte[] DecryptV4V5(
        ReadOnlySpan<byte> frame,
        int payloadStart,
        ReadOnlySpan<byte> macReversed,
        ReadOnlySpan<byte> key)
    {
        ValidateKey(key);
        ValidateMac(macReversed);

        if (frame.Length < payloadStart + 7 + 3)
        {
            throw new MiBleException("MiBeacon v4/v5 帧太短，无法定位加密载荷");
        }

        // nonce = MAC（反序，6 字节）+ product_id(2) + counter(1) + 扩展 counter(3) = 12 字节
        Span<byte> nonce = stackalloc byte[12];
        macReversed.CopyTo(nonce);
        frame.Slice(2, 3).CopyTo(nonce[6..]);
        frame.Slice(frame.Length - 7, 3).CopyTo(nonce[9..]);

        var ciphertext = frame.Slice(payloadStart, frame.Length - payloadStart - 7);
        var mic = frame.Slice(frame.Length - MicLength);

        var plaintext = new byte[ciphertext.Length];
        try
        {
            using var ccm = new AesCcm(key);
            ccm.Decrypt(nonce, ciphertext, mic, plaintext, stackalloc byte[] { AssociatedData });
        }
        catch (AuthenticationTagMismatchException ex)
        {
            throw new MiBleException("MiBeacon v4/v5 解密失败：token 不正确或帧被篡改", ex);
        }

        return plaintext;
    }

    /// <summary>
    /// 解密 MiBeacon v2/v3 载荷（旧版 CCM，跳过标签校验）。
    /// </summary>
    /// <param name="frame">完整 service data。</param>
    /// <param name="payloadStart">加密载荷的起始偏移。</param>
    /// <param name="macReversed">设备 MAC 的反序形式（6 字节）。</param>
    /// <param name="key">bindkey；12 字节的旧 key 会自动补齐为 16 字节。</param>
    /// <returns>解密后的明文（可能是垃圾数据，由调用方做结构检查）。</returns>
    public static byte[] DecryptV2V3(
        ReadOnlySpan<byte> frame,
        int payloadStart,
        ReadOnlySpan<byte> macReversed,
        ReadOnlySpan<byte> key)
    {
        ValidateMac(macReversed);
        if (frame.Length < payloadStart + MicLength)
        {
            throw new MiBleException("MiBeacon v2/v3 帧太短，无法定位加密载荷");
        }

        // nonce = frame[0:5]（2 + 2 + 1 字节头）+ frame[-4:-1] + MAC 反序前 5 字节 = 13 字节
        Span<byte> nonce = stackalloc byte[13];
        frame.Slice(0, 5).CopyTo(nonce);
        frame.Slice(frame.Length - 4, 3).CopyTo(nonce[5..]);
        macReversed[..5].CopyTo(nonce[8..]);

        var ciphertext = frame.Slice(payloadStart, frame.Length - payloadStart - MicLength);
        return CcmCtrTransform(ExpandLegacyKey(key), nonce, ciphertext);
    }

    private static void ValidateMac(ReadOnlySpan<byte> macReversed)
    {
        if (macReversed.Length != 6)
        {
            throw new MiBleException($"MAC 应为 6 字节，实际 {macReversed.Length}");
        }
    }

    /// <summary>旧版 12 字节 key 的补齐规则：<c>key[0:6] + 8d3d3c97 + key[6:12]</c>。</summary>
    public static byte[] ExpandLegacyKey(ReadOnlySpan<byte> key)
    {
        if (key.Length == 16)
        {
            return key.ToArray();
        }

        if (key.Length != 12)
        {
            throw new MiBleException($"旧版 MiBeacon key 应为 12 或 16 字节，实际 {key.Length}");
        }

        var expanded = new byte[16];
        key[..6].CopyTo(expanded);
        expanded[6] = 0x8d;
        expanded[7] = 0x3d;
        expanded[8] = 0x3c;
        expanded[9] = 0x97;
        // 注意不能用 expanded[10..]：数组的 Range 索引会走 GetSubArray 生成临时副本
        key[6..].CopyTo(expanded.AsSpan(10));
        return expanded;
    }

    /// <summary>
    /// 手工 CCM-CTR 解密（跳过 CBC-MAC 标签校验）。
    /// </summary>
    /// <remarks>
    /// CCM 的消息加密部分就是 AES-CTR（RFC 3610）：密钥流块
    /// <c>S_i = AES(flags ‖ nonce ‖ counter(i))</c>，i 从 1 开始；
    /// 其中 <c>q = 15 - nonce 长度</c>、<c>flags = q - 1</c>，计数器按大端写入块尾 q 字节。
    /// 计数器为 0 的块只用于生成标签，跳过标签校验时用不到。
    /// </remarks>
    public static byte[] CcmCtrTransform(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> data)
    {
        if (nonce.Length is < 7 or > 13)
        {
            throw new MiBleException($"CCM nonce 应为 7–13 字节，实际 {nonce.Length}");
        }

        // L = 15 - |nonce|（即长度字段的字节数 q）
        var q = 15 - nonce.Length;
        var flags = (byte)(q - 1);

        using var aes = Aes.Create();
        aes.Key = key.ToArray();
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.None;

        var result = new byte[data.Length];
        var block = new byte[16];
        var counter = 1;

        for (var offset = 0; offset < data.Length; offset += 16, counter++)
        {
            Array.Clear(block);
            block[0] = flags;
            nonce.CopyTo(block.AsSpan(1));

            // 计数器大端写入块尾 q 字节
            for (var i = 0; i < q; i++)
            {
                block[15 - i] = (byte)(counter >> (8 * i));
            }

            var keystream = aes.EncryptEcb(block, PaddingMode.None);
            var chunk = Math.Min(16, data.Length - offset);
            for (var i = 0; i < chunk; i++)
            {
                result[offset + i] = (byte)(data[offset + i] ^ keystream[i]);
            }
        }

        return result;
    }

    private static void ValidateKey(ReadOnlySpan<byte> key)
    {
        if (key.Length != 16)
        {
            throw new MiBleException($"MiBeacon v4/v5 的 key 应为 16 字节，实际 {key.Length}");
        }
    }
}

/// <summary>MiBeacon 协议异常。</summary>
public class MiBleException : MiHome.MiHomeException
{
    /// <summary>创建异常。</summary>
    public MiBleException(string message) : base(message)
    {
    }

    /// <summary>创建带内部异常的异常。</summary>
    public MiBleException(string message, Exception inner) : base(message, inner)
    {
    }
}
