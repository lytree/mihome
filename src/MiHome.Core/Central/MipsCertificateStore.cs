using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace MiHome.Central;

/// <summary>
/// 中枢网关 mTLS 证书管理：内置小米 CA、生成密钥与 CSR、保存网关签发的客户端证书。
/// </summary>
/// <remarks>
/// <para>
/// 文件布局与官方实现一致（默认位于 <c>%LOCALAPPDATA%\mihome\cert</c>）：
/// </para>
/// <list type="bullet">
/// <item><c>mihome_ca.cert</c> —— 小米根 CA + 「MIOT CENTRAL GATEWAY」中间 CA，内容由 SHA-256 校验</item>
/// <item><c>{uid}_{region}.key</c> —— 客户端私钥（PEM，PKCS#8）</item>
/// <item><c>{uid}_{region}.cert</c> —— 云端签发的客户端证书（PEM）</item>
/// </list>
/// <para>
/// <b>与官方实现的差异</b>：官方用 Ed25519 生成密钥，而 .NET 的 TLS 栈无法加载 Ed25519 私钥
/// （<c>1.3.101.112 is not a known key algorithm</c>），因此这里用 ECDSA P-256。
/// 证书主题、CN 格式、CSR 提交方式完全一致，若云端只按 CSR 签名即可正常签发；
/// 若网关拒绝 P-256 客户端证书，则需要在支持 Ed25519 的运行时（如官方 HA 集成）中中转。
/// </para>
/// </remarks>
public sealed class MipsCertificateStore
{
    /// <summary>CA 证书文件名。</summary>
    public const string CaFileName = "mihome_ca.cert";

    /// <summary>内置 CA 证书的 SHA-256（小写十六进制）。</summary>
    public const string CaSha256 = "8b7bf306be3632e08b0ead308249e5f2b2520dc921ad143872d5fcc7c68d6759";

    /// <summary>
    /// 内置的小米 CA 证书：第一段是「Mijia Root」，第二段是它签发的「MIOT CENTRAL GATEWAY」中间 CA。
    /// 中枢网关的服务器证书由后者签发，所以两段都要加入信任链。
    /// </summary>
    public const string CaPem =
        "-----BEGIN CERTIFICATE-----\n" +
        "MIIBazCCAQ+gAwIBAgIEA/UKYDAMBggqhkjOPQQDAgUAMCIxEzARBgNVBAoTCk1p\n" +
        "amlhIFJvb3QxCzAJBgNVBAYTAkNOMCAXDTE2MTEyMzAxMzk0NVoYDzIwNjYxMTEx\n" +
        "MDEzOTQ1WjAiMRMwEQYDVQQKEwpNaWppYSBSb290MQswCQYDVQQGEwJDTjBZMBMG\n" +
        "ByqGSM49AgEGCCqGSM49AwEHA0IABL71iwLa4//4VBqgRI+6xE23xpovqPCxtv96\n" +
        "2VHbZij61/Ag6jmi7oZ/3Xg/3C+whglcwoUEE6KALGJ9vccV9PmjLzAtMAwGA1Ud\n" +
        "EwQFMAMBAf8wHQYDVR0OBBYEFJa3onw5sblmM6n40QmyAGDI5sURMAwGCCqGSM49\n" +
        "BAMCBQADSAAwRQIgchciK9h6tZmfrP8Ka6KziQ4Lv3hKfrHtAZXMHPda4IYCIQCG\n" +
        "az93ggFcbrG9u2wixjx1HKW4DUA5NXZG0wWQTpJTbQ==\n" +
        "-----END CERTIFICATE-----\n" +
        "-----BEGIN CERTIFICATE-----\n" +
        "MIIBjzCCATWgAwIBAgIBATAKBggqhkjOPQQDAjAiMRMwEQYDVQQKEwpNaWppYSBS\n" +
        "b290MQswCQYDVQQGEwJDTjAgFw0yMjA2MDkxNDE0MThaGA8yMDcyMDUyNzE0MTQx\n" +
        "OFowLDELMAkGA1UEBhMCQ04xHTAbBgNVBAoMFE1JT1QgQ0VOVFJBTCBHQVRFV0FZ\n" +
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEdYrzbnp/0x/cZLZnuEDXTFf8mhj4\n" +
        "CVpZPwgj9e9Ve5r3K7zvu8Jjj7JF1JjQYvEC6yhp1SzBgglnK4L8xQzdiqNQME4w\n" +
        "HQYDVR0OBBYEFCf9+YBU7pXDs6K6CAQPRhlGJ+cuMB8GA1UdIwQYMBaAFJa3onw5\n" +
        "sblmM6n40QmyAGDI5sURMAwGA1UdEwQFMAMBAf8wCgYIKoZIzj0EAwIDSAAwRQIh\n" +
        "AKUv+c8v98vypkGMTzMwckGjjVqTef8xodsy6PhcSCq+AiA/n9mDs62hAo5zXyJy\n" +
        "Bs1s7mqXPf1XgieoxIvs1MqyiA==\n" +
        "-----END CERTIFICATE-----\n";

