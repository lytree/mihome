namespace MiHome.Interconnect.Hosting;

/// <summary>互联后端：未连接 / 小米互联服务原生宿主（<c>MiPcContinuity.exe</c>）。</summary>
public enum InterconnectBackend
{
    /// <summary>未连接。</summary>
    None,

    /// <summary>小米互联服务（HyperConnect）原生宿主。</summary>
    HyperConnect,
}
