using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MiHome.Interconnect.MiDrop;

/// <summary>
/// MiDrop 数据面的 HTTP 契约（反编译 <c>MiDropTransfer.dll</c> 得出）。
/// 传输为 HTTPS over TCP，固定端口 10000；证书与私钥以 PEM 内嵌在模块里。
/// </summary>
public static class MiDropHttpProtocol
{
    public const int Port = 10000;

    public const string FileInfoPath = "/api/1.0/fileinfo";
    public const string FilePath = "/api/1.0/file";
    public const string FileVerifyPath = "/api/1.0/fileverify";
    public const string TaskCompletePath = "/api/1.0/taskcomplete";
    public const string ReportPath = "/api/1.0/report";
    public const string ClipDataPath = "/api/1.0/clipdata";
    public const string ThumbnailPath = "/api/1.0/thumbnail";

    /// <summary>反编译 <c>MiDropTransfer.dll</c> 内嵌的自签名证书（C=CN/O=Mi，2019–2101）。</summary>
    public const string CertificatePem = """
        -----BEGIN CERTIFICATE-----
        MIIDeTCCAmGgAwIBAgIUfkXtvgY22DRk7wpnOmUvSv6y/N4wDQYJKoZIhvcNAQEL
        BQAwSzELMAkGA1UEBhMCQ04xEDAOBgNVBAgMB0JlaWppbmcxEDAOBgNVBAcMB0Jl
        aWppbmcxCzAJBgNVBAoMAk1pMQswCQYDVQQLDAJNaTAgFw0xOTA3MTEwODQ4MzVa
        GA8yMTAxMDgzMDA4NDgzNVowSzELMAkGA1UEBhMCQ04xEDAOBgNVBAgMB0JlaWpp
        bmcxEDAOBgNVBAcMB0JlaWppbmcxCzAJBgNVBAoMAk1pMQswCQYDVQQLDAJNaTCC
        ASIwDQYJKoZIhvcNAQEBBQADggEPADCCAQoCggEBAM/BE8n0Cf/BnT/Wxn98b8KW
        jWG7wox4mAxytP0blGXzh+He8Xdad/ryV6Xn/cCnMoUthAbRGtB+B+CxBWZaTjlj
        Jv+34MkJkomtXAi69eQoahi1cFIhwObCCa0VgSL3thgpqABSM4wQRQ0DN7Lfoyda
        OiyMBAtXXsL7VX3qu2UmWSOnFUq4deJgJRqk3TMSm6EppGSwh/P6r9FUsksiUYAP
        sRBBwPmJ2HyWIRI8j5TVOluXwSh7J9hlwE0FuW4e404oqqKF1Ohck3l+BqR+gfUk
        +pVfFFi7Gw39t6PP107TTv6ml/edHL++sSWUi+LZTdxntqr2w60/E88ch4D9zgkC
        AwEAAaNTMFEwHQYDVR0OBBYEFFaytxZNNW35fS2sOOaZ9Q9Sh+gvMB8GA1UdIwQY
        MBaAFFaytxZNNW35fS2sOOaZ9Q9Sh+gvMA8GA1UdEwEB/wQFMAMBAf8wDQYJKoZI
        hvcNAQELBQADggEBAHMdhja7WH9ugCViDMqxQP/C4bBaTtzRW2U4Le6CjqMD0NGh
        2t7/ZARYluyhyN91F2qsBVOOfsPkouEYBdeQxS28S/hsVPcpkPaVr3E4MXfS4t4p
        XeAik60vso74bL2CFc3X0EyAWbfWHRIPguAn0kq2qCeSbjSQq4IpLCWPcDanUxvm
        Aro+n8Czn1S9DkVLmmZ/wmgKmyTynxC09W/F1lrAD2oHDwjLd8gRQ8Iv3eHTg84D
        VmXw9P9Mee7Ur71EtO4uCZIEFFhZpKdM0ZzJ5wsC0+LBbBuSWU588kj2Pd4AA0MV
        5ppg0nf00MfkU12wuVbp1qQ+9d0NuQQHYquU+Gs=
        -----END CERTIFICATE-----
        """;

