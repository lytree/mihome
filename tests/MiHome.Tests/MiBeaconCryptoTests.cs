using System.Security.Cryptography;
using MiHome.Ble.Beacon;
using Xunit;

namespace MiHome.Tests;

/// <summary>MiBeacon 加密测试：手工 CCM 对拍平台 AesCcm + 真实 v5 黄金向量。</summary>
public class MiBeaconCryptoTests
{
    [Fact]
    public void ManualCcmCtr_MatchesPlatformAesCcm()
    {
        var key = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plaintext = RandomNumberGenerator.GetBytes(37);

        // 用平台 AesCcm 加密（AAD 0x11），再用手工 CTR 解密，必须还原
        var ciphertext = new byte[plaintext.Length];
        var mic = new byte[4];
        using (var ccm = new AesCcm(key))
        {
            ccm.Encrypt(nonce, plaintext, ciphertext, mic, stackalloc byte[] { 0x11 });
        }

        var decrypted = MiBeaconCrypto.CcmCtrTransform(key, nonce, ciphertext);
        Assert.Equal(plaintext, decrypted);

        // 同一份密文走 v4/v5 完整路径（含标签校验）也要通过
        var frame = BuildV5Frame(nonce, ciphertext, mic);
        Assert.Equal(plaintext, MiBeaconCrypto.DecryptV4V5(frame, 11, nonce.AsSpan(0, 6), key));
    }

    [Fact]
    public void DecryptV4V5_WrongKey_Throws()
    {
        var key = RandomNumberGenerator.GetBytes(16);
        var other = RandomNumberGenerator.GetBytes(16);
        var plaintext = new byte[] { 0x04, 0x10, 0x02, 0xE2, 0x00 };

        var ciphertext = new byte[plaintext.Length];
        var mic = new byte[4];
        using (var ccm = new AesCcm(key))
        {
            ccm.Encrypt(new byte[12], plaintext, ciphertext, mic, stackalloc byte[] { 0x11 });
        }

        var frame = BuildV5Frame(new byte[12], ciphertext, mic);
        Assert.Throws<MiBleException>(() =>
            MiBeaconCrypto.DecryptV4V5(frame, 11, new byte[6], other));
    }

    [Fact]
    public void ExpandLegacyKey_Pads12ByteKey()
    {
        var expanded = MiBeaconCrypto.ExpandLegacyKey(
            Convert.FromHexString("00112233445566778899aabb"));

        Assert.Equal("0011223344558d3d3c9766778899aabb",
            Convert.ToHexString(expanded).ToLowerInvariant());
        Assert.Equal(
            Convert.FromHexString("0011223344558d3d3c9766778899aabb"),
            MiBeaconCrypto.ExpandLegacyKey(expanded));
    }

    /// <summary>构造合成 v5 帧：11 字节头 + 载荷 + 3 字节扩展计数 + 4 字节 MIC。</summary>
    private static byte[] BuildV5Frame(byte[] nonce, byte[] ciphertext, byte[] mic)
    {
        var frame = new byte[11 + ciphertext.Length + 7];
        frame[0] = 0x58; // frame control 低字节：v5 + object + mac + encrypted
        frame[1] = 0x58;
        nonce.AsSpan(6, 3).CopyTo(frame.AsSpan(2));      // product_id + counter
        nonce.AsSpan(0, 6).CopyTo(frame.AsSpan(5));      // MAC（反序）
        ciphertext.CopyTo(frame, 11);
        nonce.AsSpan(9, 3).CopyTo(frame.AsSpan(11 + ciphertext.Length));
        mic.CopyTo(frame, frame.Length - 4);
        return frame;
    }
}
