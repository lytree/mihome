using MiHome.Interconnect;

namespace MiHome.Interconnect.Client;

/// <summary>
/// 跨设备剪贴板开关的判定（HC 侧只负责「控制 + 观测」，内容同步由原生
/// <c>MiSmartShareDLL.dll</c> / <c>dist_clipboard.dll</c> 完成）。
/// <para>
/// 这里集中放纯逻辑，桌面端的开关链路与测试都走同一份判定，避免 UI 与协议层各写一套。
/// </para>
/// </summary>
public sealed record ClipboardSyncContext
{
    public bool IsConnected { get; init; }

    public bool HasTargetDevice { get; init; }

    public bool TargetExists { get; init; }

    public bool TargetOnline { get; init; }

    public bool SupportsClipboard { get; init; }

    public string? TargetName { get; init; }
}

/// <summary>开关被拦下的原因（<see cref="None"/> 表示可以下发）。</summary>
public enum ClipboardSyncBlock
{
    None,
    Disconnected,
    NoTargetDevice,
    TargetUnavailable,
    TargetOffline,
    CapabilityUnsupported,
}

public sealed record ClipboardSyncCheck(ClipboardSyncBlock Block, string Message)
{
    public bool Allowed => Block == ClipboardSyncBlock.None;
}

/// <summary>写回后的回读结论：<see cref="Effective"/> 只认原生回读值，不认请求值。</summary>
public sealed record ClipboardSyncConfirmation(bool Effective, string Message);

public static class ClipboardSyncPolicy
{
    /// <summary>原生 <c>setFeatureSetting{key,value}</c> 的键名（实测 MiPcContinuity 2.0.3.566）。</summary>
    public const string SettingKey = "crossDeviceClipboardEnabled";

    /// <summary>
    /// 开关下发前的校验（顺序固定：断连 → 没有设备 → 设备不可用 → 离线 → 能力位）。
    /// 只在「开启」时调用；关闭不需要能力位校验，否则设备离线后就永远关不掉。
    /// </summary>
    public static ClipboardSyncCheck Evaluate(ClipboardSyncContext context)
    {
        if (!context.IsConnected)
        {
            return new ClipboardSyncCheck(
                ClipboardSyncBlock.Disconnected,
                "HyperConnect 原生宿主未连接，无法确认跨设备剪贴板状态");
        }

        if (!context.HasTargetDevice)
        {
            return new ClipboardSyncCheck(
                ClipboardSyncBlock.NoTargetDevice,
                "没有互联赛道的目标设备，跨设备剪贴板不能生效");
        }

        var name = Describe(context.TargetName);

        if (!context.TargetExists)
        {
            return new ClipboardSyncCheck(
                ClipboardSyncBlock.TargetUnavailable,
                $"{name}不可用（不在当前设备列表）");
        }

        if (!context.TargetOnline)
        {
            return new ClipboardSyncCheck(
                ClipboardSyncBlock.TargetOffline,
                $"{name}当前离线，跨设备剪贴板不能生效");
        }

        if (!context.SupportsClipboard)
        {
            return new ClipboardSyncCheck(
                ClipboardSyncBlock.CapabilityUnsupported,
                $"{name}不支持跨设备剪贴板（能力位 clipboard 缺失）");
        }

        return new ClipboardSyncCheck(ClipboardSyncBlock.None, "可以下发开关");
    }

    /// <summary>
    /// 写回后的回读确认：以原生 <c>getFeatureSettings</c> 的值为准。
    /// 请求开启但回读为关闭（或回读缺失）时，状态**不**置为开启。
    /// </summary>
    public static ClipboardSyncConfirmation Confirm(bool requested, bool? readBack)
    {
        if (readBack is null)
        {
            return new ClipboardSyncConfirmation(false, "原生未回读 crossDeviceClipboardEnabled，状态保持未开启");
        }

        if (readBack.Value == requested)
        {
            return new ClipboardSyncConfirmation(
                requested,
                requested ? "已开启跨设备剪贴板，原生回读一致" : "已关闭跨设备剪贴板");
        }

        return readBack.Value
            ? new ClipboardSyncConfirmation(true, "关闭未生效：原生回读仍为开启")
            : new ClipboardSyncConfirmation(false, "开启未生效：原生回读为关闭，状态不置为开启");
    }

    /// <summary>把写入异常转成可读原因（-32601 / 超时 / 断连 / 其它 RPC 错误）。</summary>
    public static string DescribeFailure(Exception exception)
    {
        if (exception is InterconnectException interconnect)
        {
            return interconnect.Code switch
            {
                InterconnectErrors.MethodNotFound => "原生宿主未实现 setFeatureSetting（-32601）",
                InterconnectErrors.NativeRpcTimeout => "写入超时：原生宿主未在限定时间内应答",
                InterconnectErrors.NativeRpcDisconnected => "与原生宿主的连接已断开",
                _ => $"原生宿主调用失败（{interconnect.Code}）：{interconnect.Message}",
            };
        }

        return exception switch
        {
            TimeoutException => "写入超时：原生宿主未在限定时间内应答",
            IOException => "与原生宿主的连接已断开",
            _ => exception.Message,
        };
    }

    private static string Describe(string? targetName)
        => string.IsNullOrWhiteSpace(targetName) ? "目标设备" : $"「{targetName}」";
}