    /// <summary>与上面证书配对的 RSA 私钥（同一模块内嵌）。</summary>
    public const string PrivateKeyPem = """
        -----BEGIN PRIVATE KEY-----
        MIIEvgIBADANBgkqhkiG9w0BAQEFAASCBKgwggSkAgEAAoIBAQDPwRPJ9An/wZ0/
        1sZ/fG/Clo1hu8KMeJgMcrT9G5Rl84fh3vF3Wnf68lel5/3ApzKFLYQG0RrQfgfg
        sQVmWk45Yyb/t+DJCZKJrVwIuvXkKGoYtXBSIcDmwgmtFYEi97YYKagAUjOMEEUN
        Azey36MnWjosjAQLV17C+1V96rtlJlkjpxVKuHXiYCUapN0zEpuhKaRksIfz+q/R
        VLJLIlGAD7EQQcD5idh8liESPI+U1Tpbl8EoeyfYZcBNBbluHuNOKKqihdToXJN5
        fgakfoH1JPqVXxRYuxsN/bejz9dO007+ppf3nRy/vrEllIvi2U3cZ7aq9sOtPxPP
        HIeA/c4JAgMBAAECggEAFSDUq2A3OBxvqpNkIoj8MLTw8fSPZ4vIItPzlh4c7HVk
        51KuCe5Yb1wAD+5U/yfB2otzduIDMRrwICjAnNUoSWvNBoqjwK5JidjomDazVR3L
        FHI3VxL5tD4dj821EWJR0YlC/a1ecqsg6p7eJkHaLOFfMzKWIrUi/P9khWa+4h1i
        NxMQ2r/avWBGfUs2cx5WE4H56SeOiIBOJwujLy203uGsltAfCXmF7n2QB73oBRW2
        +e9ySDVlMrzBqoU0StmuBmRLv9uZn/+Kx4iRlF1StqF/SRc3m7NA3RWvsInxpiCl
        I9Jk8jlv3vqwd76kp+EJPh/MhsZkgut7Zo0YiFW7kQKBgQD6tImSQdgG4ccew2WS
        wPCpBYMCYGzXnkalN2imRJoyE4Ud5ifzheTC7wPrAif4q0rK0kmFoCI1e1fYarib
        WdT5AScklGWcBCeMHzZKOTtKS+4E7BLVUatupbYfDdiVQAS/qQ6z5yoaJPh+c6Bt
        5WPmXVKgEkTW7kqfDsEeCZ30DQKBgQDUJFIslO3lhogNijpsMfVYvsFZkjVV6pXJ
        tsaWusrMyEfqhxAq4SEOBjJb9h4zeFucrlrIvVOhber52VtWFA8xFkKLsgtskVnp
        FT6qwM3zLa5qrDxu2cgYP58GY+TQcIJ1z/v08NLM0K4FbpQxZ7/z4JpOYjHlA3pW
        8buWHsDW7QKBgQC1k5CYF4xI37mB9G9arNcg89cBH6l1OTNdchYfZkxvvGeLUijZ
        Xb5j2QzzZupgVl+jKk8JswNTzPPA0PrHuXZgqo8ZFUnKh8/E0s5VT8I7e2b2taym
        R7JsPyT6tOKKpoVJ8z2s2t5JdUFtBH3LWnrSXAD94n1tVcVCEkOYZ8q4+QKBgA9D
        KbJRaKgpvKIUvs1H7tnap3h1P2cWAH7JqpHvkGWZRytFWlFrbwBeS8M3+sZDM3wb
        QybMEDc9/DjLfXm86bbjXhhEz/OYpXpSb/bC9k43jCPajmJ/QpkUArHn/+9LGOe2
        9e6SYOghX1O+t+SyDSpTj2ZyRBqw3F1i+Nb9EWylAoGBAPqrTw/hD04BNiFrcoKN
        z/9t33/6GMA4bjTdhyFJf0B4sLMYI/IA2sWjeBspSMGfESUc1POtwyR68+VxAlxc
        5ltgbjR0G8hefTtkyE7LKmq51zSlAK3lKsPn6u8o3NYvEGdyJfkTPTtbtQh4SKH1
        7k/q6PPbdBIfDcQ3O5k9qtYw
        -----END PRIVATE KEY-----
        """;

