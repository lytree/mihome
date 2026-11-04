using System.Text.Json.Nodes;

namespace MiHome.Interconnect.SmartShare;

/// <summary>
/// <c>smartshare.desktop.*</c>（屏幕协同）补全。
/// 参数形状来源：
/// - <c>checkShortcut</c>/<c>get/setTitleState</c>/<c>get/setCanSupportWlan</c>/<c>updateShortcutKey</c>/
///   <c>resetShortcuts</c>/<c>resetClipboardShortcuts</c>：电脑管家 WebView 打包脚本（A 级）；
/// - 其余方法：宿主字符串表（B 级，参数按命名与同族方法推断）。
/// </summary>
public sealed partial class SmartShareGateway
{
    /// <summary>并发会话检查（B 级，无客户端调用点，无参数）。</summary>
    public Task<bool> CheckDesktopConcurrentAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.DesktopCheckConcurrent, null, cancellationToken);

    /// <summary>
    /// 校验妙享桌面快捷键（<c>desktop.checkShortcut</c>）。参数 A 级：
    /// <c>{state, firstKey, secondKey, thirdKey}</c>（<c>state</c> 1 返回上级 / 2 回桌面 / 3 最近任务）。
    /// 返回三态：宿主没有该字段时为 null。
    /// </summary>
    public async Task<bool?> CheckDesktopShortcutAsync(
        int state,
        string firstKey,
        string secondKey,
        string thirdKey = "",
        CancellationToken cancellationToken = default)
    {
        var parameters = BuildShortcutParameters(state, firstKey, secondKey, thirdKey);
        var result = await _backend.InvokeAsync(
            SmartShareMethods.DesktopCheckShortcut,
            parameters,
            cancellationToken).ConfigureAwait(false);

        return ReadOptionalToggle(result, "available", "ok", "valid");
    }

    /// <summary>隐藏任务栏的妙享桌面入口（B 级，无参数）。</summary>
    public Task<bool> CloseDesktopEnterTaskbarAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.DesktopCloseEnterTaskbar, null, cancellationToken);

    /// <summary>是否支持 WLAN 直连（A 级：WebView 读 <c>{support}</c>）。</summary>
    public Task<bool> GetDesktopCanSupportWlanAsync(CancellationToken cancellationToken = default)
        => ReadToggleAsync(SmartShareMethods.DesktopGetCanSupportWlan, ["support"], cancellationToken);

    /// <summary>连接时是否自动关闭窗口（B 级，字段名按 <c>closeWindowForConnecting</c> 推断）。</summary>
    public Task<bool> GetDesktopCloseWindowForConnectingAsync(CancellationToken cancellationToken = default)
        => ReadToggleAsync(
            SmartShareMethods.DesktopGetCloseWindowForConnecting,
            ["closeWindow", "closeWindowForConnecting", "enabled"],
            cancellationToken);

    /// <summary>对端设备型号（B 级，字段 <c>model</c>/<c>peerDeviceModel</c>/<c>modelName</c>）。</summary>
    public async Task<string?> GetDesktopPeerDeviceModelAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.DesktopGetPeerDeviceModel, null, cancellationToken).ConfigureAwait(false);
        return ReadTextOrField(result, "model")
            ?? ReadTextOrField(result, "peerDeviceModel")
            ?? ReadTextOrField(result, "modelName");
    }

    /// <summary>妙享桌面标题栏是否展示（A 级：WebView 读 <c>{show}</c>，UI 侧取反表示「隐藏」）。</summary>
    public Task<bool> GetDesktopTitleStateAsync(CancellationToken cancellationToken = default)
        => ReadToggleAsync(SmartShareMethods.DesktopGetTitleState, ["show", "visible"], cancellationToken);

    /// <summary>桌面协同初始化（B 级，无参数）。</summary>
    public Task<bool> InitDesktopAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.DesktopInit, null, cancellationToken);

    /// <summary>WLAN 直连能力位（B 级，与 <c>getCanSupportWlan</c> 同族）。</summary>
    public Task<bool> IsDesktopSupportWlanAsync(CancellationToken cancellationToken = default)
        => ReadToggleAsync(SmartShareMethods.DesktopIsSupportWlan, ["support", "supported", "isSupport"], cancellationToken);

    /// <summary>恢复跨设备剪贴板默认快捷键（A 级，无参数）。</summary>
    public Task<bool> ResetDesktopClipboardShortcutsAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.DesktopResetClipboardShortcuts, null, cancellationToken);

    /// <summary>恢复妙享桌面默认快捷键（A 级，无参数）。</summary>
    public Task<bool> ResetDesktopShortcutsAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.DesktopResetShortcuts, null, cancellationToken);

    /// <summary>主动关闭开关（B 级，参数按 <c>activelyClose</c> 推断）。</summary>
    public Task<bool> SetDesktopActivelyCloseAsync(bool activelyClose, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.DesktopSetActivelyClose,
            new JsonObject { ["activelyClose"] = activelyClose },
            cancellationToken);

    /// <summary>设置「设备互联设置页」能力位（B 级，参数按 <c>status</c> 推断）。</summary>
    public Task<bool> SetDesktopSupportSettingPageStatusAsync(bool status, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.DesktopSetCanSupportSettingPageStatus,
            new JsonObject { ["status"] = status },
            cancellationToken);

    /// <summary>设置是否支持 WLAN 直连（A 级：WebView 发 <c>{support}</c>）。</summary>
    public Task<bool> SetDesktopCanSupportWlanAsync(bool support, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.DesktopSetCanSupportWlan,
            new JsonObject { ["support"] = support },
            cancellationToken);

    /// <summary>设置连接时自动关闭窗口（B 级）。</summary>
    public Task<bool> SetDesktopCloseWindowForConnectingAsync(bool closeWindow, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.DesktopSetCloseWindowForConnecting,
            new JsonObject { ["closeWindow"] = closeWindow },
            cancellationToken);

    /// <summary>
    /// 打开妙享桌面（<c>desktop.open</c>，A 级）。参数 <c>{deviceId, source}</c>，
    /// <c>deviceId</c> 是设备的 <c>idhash</c>；<c>source</c> 是**整数**发起方标识
    /// （电脑管家 <c>OpenDesktopAsync</c> 默认 1，传字符串会被宿主拒绝为
    /// <c>RPC handler failed</c>）。
    /// </summary>
    public Task<bool> OpenDesktopAsync(
        string deviceId,
        int source = 1,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.DesktopOpen,
            new JsonObject { ["deviceId"] = deviceId, ["source"] = source },
            cancellationToken);
    }

    /// <summary>关闭妙享桌面（<c>desktop.close</c>，A 级：<c>{deviceId}</c>）。</summary>
    public Task<bool> CloseDesktopAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.DesktopClose,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken);
    }

    /// <summary>某台设备当前是否正在屏幕协同（<c>desktop.isDeviceScreenShare</c>，A 级：<c>{deviceId}</c>）。</summary>
    public async Task<bool> IsDesktopScreenShareAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        var result = await _backend.InvokeAsync(
            SmartShareMethods.DesktopIsOpen,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken).ConfigureAwait(false);

        // 宿主实测字段名是 opened（`{"ok":true,"opened":true}`）；
        // 其余别名保留给不同版本。
        return SmartShareJson.ReadToggle(result, "opened", "isDeviceScreenShare", "open", "screenShare", "result");
    }

    /// <summary>设置妙享桌面标题栏是否展示（A 级：WebView 发 <c>{show}</c>）。</summary>
    public Task<bool> SetDesktopTitleStateAsync(bool show, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.DesktopSetTitleState,
            new JsonObject { ["show"] = show },
            cancellationToken);

    /// <summary>显示任务栏的妙享桌面入口（B 级，无参数）。</summary>
    public Task<bool> ShowDesktopEnterTaskbarAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.DesktopShowEnterTaskbar, null, cancellationToken);

    /// <summary>修改妙享桌面快捷键（A 级：WebView 发 <c>{state, firstKey, secondKey}</c>）。</summary>
    public Task<bool> UpdateDesktopShortcutKeyAsync(
        int state,
        string firstKey,
        string secondKey,
        CancellationToken cancellationToken = default)
    {
        var parameters = BuildShortcutParameters(state, firstKey, secondKey, string.Empty);
        return InvokeOkAsync(SmartShareMethods.DesktopUpdateShortcutKey, parameters, cancellationToken);
    }

    private static JsonObject BuildShortcutParameters(int state, string firstKey, string secondKey, string thirdKey)
        => new()
        {
            ["state"] = state,
            ["firstKey"] = firstKey ?? string.Empty,
            ["secondKey"] = secondKey ?? string.Empty,
            ["thirdKey"] = thirdKey ?? string.Empty,
        };
}
