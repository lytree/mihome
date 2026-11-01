using System.Text.Json.Nodes;

namespace MiHome.Interconnect.SmartShare;

/// <summary>
/// <c>smartshare.handoff.*</c>（应用接续）与 <c>smartshare.nfcShare.*</c> 补全。
/// 参数形状来源：宿主字符串表相邻键名（B 级）；<c>isWpsProcessing</c> 的返回字段
/// <c>processing</c>、<c>tryCloseTaskbarApp</c> 的 <c>connected</c>、<c>openWps</c> 的
/// <c>createFrom</c>、<c>sendAdvancedConnectionResult</c> 的 <c>connectionResult</c> 均可在
/// <c>MiSmartShareHost.exe</c> 字符串表里逐字核对。
/// </summary>
public sealed partial class SmartShareGateway
{
    // ---------------------------------------------------------------- handoff（应用接续）

    /// <summary>接续子系统初始化（B 级，无参数）。</summary>
    public Task<bool> InitHandoffAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.HandoffInit, null, cancellationToken);

    /// <summary>取消应用包下载（B 级，无参数）。</summary>
    public Task<bool> CancelHandoffDownloadAppAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.HandoffCancelDownloadApp, null, cancellationToken);

    /// <summary>暂停应用包下载（B 级，无参数）。</summary>
    public Task<bool> PauseHandoffDownloadAppAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.HandoffPauseDownloadApp, null, cancellationToken);

    /// <summary>继续应用包下载（B 级，无参数）。</summary>
    public Task<bool> ResumeHandoffDownloadAppAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.HandoffResumeDownloadApp, null, cancellationToken);

    /// <summary>WPS 是否正在处理接续文档（B 级：返回 <c>{processing}</c>）。</summary>
    public Task<bool> IsHandoffWpsProcessingAsync(CancellationToken cancellationToken = default)
        => ReadToggleAsync(SmartShareMethods.HandoffIsWpsProcessing, ["processing"], cancellationToken);

    /// <summary>
    /// 是否存在应用镜像窗口（B 级）。宿主字符串表里有 <c>accept</c> 的布尔校验，
    /// 因此 <paramref name="accept"/> 非空时才下发该字段。
    /// </summary>
    public async Task<bool?> IsHandoffAppMirrorExistAsync(
        bool? accept = null,
        CancellationToken cancellationToken = default)
    {
        var parameters = accept is null ? null : new JsonObject { ["accept"] = accept.Value };
        var result = await _backend.InvokeAsync(
            SmartShareMethods.HandoffIsAppMirrorExist,
            parameters,
            cancellationToken).ConfigureAwait(false);

        return ReadOptionalToggle(result, "accept", "exist", "exists");
    }

    /// <summary>用 WPS 打开接续文档（B 级：<c>{createFrom}</c>）。</summary>
    public Task<bool> OpenHandoffWpsAsync(string createFrom, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.HandoffOpenWps,
            new JsonObject { ["createFrom"] = createFrom ?? string.Empty },
            cancellationToken);

    /// <summary>打开中继应用（B 级，参数 <c>deviceId</c>）。</summary>
    public Task<bool> OpenHandoffRelayAppAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.HandoffOpenRelayApp,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken);
    }

    /// <summary>回传高级连接结果（B 级：<c>{connectionResult}</c>）。</summary>
    public Task<bool> SendHandoffAdvancedConnectionResultAsync(
        string connectionResult,
        CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.HandoffSendAdvancedConnectionResult,
            new JsonObject { ["connectionResult"] = connectionResult ?? string.Empty },
            cancellationToken);

    /// <summary>任务栏消息（B 级：<c>{lParam}</c>，来自宿主字符串表）。</summary>
    public Task<bool> SendHandoffTaskbarMessageAsync(long lParam, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.HandoffTaskbarMsg,
            new JsonObject { ["lParam"] = lParam },
            cancellationToken);

    /// <summary>尝试关闭任务栏接续应用（B 级：<c>{connected}</c>）。</summary>
    public Task<bool> TryCloseHandoffTaskbarAppAsync(bool connected = true, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.HandoffTryCloseTaskbarApp,
            new JsonObject { ["connected"] = connected },
            cancellationToken);

    // ---------------------------------------------------------------- nfcShare

    /// <summary>NFC 窗口激活状态（B 级：<c>{active}</c>）。</summary>
    public Task<bool> SetNfcActiveWindowAsync(bool active, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.NfcActiveWindow,
            new JsonObject { ["active"] = active },
            cancellationToken);

    /// <summary>触摸监听是否开启（B 级：无参数，返回 <c>{enabled}</c>/<c>{touchMonitorEnabled}</c>）。</summary>
    public Task<bool> GetNfcTouchMonitorEnabledAsync(CancellationToken cancellationToken = default)
        => ReadToggleAsync(
            SmartShareMethods.NfcGetTouchMonitorEnabled,
            ["enabled", "touchMonitorEnabled", "support"],
            cancellationToken);

    /// <summary>忽略一次 NFC 触碰（B 级，无参数）。</summary>
    public Task<bool> IgnoreNfcUsageAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.NfcIgnoreUsage, null, cancellationToken);
}
