using Xunit;
using MiHome.Central;
using MiHome.Channels;
using MiHome.Diagnostics;

namespace MiHome.Tests;

public class CentralDiagnosticsTests
{
    [Fact]
    public async Task Check_WithoutCertificate_SuggestsCertCommand()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mihome-diag-" + Guid.NewGuid().ToString("N"));
        try
        {
            var diagnosis = await CentralDiagnostics.CheckAsync(
                new CentralMipsOptions
                {
                    Uid = "12345",
                    Host = "192.168.1.10", // 指定 host 以跳过 mDNS 发现，测试不依赖网络
                    CertDirectory = dir,
                },
                connect: false);

            Assert.False(diagnosis.CertificateReady);
            Assert.Null(diagnosis.RemainingValidity);
            Assert.True(diagnosis.CaReady); // 内置 CA 文本自身校验通过
            Assert.False(diagnosis.Connected);
            Assert.Contains("mihome central cert", diagnosis.Summary);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Check_WithCertificateButConnectDisabled_ReportsCertificateState()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mihome-diag-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new MipsCertificateStore(dir, "12345");
            store.EnsureKey();
            using (var key = System.Security.Cryptography.ECDsa.Create())
            {
                var request = new System.Security.Cryptography.X509Certificates.CertificateRequest(
                    MipsCertificateStore.BuildSubject("12345", "999"), key, System.Security.Cryptography.HashAlgorithmName.SHA256);
                store.SaveCertificate(request.CreateSelfSigned(
                    DateTimeOffset.UtcNow.AddMinutes(-5),
                    DateTimeOffset.UtcNow.AddDays(30)).ExportCertificatePem());
            }

            Assert.True(store.HasClientCertificate);

            var diagnosis = await CentralDiagnostics.CheckAsync(
                new CentralMipsOptions
                {
                    Uid = "12345",
                    Host = "192.168.1.10",
                    CertDirectory = dir,
                },
                connect: false);

            Assert.True(diagnosis.CertificateReady);
            Assert.NotNull(diagnosis.RemainingValidity);
            Assert.True(diagnosis.RemainingValidity > TimeSpan.FromDays(25));
            Assert.False(diagnosis.Connected);

            // 没连网关时不能说「可用」，但也不该提示去申请证书
            Assert.DoesNotContain("central cert", diagnosis.Summary);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void Summary_WhenConnected_MentionsEndpointAndDeviceCount()
    {
        var diagnosis = new CentralDiagnosis
        {
            CertificateReady = true,
            Connected = true,
            Endpoint = "192.168.1.10:8883",
            DeviceCount = 7,
            RemainingValidity = TimeSpan.FromDays(20),
        };

        Assert.True(diagnosis.Usable);
        Assert.Contains("192.168.1.10:8883", diagnosis.Summary);
        Assert.Contains("7 台设备", diagnosis.Summary);
        Assert.Contains("20 天", diagnosis.Summary);
    }

    [Fact]
    public void Summary_WithoutGateways_ExplainsWhichGatewayIsNeeded()
    {
        var diagnosis = new CentralDiagnosis { CertificateReady = true, CertificateDirectory = "/tmp/cert" };
        Assert.Contains("未发现中枢网关", diagnosis.Summary);
    }

    [Fact]
    public void Summary_WithNonPrimaryGateway_ExplainsRoleRequirement()
    {
        var diagnosis = new CentralDiagnosis
        {
            CertificateReady = true,
            CertificateDirectory = "/tmp/cert",
            Gateways = new[]
            {
                new MipsServiceInfo
                {
                    Name = "gateway-2",
                    Address = "192.168.1.11",
                    Port = 8883,
                    Did = "111",
                    GroupId = "g1",
                    Role = 2,
                    SuiteMqtt = true,
                },
            },
        };

        Assert.Contains("role=1", diagnosis.Summary);
    }

    [Fact]
    public void Summary_WhenNotProbed_ReturnsTheError()
    {
        var diagnosis = new CentralDiagnosis { Error = "缺少账号 uid" };
        Assert.Equal("缺少账号 uid", diagnosis.Summary);
    }

    [Fact]
    public void Summary_WhenConnectFails_KeepsTheReason()
    {
        var diagnosis = new CentralDiagnosis
        {
            CertificateReady = true,
            CertificateDirectory = "/tmp/cert",
            Gateways = new[]
            {
                new MipsServiceInfo
                {
                    Name = "gateway",
                    Address = "192.168.1.10",
                    Port = 8883,
                    Did = "111",
                    GroupId = "g1",
                    Role = 1,
                    SuiteMqtt = true,
                },
            },
            Error = "TLS 握手失败",
        };

        Assert.Contains("TLS 握手失败", diagnosis.Summary);
    }
}
