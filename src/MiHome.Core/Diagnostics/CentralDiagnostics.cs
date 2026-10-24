using MiHome.Central;
using MiHome.Channels;

namespace MiHome.Diagnostics;

/// <summary>中枢网关本地通道的自检结果。</summary>
public sealed record CentralDiagnosis
{
    /// <summary>客户端证书与私钥是否齐全。</summary>
    public bool CertificateReady { get; init; }

    /// <summary>证书目录。</summary>
    public string? CertificateDirectory { get; init; }

    /// <summary>证书剩余有效期；证书缺失或已过期时为 <c>null</c>。</summary>
    public TimeSpan? RemainingValidity { get; init; }

    /// <summary>内置 CA 文件是否存在且校验通过。</summary>
    public bool CaReady { get; init; }

    /// <summary>mDNS 发现到的网关服务（含不可用的）。</summary>
    public IReadOnlyList<MipsServiceInfo> Gateways { get; init; } = Array.Empty<MipsServiceInfo>();

    /// <summary>实际连接的网关地址。</summary>
    public string? Endpoint { get; init; }

    /// <summary>是否连上了网关（只有连上才能确认证书被接受）。</summary>
    public bool Connected { get; init; }

    /// <summary>网关下挂设备数。</summary>
    public int DeviceCount { get; init; }

    /// <summary>失败原因。</summary>
    public string? Error { get; init; }

    /// <summary>是否已经可以本地控制。</summary>
    public bool Usable => Connected;

    /// <summary>可读的一句话结论与下一步建议。</summary>
    public string Summary
    {
        get
        {
            if (Connected)
            {
                var devices = DeviceCount > 0 ? $"，{DeviceCount} 台设备" : string.Empty;
                var expiry = RemainingValidity is { } left
                    ? $"，证书剩余 {FormatDays(left)}"
                    : string.Empty;
                return $"可用：{Endpoint}{devices}{expiry}";
            }

            if (!CertificateReady && CertificateDirectory is null)
            {
                // 未真正探测（例如缺少账号 uid），只有错误信息可报
                return string.IsNullOrWhiteSpace(Error) ? "未检查" : Error;
            }

            if (!CertificateReady)
            {
                return "未申请客户端证书，先运行 mihome central cert（需先 login --oauth）";
            }

            if (Gateways.Count == 0)
            {
                return "局域网内未发现中枢网关；请确认网关在线、主机与网关同网段，或用 --host 指定地址";
            }

            if (!Gateways.Any(g => g.IsUsable))
            {
                return "发现网关但不支持本地 MQTT：需要主网关（role=1）且固件开启 MQTT 套件（≥3.3.0_0023）";
            }

            return string.IsNullOrWhiteSpace(Error) ? "未连接" : $"连接失败：{Error}";
        }
    }

    private static string FormatDays(TimeSpan value) =>
        value.TotalDays >= 1 ? $"{value.TotalDays:0} 天" : $"{value.TotalHours:0.#} 小时";
}

/// <summary>
/// 中枢网关本地通道自检：证书 → mDNS 发现 → 实际连接 → 设备列表。
/// </summary>
/// <remarks>
/// 只有真正连上并拉到设备列表，才能证明「网关接受我们的客户端证书」——
/// 这是本项目里唯一无法靠单元测试覆盖的环节（官方用 Ed25519，本库用 P-256）。
/// 因此自检刻意走到建连与拉列表这一步，而不是只看文件是否存在。
/// </remarks>
public static class CentralDiagnostics
{
    /// <summary>执行自检。<paramref name="connect"/> 为 <c>false</c> 时只做本地检查与发现。</summary>
    public static async Task<CentralDiagnosis> CheckAsync(
        CentralMipsOptions options,
        bool connect = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        var store = new MipsCertificateStore(options.CertDirectory, options.Uid, options.CloudServer);
        var certificateReady = store.HasClientCertificate;
        var remaining = store.RemainingValidity();

        var gateways = Array.Empty<MipsServiceInfo>();
        if (string.IsNullOrWhiteSpace(options.Host))
        {
            try
            {
                gateways = (await MipsDiscovery
                        .DiscoverAsync(options.DiscoveryTimeout, cancellationToken)
                        .ConfigureAwait(false))
                    .ToArray();
            }
            catch (Exception ex) when (ex is System.Net.Sockets.SocketException or IOException)
            {
                // 没有多播路由等环境问题：报告为空列表即可，不算致命
            }
        }

        var diagnosis = new CentralDiagnosis
        {
            CertificateReady = certificateReady,
            CertificateDirectory = store.DirectoryPath,
            RemainingValidity = remaining,
            CaReady = MipsCertificateStore.VerifyCaContent(
                File.Exists(store.CaFile) ? File.ReadAllText(store.CaFile) : MipsCertificateStore.CaPem),
            Gateways = gateways,
        };

        if (!connect || !certificateReady)
        {
            return diagnosis;
        }

        await using var channel = new CentralMqttChannel(options, store);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));

            var devices = await channel.RefreshDeviceListAsync(timeout.Token).ConfigureAwait(false);

            return diagnosis with
            {
                Endpoint = channel.Endpoint,
                Connected = true,
                DeviceCount = devices.Count,
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return diagnosis with { Error = "连接超时（30 秒）" };
        }
        catch (MiHomeException ex)
        {
            return diagnosis with { Error = ex.Message };
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException)
        {
            return diagnosis with { Error = ex.Message };
        }
    }
}
