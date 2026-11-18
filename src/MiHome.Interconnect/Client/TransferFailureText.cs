namespace MiHome.Interconnect.Client;

/// <summary>
/// 原生失败原因 → 界面文案。
/// <para>
/// 原生 <c>FileAdapter</c> 只把底层错误归一化成大写下划线串后原样塞进 <c>error</c> / <c>message</c>
/// （实测 <c>LYRA_CHANNEL_RELEASE</c>：midrop <c>task error=402</c>，lyra <c>err_code=52014</c>
/// <c>channel destroy manually</c>）。直接贴到界面上用户既看不懂、也不知道下一步该做什么，
/// 所以统一在这里翻译成一句中文，原始码仍然留在日志里供排障。
/// </para>
/// <para>
/// 另一条判据是<b>字节数</b>：`currentSize == totalSize` 说明内容已经全部发出去了，
/// 失败发生在「等对端确认收完」的收尾阶段。这种失败和「传到一半断线」对用户是完全不同的两件事，
/// 所以文案必须分开。
/// </para>
/// </summary>
public static class TransferFailureText
{
    /// <summary>原生只给 <c>status=failed</c> 不给原因时的兜底文案。</summary>
    public const string Unknown = "原生未说明失败原因";

    /// <summary>已全部发出、只差对端确认。</summary>
    public const string SentAwaitingAck = "文件已全部发出，但对端未确认接收";

    /// <summary>
    /// 把原生的 <paramref name="raw"/> 翻译成一句用户能懂的话。
    /// </summary>
    /// <param name="raw">原生 <c>error</c> / <c>message</c> 原文。</param>
    /// <param name="sentBytes">已发送字节数（<c>currentSize</c>）。</param>
    /// <param name="totalBytes">总字节数（<c>totalSize</c>）。</param>
    public static string Describe(string? raw, long sentBytes = 0, long totalBytes = 0)
    {
        var code = raw?.Trim();
        var finished = totalBytes > 0 && sentBytes >= totalBytes;

        if (string.IsNullOrEmpty(code))
        {
            return finished ? SentAwaitingAck : Unknown;
        }

        var hint = Translate(code);

        if (finished)
        {
            return hint is null
                ? $"{SentAwaitingAck}（{code}）"
                : $"{SentAwaitingAck}（{hint}）";
        }

        // 认不出来的码原样透传：界面上不好看，但比编一句错的解释强，也方便按码搜日志。
        return hint ?? code;
    }

    /// <summary>已知错误码 → 中文；认不出来返回 null。</summary>
    private static string? Translate(string code) => code switch
    {
        "LYRA_CHANNEL_RELEASE" => "传输通道被对端释放，对方可能退出了接收或切到后台",
        // midrop 任务错误码（实测取自 task.status.get 的 statuses[].error）。
        "402" => "传输通道被对端释放，对方可能退出了接收或切到后台",
        "404" => "传输通道没能建立，对方没有响应（确认同一网络、对方已开小米互传）",
        "FILE_TRANSFER_DEVICE_BUSY" => "目标设备正在传输别的任务",
        "Device not found" or "Device not found or unavailable" => "目标设备已不可达",
        "No valid file paths provided" => "没有可发送的有效文件",
        _ when code.StartsWith("LYRA_", StringComparison.Ordinal) => "传输通道异常断开",
        // 只有数字、又没有收录的码：标出来源，别让它看起来像 HTTP 状态码。
        _ when IsNumericCode(code) => $"传输失败（原生错误码 {code}）",
        _ => null,
    };

    private static bool IsNumericCode(string code)
    {
        foreach (var ch in code)
        {
            if (!char.IsAsciiDigit(ch))
            {
                return false;
            }
        }

        return code.Length > 0;
    }
}
