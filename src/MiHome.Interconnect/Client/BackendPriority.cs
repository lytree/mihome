namespace MiHome.Interconnect.Client;

/// <summary>互联后端优先级：HyperConnect（HC）是唯一主口径，SmartShare / 电脑管家只在 HC 缺位时补充。</summary>
/// <remarks>
/// 这一层只做纯判定，不碰会话与管道，便于单测锁定「HC 优先、smartshare 补充」的口径：
/// 连接状态、连接页文案、账号态来源都不允许被补充通道的可用性反向覆盖。
/// </remarks>
public static class BackendPriority
{
    /// <summary>连接页判定用的快照（来自两个会话的当前状态）。</summary>
    public sealed record Snapshot(
        bool HyperConnectConnected,
        string? HyperConnectStatus = null,
        string? HyperConnectError = null,
        bool SmartShareReady = false,
        string? SmartShareError = null);

    /// <summary>账号态来源。</summary>
    public enum AccountSource
    {
        /// <summary>两路都拿不到（HC 未连接且补充通道不可用）。</summary>
        None,

        /// <summary>HC <c>interconnect.getAccountStatus</c>（主来源）。</summary>
        HyperConnect,

        /// <summary>电脑管家 <c>getAccountLoginStatus</c>（仅在 HC 缺位时使用）。</summary>
        SmartShare,
    }

    /// <summary>「是否已连接」只认 HC：补充通道是否在线不影响结论。</summary>
    public static bool IsConnected(Snapshot snapshot) => snapshot.HyperConnectConnected;

    /// <summary>
    /// 连接页的状态文案：HC 握手成功一律显示已连接；补充通道只作为附加信息出现，
    /// 不允许把「HC 已连接」写成「未连接」。
    /// </summary>
    public static string DescribeConnection(Snapshot snapshot)
    {
        if (!snapshot.HyperConnectConnected)
        {
            var reason = snapshot.HyperConnectError
                ?? snapshot.HyperConnectStatus
                ?? "未找到 HyperConnect 原生宿主";
            return $"未连接（{reason}）";
        }

        var main = string.IsNullOrWhiteSpace(snapshot.HyperConnectStatus)
            ? "本机原生互联服务（已连接 HyperConnect）"
            : $"本机原生互联服务（{snapshot.HyperConnectStatus}）";

        return snapshot.SmartShareReady
            ? $"{main}；补充通道：小米互传宿主在线"
            : $"{main}；补充通道：{DescribeSmartShare(snapshot.SmartShareError)}";
    }

    /// <summary>
    /// 补充通道的状态描述：随包宿主启动要几十秒，此时 <c>LastError</c> 还是空的，
    /// 不能直接写成「未找到小米电脑管家」（那是没装电脑管家的说法）。
    /// </summary>
    private static string DescribeSmartShare(string? error)
        => string.IsNullOrWhiteSpace(error) ? "小米互传宿主未就绪" : $"小米互传宿主不可用（{error}）";

    /// <summary>
    /// 账号态来源：HC 连上且能读 <c>getAccountStatus</c> 时只认 HC（哪怕返回 <c>loggedIn=false</c>，
    /// 它也只代表账号态，不代表设备列表为空的原因）；只有 HC 不可用 / 方法缺失才回退补充通道。
    /// </summary>
    public static AccountSource PickAccountSource(
        bool hyperConnectConnected,
        bool hyperConnectAccountAvailable,
        bool smartShareReady)
    {
        if (hyperConnectConnected && hyperConnectAccountAvailable)
        {
            return AccountSource.HyperConnect;
        }

        return smartShareReady ? AccountSource.SmartShare : AccountSource.None;
    }
}