    public static X509Certificate2 CreateCertificate()
    {
        using var ephemeral = X509Certificate2.CreateFromPem(CertificatePem, PrivateKeyPem);
        return X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pkcs12), password: null);
    }

    /// <summary>把目录展开成任务文件项：按路径排序，文件名保留目录内相对路径（<c>/</c> 分隔）。</summary>
    public static IReadOnlyList<MiDropHttpFileSource> FromDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException($"互传目录不存在：{directory}");
        }

        return Directory
            .EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .Select((path, index) => new MiDropHttpFileSource(
                Id: (index + 1).ToString(CultureInfo.InvariantCulture),
                Path: path,
                Name: Path.GetRelativePath(directory, path).Replace('\\', '/')))
            .ToArray();
    }

    /// <summary>把文件 / 目录混合列表展开成任务文件项。</summary>
    public static IReadOnlyList<MiDropHttpFileSource> FromPaths(IEnumerable<string> paths)
    {
        var files = new List<string>();
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
            {
                files.AddRange(Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories));
            }
            else if (File.Exists(path))
            {
                files.Add(path);
            }
            else
            {
                throw new FileNotFoundException($"互传文件不存在：{path}", path);
            }
        }

        return files
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .Select((path, index) => new MiDropHttpFileSource(
                Id: (index + 1).ToString(CultureInfo.InvariantCulture),
                Path: path))
            .ToArray();
    }

    /// <summary><c>clipdata</c> 的 JSON 形态：<c>{"bytes":[...],"subtype":"..."}</c>。</summary>
    public static string SerializeClipData(MiDropClipData clip)
    {
        var bytes = new JsonArray();
        foreach (var value in clip.Bytes)
        {
            bytes.Add(JsonValue.Create(value));
        }

        return new JsonObject
        {
            ["bytes"] = bytes,
            ["subtype"] = clip.Subtype,
        }.ToJsonString();
    }

    /// <summary>解析 <c>clipdata</c> JSON；形态不符时返回 <c>null</c>。</summary>
    public static MiDropClipData? ParseClipData(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root || root["bytes"] is not JsonArray array)
            {
                return null;
            }

            var bytes = new byte[array.Count];
            for (var index = 0; index < array.Count; index++)
            {
                bytes[index] = (byte)array[index]!.GetValue<int>();
            }

            return new MiDropClipData(bytes, root["subtype"]?.GetValue<string>() ?? string.Empty);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}

/// <summary><c>fileinfo</c> 返回的文件项（<c>data.files[]</c>）。</summary>
public sealed record MiDropHttpFileInfo(string Id, string Name, long Size, string Md5);

/// <summary>服务端注册的文件源（本地路径 + 对外展示的文件名）。</summary>
public sealed record MiDropHttpFileSource(string Id, string Path, string? Name = null);

/// <summary>客户端执行 <c>fileverify</c> 的结果。</summary>
public sealed record MiDropVerifyResult(bool Verified, int Code, string Reason);

/// <summary>单文件下载结果。</summary>
public sealed record MiDropDownloadResult(string Id, string Path, long Size, string Md5, bool Verified);

/// <summary><c>clipdata</c> 返回的剪贴板内容（原始字节 + 子类型）。</summary>
public sealed record MiDropClipData(byte[] Bytes, string Subtype = "");

/// <summary>服务端注册的缩略图（按用户 + id 暴露）。</summary>
public sealed record MiDropHttpThumbnail(string Id, string Path, string? ContentType = null);
