namespace MiHome.Interconnect.Client;

/// <summary>
/// 「这条传输是不是对方发来、等本端确认的接收请求」的唯一判定。
/// <para>
/// **为什么需要它**：XPM 的发送任务同样会经过 <c>state 0/1/2</c>（映射成 <c>waiting</c>）——
/// 那是「等对端接手」阶段，不是「等本端确认」。只看 <c>status == waiting</c> 就弹接收确认，
/// 发送方自己会收到一条「xxx 请求发送 N 个文件」，点接受时又因为这条任务没有接收参数
/// （<c>nounce</c> / <c>channel</c>）而失败，把这次发送直接弄成 failed，
/// 界面上看起来就是「文件传给了自己」。
/// </para>
/// <para>
/// 方向由后端给出：XPM <c>task.status.get</c> 的 <c>type</c>（0 = 发送 / 1 = 接收）与事件里的
/// <c>type</c> 同义，翻译层已写成 <see cref="TransferProgress.Direction"/>。
/// 没有方向的条目按 <c>send</c> 处理（<see cref="FileTransferCodec"/> 解码时就是这个默认值），
/// 宁可少弹一次确认，也不要把本端自己的发送当成对端请求。
/// </para>
/// </summary>
public static class TransferIncomingPolicy
{
    /// <summary>该进度是否代表「对方发来、等本端确认」的传输。</summary>
    public static bool IsIncomingWaiting(TransferProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        return IsIncomingWaiting(progress.Direction, progress.Status);
    }

    /// <summary>
    /// 方向 + 状态版判定：方向必须是 <c>receive</c>，状态必须是 <c>waiting</c> / <c>pending</c>。
    /// </summary>
    public static bool IsIncomingWaiting(string? direction, string? status)
        => string.Equals(direction?.Trim(), "receive", StringComparison.OrdinalIgnoreCase)
            && status?.Trim().ToLowerInvariant() is "waiting" or "pending";
}
