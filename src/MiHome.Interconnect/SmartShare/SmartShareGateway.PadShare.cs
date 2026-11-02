using System.Text.Json.Nodes;

namespace MiHome.Interconnect.SmartShare;

/// <summary>
/// <c>smartshare.padshare.*</c>（扩展屏 / 键鼠协同）补全。
/// 参数形状来源：
/// - <c>coop.get/setPadResolution</c>、<c>coop.get/setAudioSource</c>、<c>coop.get/setDockerStatus</c>、
///   <c>dragdrop.isUsingV10/V20</c>、<c>cancelV10/V20</c>、<c>mouseTrigger.padShareStatus</c>、
///   <c>mouseTrigger.triggerWindowStatus</c> 为 A 级（WebView 脚本 / 反编译客户端）；
/// - <c>coop.deviceChange/displayChange/screenLocked/takeOver</c>、<c>share.deviceChange/takeOver/takeOvS</c>、
///   <c>mouseTrigger.addDevice/lostDevice</c> 为 B 级（仅宿主字符串表，参数按同族方法推断）。
/// </summary>
public sealed partial class SmartShareGateway
{
    /// <summary>通知宿主扩展屏设备变化（B 级，参数 <c>deviceId</c>）。</summary>
    public Task<bool> NotifyPadCoopDeviceChangeAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.PadCoopDeviceChange,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken);
    }

    /// <summary>通知宿主扩展屏显示参数变化（B 级，参数 <c>deviceId</c>）。</summary>
    public Task<bool> NotifyPadCoopDisplayChangeAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.PadCoopDisplayChange,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken);
    }

    /// <summary>
    /// 扩展屏音频是否走电脑输出（A 级：WebView <c>{projectStatus}</c> → <c>{usePcAudio}</c>）。
    /// </summary>
    public async Task<bool> GetPadCoopUsesPcAudioAsync(int projectStatus, CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(
            SmartShareMethods.PadCoopGetAudioSource,
            new JsonObject { ["projectStatus"] = projectStatus },
            cancellationToken).ConfigureAwait(false);

        return SmartShareJson.ReadToggle(result, "usePcAudio");
    }

    /// <summary>设置扩展屏音频输出（A 级：<c>{projectStatus, usePcAudio}</c>）。</summary>
    public Task<bool> SetPadCoopUsesPcAudioAsync(
        int projectStatus,
        bool usePcAudio,
        CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.PadCoopSetAudioSource,
            new JsonObject { ["projectStatus"] = projectStatus, ["usePcAudio"] = usePcAudio },
            cancellationToken);

    /// <summary>
    /// 控制栏（docker）位置（A 级：<c>{projectStatus}</c> → <c>{dockerStatus}</c> 0 隐藏 / 1 左 / 2 右）。
    /// </summary>
    public async Task<PadDockPosition> GetPadCoopDockPositionAsync(
        int projectStatus,
        CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(
            SmartShareMethods.PadCoopGetDockerStatus,
            new JsonObject { ["projectStatus"] = projectStatus },
            cancellationToken).ConfigureAwait(false);

        var status = SmartShareJson.ReadInt(result, (int)PadDockPosition.Conceal, "dockerStatus", "status");
        return Enum.IsDefined(typeof(PadDockPosition), status)
            ? (PadDockPosition)status
            : PadDockPosition.Conceal;
    }

    /// <summary>设置控制栏位置（A 级：<c>{projectStatus, dockerStatus}</c>）。</summary>
    public Task<bool> SetPadCoopDockPositionAsync(
        int projectStatus,
        PadDockPosition position,
        CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.PadCoopSetDockerStatus,
            new JsonObject { ["projectStatus"] = projectStatus, ["dockerStatus"] = (int)position },
            cancellationToken);

    /// <summary>
    /// 扩展屏比例是否跟随电脑（A 级：无参数 → <c>{followPc}</c>；
    /// WebView 里 <c>followPc</c> 为真时用 <c>pc_screen_ratio</c>）。
    /// </summary>
    public Task<bool> IsPadResolutionFollowingPcAsync(CancellationToken cancellationToken = default)
        => ReadToggleAsync(SmartShareMethods.PadCoopGetPadResolution, ["followPc"], cancellationToken);

    /// <summary>设置扩展屏比例策略（A 级：<c>{followPc}</c>）。</summary>
    public Task<bool> SetPadResolutionFollowPcAsync(bool followPc, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.PadCoopSetPadResolution,
            new JsonObject { ["followPc"] = followPc },
            cancellationToken);

    /// <summary>通知扩展屏锁屏状态（B 级，参数 <c>locked</c>）。</summary>
    public Task<bool> NotifyPadCoopScreenLockedAsync(bool locked, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.PadCoopScreenLocked,
            new JsonObject { ["locked"] = locked },
            cancellationToken);

    /// <summary>接管扩展屏（B 级，参数 <c>deviceId</c>）。</summary>
    public Task<bool> TakeOverPadCoopAsync(string deviceId, CancellationToken cancellationToken = default)
        => InvokePadShareDeviceAsync(SmartShareMethods.PadCoopTakeOver, deviceId, cancellationToken);

    /// <summary>
    /// 拖拽协议 V1.0 是否在用（A 级：无参数 → <c>{using}</c>，反编译 <c>PadDragDropProtocol</c>）。
    /// </summary>
    public Task<bool> IsPadDragDropUsingV10Async(CancellationToken cancellationToken = default)
        => ReadPadDragDropUsingAsync(SmartShareMethods.PadDragDropIsUsingV10, cancellationToken);

    /// <summary>拖拽协议 V2.0 是否在用（A 级）。</summary>
    public Task<bool> IsPadDragDropUsingV20Async(CancellationToken cancellationToken = default)
        => ReadPadDragDropUsingAsync(SmartShareMethods.PadDragDropIsUsingV20, cancellationToken);

    /// <summary>取消 V1.0 拖拽（A 级，无参数）。</summary>
    public Task<bool> CancelPadDragDropV10Async(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.PadDragDropCancelV10, null, cancellationToken);

    /// <summary>取消 V2.0 拖拽（A 级，无参数）。</summary>
    public Task<bool> CancelPadDragDropV20Async(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.PadDragDropCancelV20, null, cancellationToken);

    /// <summary>注册鼠标触发设备（B 级，参数 <c>deviceId</c>）。</summary>
    public Task<bool> AddPadMouseTriggerDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
        => InvokePadShareDeviceAsync(SmartShareMethods.PadMouseTriggerAddDevice, deviceId, cancellationToken);

    /// <summary>注销鼠标触发设备（B 级，参数 <c>deviceId</c>）。</summary>
    public Task<bool> RemovePadMouseTriggerDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
        => InvokePadShareDeviceAsync(SmartShareMethods.PadMouseTriggerLostDevice, deviceId, cancellationToken);

    /// <summary>鼠标触发提示窗显隐（A 级：<c>{show}</c>）。</summary>
    public Task<bool> SetPadMouseTriggerWindowStatusAsync(bool show, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.PadMouseTriggerTriggerWindowStatus,
            new JsonObject { ["show"] = show },
            cancellationToken);

    /// <summary>鼠标触发协同状态（A 级：<c>{on}</c>）。</summary>
    public Task<bool> SetPadMouseTriggerPadShareStatusAsync(bool on, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.PadMouseTriggerPadShareStatus,
            new JsonObject { ["on"] = on },
            cancellationToken);

    /// <summary>键鼠共享开关（<c>padshare.mouseTrigger.setSettings</c>，A 级：<c>{on}</c>）。</summary>
    public Task<bool> SetPadShareMouseTriggerSettingsAsync(bool on, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.PadShareMouseTriggerSetSettings,
            new JsonObject { ["on"] = on },
            cancellationToken);

    /// <summary>读取键鼠共享开关（<c>padshare.mouseTrigger.getSettings</c>，B 级）。</summary>
    public async Task<bool?> GetPadShareMouseTriggerSettingsAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(
            SmartShareMethods.PadShareMouseTriggerGetSettings,
            null,
            cancellationToken).ConfigureAwait(false);

        return ReadOptionalToggle(result, "on", "enabled", "settings");
    }

    /// <summary>通知平板侧设备变化（B 级，参数 <c>deviceId</c>）。</summary>
    public Task<bool> NotifyPadShareDeviceChangeAsync(string deviceId, CancellationToken cancellationToken = default)
        => InvokePadShareDeviceAsync(SmartShareMethods.PadShareDeviceChange, deviceId, cancellationToken);

    /// <summary>扩展现有协同的接管（B 级，参数 <c>deviceId</c>）。</summary>
    public Task<bool> TakeOverPadShareAsync(string deviceId, CancellationToken cancellationToken = default)
        => InvokePadShareDeviceAsync(SmartShareMethods.PadShareTakeOver, deviceId, cancellationToken);

    /// <summary>
    /// 上游字面量为 <c>takeOvS</c> 的接管方法（B 级）。保留原拼写以便对端匹配，
    /// 新代码应优先使用 <see cref="TakeOverPadShareAsync"/>。
    /// </summary>
    public Task<bool> TakeOverPadShareLegacyAsync(string deviceId, CancellationToken cancellationToken = default)
        => InvokePadShareDeviceAsync(SmartShareMethods.PadShareTakeOverLegacy, deviceId, cancellationToken);

    // ---------------------------------------------------------------- 内部

    private Task<bool> InvokePadShareDeviceAsync(string method, string deviceId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(method, new JsonObject { ["deviceId"] = deviceId }, cancellationToken);
    }

    private async Task<bool> ReadPadDragDropUsingAsync(string method, CancellationToken cancellationToken)
    {
        var result = await _backend.InvokeAsync(method, null, cancellationToken).ConfigureAwait(false);
        return SmartShareJson.ReadToggle(result, "using");
    }
}
