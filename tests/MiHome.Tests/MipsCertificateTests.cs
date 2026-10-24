using Xunit;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using MiHome.Central;

namespace MiHome.Tests;

public sealed class MipsCertificateTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "mihome-central-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void EnsureCaFile_WritesEmbeddedCaAndVerifiesHash()
    {
        var store = NewStore();

        Assert.True(store.EnsureCaFile());
        Assert.True(File.Exists(store.CaFile));
        Assert.True(MipsCertificateStore.VerifyCaContent(File.ReadAllText(store.CaFile)));
        Assert.Equal(MipsCertificateStore.CaSha256, Sha256(File.ReadAllText(store.CaFile)));
    }

    [Fact]
    public void EnsureCaFile_RepairsTamperedFile()
    {
        var store = NewStore();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(store.CaFile, "broken");

        Assert.True(store.EnsureCaFile());
        Assert.True(MipsCertificateStore.VerifyCaContent(File.ReadAllText(store.CaFile)));
    }

    [Fact]
    public void LoadCaCertificates_ReturnsRootAndIntermediate()
    {
        var store = NewStore();
        store.EnsureCaFile();

        var certificates = store.LoadCaCertificates();

        Assert.Equal(2, certificates.Count);
        Assert.Contains(certificates, c => c.Subject.Contains("Mijia Root", StringComparison.Ordinal));
        Assert.Contains(certificates, c => c.Subject.Contains("CENTRAL GATEWAY", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildCommonName_MatchesOfficialFormat()
    {
        var cn = MipsCertificateStore.BuildCommonName("12345", "999");

        Assert.StartsWith("mips.12345.", cn);
        Assert.EndsWith(".2", cn);

        var hash = cn["mips.12345.".Length..^2];
        Assert.Equal(40, hash.Length);
        Assert.All(hash, c => Assert.True(char.IsAsciiHexDigitLower(c)));
    }

    [Fact]
    public void BuildCommonName_IsDeterministicAndDidSensitive()
    {
        Assert.Equal(
            MipsCertificateStore.BuildCommonName("1", "999"),
            MipsCertificateStore.BuildCommonName("1", "999"));

        Assert.NotEqual(
            MipsCertificateStore.BuildCommonName("1", "999"),
            MipsCertificateStore.BuildCommonName("1", "1000"));
    }

    [Fact]
    public void EnsureKey_ReusesExistingFile()
    {
        var store = NewStore();

        var first = store.EnsureKey();
        var second = store.EnsureKey();

        Assert.Equal(first, second);
        Assert.Contains("BEGIN PRIVATE KEY", first);
    }

    [Fact]
    public void GenerateCsr_ContainsExpectedSubject()
    {
        var store = NewStore();
        var key = store.EnsureKey();

        var csr = store.GenerateCsr(key, "12345", "999");

        Assert.StartsWith("-----BEGIN CERTIFICATE REQUEST-----", csr);
        Assert.Contains("-----END CERTIFICATE REQUEST-----", csr);

        var der = Convert.FromBase64String(
            string.Concat(csr
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(line => !line.StartsWith("-----", StringComparison.Ordinal))));

        var text = Encoding.ASCII.GetString(der);
        Assert.Contains(MipsCertificateStore.BuildCommonName("12345", "999"), text);
        Assert.Contains("Mijia Device", text);
    }

    [Fact]
    public void LoadClientCertificate_RoundTripsPrivateKey()
    {
        var store = NewStore();
        var keyPem = store.EnsureKey();

        using var key = ECDsa.Create();
        key.ImportFromPem(keyPem);

        var request = new CertificateRequest(
            new X500DistinguishedName($"CN={MipsCertificateStore.BuildCommonName("12345", "999")}"),
            key,
            HashAlgorithmName.SHA256);

        using var selfSigned = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddDays(30));

        store.SaveCertificate(selfSigned.ExportCertificatePem());

        Assert.True(store.HasClientCertificate);

        using var loaded = store.LoadClientCertificate();
        Assert.True(loaded.HasPrivateKey);
        Assert.Contains("mips.12345.", loaded.Subject);
    }

    [Fact]
    public void RemainingValidity_ReflectsCertificateLifetime()
    {
        var store = NewStore();
        var keyPem = store.EnsureKey();

        using var key = ECDsa.Create();
        key.ImportFromPem(keyPem);
        var request = new CertificateRequest("CN=test", key, HashAlgorithmName.SHA256);
        using var selfSigned = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddDays(10));

        store.SaveCertificate(selfSigned.ExportCertificatePem());

        var remaining = store.RemainingValidity();

        Assert.NotNull(remaining);
        Assert.InRange(remaining!.Value, TimeSpan.FromDays(9), TimeSpan.FromDays(11));
    }

    [Fact]
    public void LoadClientCertificate_WithoutFiles_ExplainsHowToFix()
    {
        var store = NewStore();

        var error = Assert.Throws<MipsException>(() => store.LoadClientCertificate());

        Assert.Contains("mihome central cert", error.Message);
    }

    [Fact]
    public void Paths_FollowOfficialLayout()
    {
        var store = NewStore();

        Assert.Equal("mihome_ca.cert", Path.GetFileName(store.CaFile));
        Assert.Equal("user1_cn.key", Path.GetFileName(store.KeyFile));
        Assert.Equal("user1_cn.cert", Path.GetFileName(store.CertFile));
        Assert.Equal(_directory, store.DirectoryPath);
    }

    private MipsCertificateStore NewStore() => new(_directory, "user1", "cn");

    private static string Sha256(string text)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
