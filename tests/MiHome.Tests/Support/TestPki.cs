using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace MiHome.Tests.Support;

/// <summary>
/// 测试用的临时 PKI：自签根 CA、网关服务器证书、客户端证书，全部 P-256。
/// </summary>
/// <remarks>
/// <para>
/// 这套证书只为让 <see cref="Channels.CentralMqttChannel"/> 能走完真实的 mTLS 握手而存在：
/// 生产环境里客户端证书由小米云端用 CSR 签发，这里换成自签根签发，链路校验规则完全一致。
/// </para>
/// <para>
/// 客户端证书与私钥按 <see cref="Central.MipsCertificateStore"/> 的命名约定
/// （<c>{uid}_{region}.cert</c> / <c>{uid}_{region}.key</c>）落到临时目录，通道即可原样加载。
/// </para>
/// </remarks>
internal sealed class TestPki : IDisposable
{
    private readonly string _root;

    private TestPki(
        string root,
        X509Certificate2 serverCertificate,
        string caPemFile,
        string clientDirectory)
    {
        _root = root;
        ServerCertificate = serverCertificate;
        CaPemFile = caPemFile;
        ClientDirectory = clientDirectory;
    }

    /// <summary>网关侧使用的服务器证书（带私钥）。</summary>
    public X509Certificate2 ServerCertificate { get; }

    /// <summary>可信根 CA 的 PEM 文件，作为通道的 <c>CaFilePath</c>。</summary>
    public string CaPemFile { get; }

    /// <summary>客户端证书目录，内含 <c>{uid}_{region}.cert</c> 与 <c>.key</c>。</summary>
    public string ClientDirectory { get; }

    /// <summary>客户端证书主题，用于断言网关确实收到了客户端证书。</summary>
    public static string ClientSubject => "CN=mips.test.0000, O=Mijia Device, C=CN";

    /// <summary>创建一套全新的临时证书。</summary>
    /// <param name="uid">客户端证书文件名里的 uid。</param>
    /// <param name="region">客户端证书文件名里的区域。</param>
    public static TestPki Create(string uid = "10001", string region = "cn")
    {
        var root = Path.Combine(Path.GetTempPath(), "mihome-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        var notBefore = DateTimeOffset.UtcNow.AddDays(-1);
        var notAfter = DateTimeOffset.UtcNow.AddDays(30);

        // 1) 根 CA
        using var rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var rootRequest = new CertificateRequest(
            "CN=MiHome Test Root, O=MiHome.Tests, C=CN",
            rootKey,
            HashAlgorithmName.SHA256);

        rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature,
            true));
        rootRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(rootRequest.PublicKey, false));

        using var rootCertificate = rootRequest.CreateSelfSigned(notBefore, notAfter);

        var caPemFile = Path.Combine(root, "test-ca.pem");
        File.WriteAllText(caPemFile, rootCertificate.ExportCertificatePem(), new UTF8Encoding(false));

        // 2) 网关服务器证书（localhost / 127.0.0.1）
        using var serverKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var serverRequest = new CertificateRequest("CN=localhost", serverKey, HashAlgorithmName.SHA256);
        serverRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        serverRequest.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
            false));
        serverRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") },
            false));

        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(IPAddress.Loopback);
        serverRequest.CertificateExtensions.Add(san.Build());

        var serverSigned = serverRequest.Create(rootCertificate, notBefore, notAfter, NewSerial());
        using var serverWithKey = serverSigned.CopyWithPrivateKey(serverKey);

        // Windows 的 SslStream 不接受临时密钥，必须经 PFX 重导入（与生产代码同样的坑）
        var serverCertificate = X509CertificateLoader.LoadPkcs12(
            serverWithKey.Export(X509ContentType.Pfx),
            password: null,
            X509KeyStorageFlags.Exportable);

        // 3) 客户端证书（clientAuth，按通道约定落盘）
        using var clientKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clientRequest = new CertificateRequest(ClientSubject, clientKey, HashAlgorithmName.SHA256);
        clientRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        clientRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false));
        clientRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.2") },
            false));

        using var clientCertificate = clientRequest.Create(rootCertificate, notBefore, notAfter, NewSerial());

        var clientDirectory = Path.Combine(root, "cert");
        Directory.CreateDirectory(clientDirectory);

        var stem = $"{uid}_{region}";
        File.WriteAllText(
            Path.Combine(clientDirectory, stem + ".cert"),
            clientCertificate.ExportCertificatePem(),
            new UTF8Encoding(false));
        File.WriteAllText(
            Path.Combine(clientDirectory, stem + ".key"),
            clientKey.ExportPkcs8PrivateKeyPem(),
            new UTF8Encoding(false));

        return new TestPki(root, serverCertificate, caPemFile, clientDirectory);
    }

    private static byte[] NewSerial()
    {
        var serial = RandomNumberGenerator.GetBytes(8);
        serial[0] &= 0x7F; // 正数
        return serial;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        ServerCertificate.Dispose();

        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论
        }
    }
}