    /// <summary>创建证书存储。</summary>
    /// <param name="directory">证书目录，默认 <c>%LOCALAPPDATA%\mihome\cert</c>。</param>
    /// <param name="uid">小米账号 uid，用于文件名与证书 CN。</param>
    /// <param name="cloudServer">云服务区域，默认 <c>cn</c>（中枢网关目前仅中国大陆支持）。</param>
    public MipsCertificateStore(string? directory = null, string uid = "", string cloudServer = "cn")
    {
        DirectoryPath = string.IsNullOrWhiteSpace(directory) ? DefaultDirectory : Path.GetFullPath(directory);
        Uid = uid ?? string.Empty;
        CloudServer = string.IsNullOrWhiteSpace(cloudServer) ? "cn" : cloudServer;
    }

    /// <summary>默认证书目录。</summary>
    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "mihome",
        "cert");

    /// <summary>证书目录。</summary>
    public string DirectoryPath { get; }

    /// <summary>账号 uid。</summary>
    public string Uid { get; }

    /// <summary>云服务区域。</summary>
    public string CloudServer { get; }

    /// <summary>CA 证书路径。</summary>
    public string CaFile => Path.Combine(DirectoryPath, CaFileName);

    /// <summary>客户端私钥路径。</summary>
    public string KeyFile => Path.Combine(DirectoryPath, FileStem + ".key");

    /// <summary>客户端证书路径。</summary>
    public string CertFile => Path.Combine(DirectoryPath, FileStem + ".cert");

    private string FileStem => $"{Uid}_{CloudServer}";

    /// <summary>
    /// 确保 CA 证书文件存在且内容正确（不一致时重写）。返回是否校验通过。
    /// </summary>
    public bool EnsureCaFile()
    {
        System.IO.Directory.CreateDirectory(DirectoryPath);

        if (File.Exists(CaFile))
        {
            var current = File.ReadAllText(CaFile);
            if (ComputeSha256(current) == CaSha256)
            {
                return true;
            }
        }

        File.WriteAllText(CaFile, CaPem, new UTF8Encoding(false));
        return ComputeSha256(File.ReadAllText(CaFile)) == CaSha256;
    }

    /// <summary>加载用于校验网关服务器证书的 CA 集合（根 + 中间）。</summary>
    public X509Certificate2Collection LoadCaCertificates()
    {
        var collection = new X509Certificate2Collection();
        var pem = File.Exists(CaFile) ? File.ReadAllText(CaFile) : CaPem;
        collection.ImportFromPem(pem);
        return collection;
    }

    /// <summary>
    /// 生成客户端私钥（P-256，PEM/PKCS#8）并写入磁盘，返回 PEM 文本。
    /// 已有密钥文件时直接复用，避免重复申请证书。
    /// </summary>
    public string EnsureKey()
    {
        System.IO.Directory.CreateDirectory(DirectoryPath);

        if (File.Exists(KeyFile))
        {
            var existing = File.ReadAllText(KeyFile);
            if (!string.IsNullOrWhiteSpace(existing))
            {
                return existing;
            }
        }

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pem = key.ExportPkcs8PrivateKeyPem();
        File.WriteAllText(KeyFile, pem, new UTF8Encoding(false));
        return pem;
    }

    /// <summary>
    /// 生成证书签名请求（PEM）。主题与官方实现一致：
    /// <c>C=CN, O=Mijia Device, CN=mips.{uid}.{sha1(did)}.2</c>。
    /// </summary>
    public string GenerateCsr(string keyPem, string uid, string did)
    {
        ArgumentException.ThrowIfNullOrEmpty(keyPem);
        ArgumentException.ThrowIfNullOrEmpty(uid);
        ArgumentException.ThrowIfNullOrEmpty(did);

        using var key = ECDsa.Create();
        key.ImportFromPem(keyPem);
        var subject = new X500DistinguishedName(BuildSubject(uid, did));
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256);

        var der = request.CreateSigningRequest();
        return PemEncoding.WriteString("CERTIFICATE REQUEST", der);
    }

    /// <summary>构造证书主题字符串。</summary>
    public static string BuildSubject(string uid, string did)
        => $"C=CN, O=Mijia Device, CN={BuildCommonName(uid, did)}";

    /// <summary>构造证书 CN：<c>mips.{uid}.{sha1(did)}.2</c>。</summary>
    public static string BuildCommonName(string uid, string did)
    {
        ArgumentException.ThrowIfNullOrEmpty(uid);
        ArgumentException.ThrowIfNullOrEmpty(did);

        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(did))).ToLowerInvariant();
        return $"mips.{uid}.{hash}.2";
    }

    /// <summary>保存云端签发的客户端证书。</summary>
    public void SaveCertificate(string certPem)
    {
        ArgumentException.ThrowIfNullOrEmpty(certPem);
        System.IO.Directory.CreateDirectory(DirectoryPath);
        File.WriteAllText(CertFile, certPem, new UTF8Encoding(false));
    }

    /// <summary>是否已有客户端证书与私钥。</summary>
    public bool HasClientCertificate => File.Exists(CertFile) && File.Exists(KeyFile);

    /// <summary>
    /// 加载客户端证书（带私钥）。
    /// </summary>
    /// <exception cref="MipsException">证书缺失、格式不受支持（如 Ed25519）或私钥无法使用。</exception>
    public X509Certificate2 LoadClientCertificate()
    {
        if (!HasClientCertificate)
        {
            throw new MipsException(
                $"缺少客户端证书，请先运行 mihome central cert 申请（期望文件：{CertFile} 与 {KeyFile}）");
        }

        X509Certificate2 raw;
        try
        {
            raw = X509Certificate2.CreateFromPemFile(CertFile, KeyFile);
        }
        catch (CryptographicException ex) when (ex.Message.Contains("1.3.101.112", StringComparison.Ordinal))
        {
            throw new MipsException(
                "证书私钥是 Ed25519，.NET 的 TLS 栈无法加载（平台限制）。" +
                "请改用在支持 Ed25519 的运行时中中转，或重新用 mihome central cert 生成 P-256 证书。", ex);
        }
        catch (CryptographicException ex)
        {
            throw new MipsException($"加载客户端证书失败：{ex.Message}", ex);
        }

        try
        {
            // Windows 的 SChannel 不接受临时密钥，必须经 PFX 重导入，否则握手阶段报
            // "Authentication failed, see inner exception"（已实测）。
            var pfx = raw.Export(X509ContentType.Pfx);
            raw.Dispose();
            return X509CertificateLoader.LoadPkcs12(pfx, password: null, X509KeyStorageFlags.Exportable);
        }
        catch (CryptographicException ex)
        {
            raw.Dispose();
            throw new MipsException($"导出客户端证书失败：{ex.Message}", ex);
        }
    }

    /// <summary>客户端证书剩余有效期；缺失或已过期返回 <c>null</c>。</summary>
    public TimeSpan? RemainingValidity()
    {
        if (!File.Exists(CertFile))
        {
            return null;
        }

        try
        {
            // 注意：单参数的 CreateFromPemFile 会把文件当成「证书 + 私钥」，证书文件里没有私钥时会抛异常，
            // 所以这里必须用 CreateFromPem 只读证书。
            using var cert = X509Certificate2.CreateFromPem(File.ReadAllText(CertFile));
            var remaining = cert.NotAfter.ToUniversalTime() - DateTime.UtcNow;
            return remaining > TimeSpan.Zero ? remaining : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>校验文件内容是否与内置 CA 一致。</summary>
    public static bool VerifyCaContent(string pem)
        => ComputeSha256(pem) == CaSha256;

    private static string ComputeSha256(string text)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
