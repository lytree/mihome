using MiHome.Cloud;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 加密与签名的黄金向量测试：向量按协议逐字节固定，任何改动都必须让这些断言继续成立。
/// </summary>
public class CryptoTests
{
    private const string SSecurity = Fixtures.SSecurity;
    private const string Nonce = "AQIDBAUGBwgJCg==";
    private const string SignedNonce = "hUXKr5AzbqGDTIQxA5yDYlgqFbRfh/TTZ+8b9T1iAPk=";
    private const string PlainSignature = "Zqw/qg2+6sFFPARK9N7y8dEhgHE=";
    private const string Uri = "/miotspec/prop/get";
    private const string DataJson = "{\"params\":[{\"did\":\"123456\",\"siid\":2,\"piid\":1}],\"datasource\":1}";

    [Fact]
    public void GetSignedNonce_MatchesReferenceVector()
    {
        Assert.Equal(SignedNonce, MiCrypto.GetSignedNonce(SSecurity, Nonce));
    }

    [Fact]
    public void Sign_MatchesReferenceVector()
    {
        var signature = MiCrypto.Sign(Uri, "POST", SignedNonce, new[]
        {
            new KeyValuePair<string, string>("data", DataJson),
        });

        Assert.Equal(PlainSignature, signature);
    }

    [Fact]
    public void GenerateEncParams_MatchesReferenceVector()
    {
        var parameters = MiCrypto.GenerateEncParams(
            Uri,
            "POST",
            SignedNonce,
            Nonce,
            new[] { new KeyValuePair<string, string>("data", DataJson) },
            SSecurity);

        Assert.Equal(
            new[] { "data", "rc4_hash__", "signature", "ssecurity", "_nonce" },
            parameters.Select(p => p.Key).ToArray());

        var map = parameters.ToDictionary(p => p.Key, p => p.Value);
        Assert.Equal("GlFYyhdO16veLLTSjR7mFEdlTNx5KWyf2slsMsMcpvwkKDJ1okdx/hJnvQJXCrCewpcCOTeB9M8o9pIdp/I=", map["data"]);
        Assert.Equal("OwJfhBRIiPPKZanv/zvdO1wRWZRzfh3Ci6MFLQ==", map["rc4_hash__"]);
        Assert.Equal("aANBut3loTvKYPY9dJaaAjRtWaE=", map["signature"]);
        Assert.Equal(SSecurity, map["ssecurity"]);
        Assert.Equal(Nonce, map["_nonce"]);
    }

    [Fact]
    public void EncryptRc4_MatchesReferenceVector()
    {
        Assert.Equal("CRZExwoP17GTYg==", MiCrypto.EncryptRc4(SignedNonce, "hello miot"));
    }

    [Fact]
    public void Rc4_RoundTrips()
    {
        const string plain = "{\"did\":\"1234567890\",\"value\":\"中文 & base64+/=\"}";
        var cipher = MiCrypto.EncryptRc4(SignedNonce, plain);
        Assert.Equal(plain, MiCrypto.DecryptRc4(SignedNonce, cipher));
    }

    [Fact]
    public void Decrypt_GzipPayload_MatchesReferenceVector()
    {
        const string payload = "fvggq2Uvutj+6UT/5bTAOTDtXD0aMBKHwiZpQQL/Yc5M20wIMmUqw6QUrf0uZhHIMvy2VAfzJA+PD+KHEB2dqDT71frJKvxPFBZoJtGPrNs=";
        const string expected = "{\"code\":0,\"result\":[{\"did\":\"1\",\"siid\":2,\"piid\":1,\"value\":true,\"code\":0}]}";

        Assert.Equal(expected, MiCrypto.Decrypt(SSecurity, Nonce, payload));
    }

    [Fact]
    public void GenNonce_HasExpectedShape()
    {
        var nonce = MiCrypto.GenNonce();
        var bytes = Convert.FromBase64String(nonce);

        // 8 字节随机数 + 3~5 字节分钟数
        Assert.InRange(bytes.Length, 11, 13);
    }

    [Fact]
    public void GenNonce_IsRandom()
    {
        Assert.NotEqual(MiCrypto.GenNonce(), MiCrypto.GenNonce());
    }
}
