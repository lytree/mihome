namespace MiHome.Interconnect.Client;

/// <summary>
/// 共享桌面状态事件的落状态策略：状态归一化 + 「最近应用」子流程隔离。
/// <para>
/// 原生 <c>sharedDesktopStatus</c> 事件不只携带主状态（<c>opening / active / interrupted / failed / closed</c>），
/// 还会夹杂「最近应用」子流程的 reason：<c>open-recent-app-command-accepted</c>、
/// <c>failed to open recent app</c>。后者在桌面**已经 active 之后**照样会来，
/// 若直接照搬成 failed，界面就会把已经连好的画面判成「打开失败」。
/// </para>
/// </summary>
public static class SharedDesktopStatusPolicy
{
    /// <summary>原生「最近应用打开请求已受理」reason。</summary>
    public const string OpenRecentAppAcceptedReason = "open-recent-app-command-accepted";

    /// <summary>原生「最近应用打不开」reason。</summary>
    public const string OpenRecentAppFailedReason = "failed to open recent app";

    /// <summary>
    /// 把原生状态归一化成界面用的五种：<c>closed / opening / open / interrupted / failed</c>。
    /// <para>
    /// 关键一条：画面真正出图后原生发的是 <c>active</c>（<see cref="SharedDesktopStatus.IsConnected"/> 同样认它），
    /// 必须归一化成 <c>open</c>，否则界面会直接显示英文 <c>active</c>，「返回」键也会一直禁用。
    /// </para>
    /// </summary>
    public static string Normalize(string? status) => status?.ToLowerInvariant() switch
    {
        "open" or "opened" or "active" => "open",
        "opening" or "connecting" => "opening",
        "interrupted" => "interrupted",
        "failed" => "failed",
        "closed" or null or "" => "closed",
        _ => status!.ToLowerInvariant(),
    };

    /// <summary>
    /// 只有状态、没有 reason 的 <c>opening</c>——典型的**状态查询抖动**。
    /// <para>
    /// 实测：画面已 <c>active</c> 后，原生查询偶尔仍回一次 <c>opening（reason=-）</c>
    /// （19:59、20:28 各出现一次）。这种「空 opening」不能把已连上的会话打回「正在连接」，
    /// 否则界面会在画面已经在的时候退回去显示「正在连接…」，最近应用也会被当成「桌面没连上」。
    /// 带 reason 的 opening（如 <c>command-accepted</c>）是真实的重新发起，仍要照常落状态。
    /// </para>
    /// </summary>
    public static bool IsEmptyOpening(string? status, string? reason)
        => Normalize(status) == "opening" && string.IsNullOrWhiteSpace(reason);

    /// <summary>该 reason 是否属于「最近应用」子流程（不能改写共享桌面主状态）。</summary>
    public static bool IsRecentAppReason(string? reason)
        => !string.IsNullOrWhiteSpace(reason)
            && (reason.Contains("recent-app", StringComparison.OrdinalIgnoreCase)
                || reason.Contains("recent app", StringComparison.OrdinalIgnoreCase));
}
