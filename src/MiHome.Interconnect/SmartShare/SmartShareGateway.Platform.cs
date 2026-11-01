using System.Text.Json.Nodes;

namespace MiHome.Interconnect.SmartShare;

/// <summary>
/// 平台侧小域补全：账号、特性开关、低电量、网络协同、无线状态、生命周期、托盘、调试、相机等。
/// 证据：
/// - <c>common.*</c>、<c>lifecycle.init/uninit</c>、<c>hwRadio.getState</c>、
///   <c>lowPowerNotification.*</c>、<c>featureSettings.getGlobal</c>、<c>earphone.devices.getTwsSwitch</c>、
///   <c>appManager.openAppInNewWindow</c> 的键名来自反编译客户端或宿主字符串表（A 级）；
/// - 其余为 B 级（只有宿主方法名，参数按命名与同族方法推断）。
/// </summary>
public sealed partial class SmartShareGateway
{
    // ---------------------------------------------------------------- common / lifecycle

    /// <summary>窗口可见性上报（A 级：<c>{visible}</c>）。</summary>
    public Task<bool> NotifyWindowVisibilityAsync(bool visible, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.CommonWindowVisibilityChange,
            new JsonObject { ["visible"] = visible },
            cancellationToken);

    /// <summary>主界面页签切换上报（A 级：<c>{tabType}</c>）。</summary>
    public Task<bool> NotifyMainTabChangeAsync(int tabType, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.CommonMainTabChange,
            new JsonObject { ["tabType"] = tabType },
            cancellationToken);

    /// <summary>互联生命周期初始化（B 级：<c>{cmdline}</c>，宿主日志里会打印该字段）。</summary>
    public Task<bool> InitLifecycleAsync(string? cmdline = null, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.LifecycleInit,
            new JsonObject { ["cmdline"] = cmdline ?? string.Empty },
            cancellationToken);

    /// <summary>生命周期日志初始化（B 级，无参数）。</summary>
    public Task<bool> InitLifecycleLogAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.LifecycleInitLog, null, cancellationToken);

    /// <summary>互联生命周期反初始化（A 级，无参数）。</summary>
    public Task<bool> UninitLifecycleAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.LifecycleUninit, null, cancellationToken);

    // ---------------------------------------------------------------- trayControl

    /// <summary>托盘控制初始化（B 级，无参数）。</summary>
    public Task<bool> InitTrayControlAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.TrayControlInit, null, cancellationToken);

    /// <summary>托盘控制反初始化（B 级，无参数）。</summary>
    public Task<bool> UninitTrayControlAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.TrayControlUninit, null, cancellationToken);

    /// <summary>更新托盘主题（B 级：<c>{theme}</c>）。</summary>
    public Task<bool> UpdateTrayThemeAsync(string theme, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.TrayControlUpdateTheme,
            new JsonObject { ["theme"] = theme ?? string.Empty },
            cancellationToken);

    // ---------------------------------------------------------------- debug / callback

    /// <summary>向宿主流式日志（B 级：<c>{message}</c>）。</summary>
    public Task<bool> LogAsync(string message, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.DebugLog,
            new JsonObject { ["message"] = message ?? string.Empty },
            cancellationToken);

    /// <summary>触发一次宿主测试事件（B 级，参数可自定义）。</summary>
    public Task<bool> EmitTestEventAsync(JsonObject? parameters = null, CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.DebugEmitTestEvent, parameters, cancellationToken);

    /// <summary>列出已注册的回调客户端（B 级：无参数，返回 <c>{clients}</c>）。</summary>
    public Task<JsonNode?> ListCallbacksAsync(CancellationToken cancellationToken = default)
        => _backend.InvokeAsync(SmartShareMethods.CallbackList, null, cancellationToken);

    // ---------------------------------------------------------------- hwRadio

    /// <summary>查询蓝牙 / Wi-Fi 开关状态（A 级：<c>{type}</c>，返回 <c>{state}</c>）。</summary>
    public async Task<bool> GetRadioStateAsync(HwRadioType type, CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(
            SmartShareMethods.HwRadioGetState,
            new JsonObject { ["type"] = (int)type },
            cancellationToken).ConfigureAwait(false);

        return SmartShareJson.ReadToggle(result, "state");
    }

    // ---------------------------------------------------------------- appManager / deviceInfo

    /// <summary>在新窗口打开应用（B 级：<c>{appId, openWindowDelayMillis}</c>）。</summary>
    public Task<bool> OpenAppInNewWindowAsync(
        string appId,
        int openWindowDelayMillis = 0,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        return InvokeOkAsync(
            SmartShareMethods.AppManagerOpenAppInNewWindow,
            new JsonObject
            {
                ["appId"] = appId,
                ["openWindowDelayMillis"] = Math.Max(0, openWindowDelayMillis),
            },
            cancellationToken);
    }

    /// <summary>在设备上打开当前活跃应用（B 级：<c>{deviceId}</c>）。</summary>
    public Task<bool> OpenActiveAppAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.DeviceInfoOpenActiveApp,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken);
    }

    /// <summary>忽略一次服务修复提示（B 级，无参数）。</summary>
    public Task<bool> IgnoreRepairServiceAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.ServiceCheckerIgnoreRepairService, null, cancellationToken);

    /// <summary>音频分享子系统初始化（B 级，无参数）。</summary>
    public Task<bool> InitAudioShareAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.AudioShareInit, null, cancellationToken);

    // ---------------------------------------------------------------- lowPowerNotification

    /// <summary>
    /// 手机侧省电模式联动（A 级：参数 <c>{activate}</c>，字段来自
    /// <c>LowPowerNotificationProtocol.CreatePowerSavingModeParameters</c>）。
    /// </summary>
    public Task<bool> SetLowPowerPowerSavingModeAsync(bool activate, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.LowPowerPowerSavingMode,
            new JsonObject { ["activate"] = activate },
            cancellationToken);

    /// <summary>断开低电量通知通道（A 级，空参数 <c>{}</c>）。</summary>
    public Task<bool> DisconnectLowPowerChannelAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.LowPowerDisconnectChannel, null, cancellationToken);

    // ---------------------------------------------------------------- netcollab

    /// <summary>网络协同初始化（B 级，无参数）。</summary>
    public Task<bool> InitNetCollabAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.NetCollabInit, null, cancellationToken);

    /// <summary>查询待确认的协同连接（B 级：<c>{requestId}</c>，返回原始载荷）。</summary>
    public Task<JsonNode?> GetPendingNetCollabConnectAsync(
        int requestId,
        CancellationToken cancellationToken = default)
    {
        if (requestId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(requestId));
        }

        return _backend.InvokeAsync(
            SmartShareMethods.NetCollabGetPendingConnect,
            new JsonObject { ["requestId"] = requestId },
            cancellationToken);
    }

    /// <summary>记录最近一次协同时间（B 级：<c>{time}</c>）。</summary>
    public Task<bool> SetLastNetCollabTimeAsync(long time, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.NetCollabSetLastNetCollabTime,
            new JsonObject { ["time"] = time },
            cancellationToken);

    /// <summary>记录手动断网时间（B 级：<c>{time}</c>）。</summary>
    public Task<bool> SetManualNetDisconnectTimeAsync(long time, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.NetCollabSetManualNetDisconnTime,
            new JsonObject { ["time"] = time },
            cancellationToken);

    // ---------------------------------------------------------------- miAccount

    /// <summary>PC 侧账号登录状态（B 级：<c>{loggedIn}</c>/<c>{isLogin}</c>）。</summary>
    public async Task<bool?> GetAccountLoginStatusAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.MiAccountGetLoginStatus, null, cancellationToken).ConfigureAwait(false);
        return ReadOptionalToggle(result, "loggedIn", "isLogin", "loginStatus", "login");
    }

    /// <summary>打开 PC 账号登录（B 级，无参数）。</summary>
    public Task<bool> LoginAccountAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.MiAccountLogin, null, cancellationToken);

    /// <summary>退出 PC 账号（B 级，无参数）。</summary>
    public Task<bool> LogoutAccountAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.MiAccountLogout, null, cancellationToken);

    /// <summary>打开账号网页（B 级：可选 <c>{url}</c>）。</summary>
    public Task<bool> OpenAccountWebsiteAsync(string? url = null, CancellationToken cancellationToken = default)
    {
        var parameters = string.IsNullOrWhiteSpace(url)
            ? null
            : new JsonObject { ["url"] = url };

        return InvokeOkAsync(SmartShareMethods.MiAccountOpenWebsite, parameters, cancellationToken);
    }

    // ---------------------------------------------------------------- cameraCooperation / deviceRing

    /// <summary>分布式相机初始化（B 级，无参数）。</summary>
    public Task<bool> InitCameraCooperationAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.CameraInit, null, cancellationToken);

    /// <summary>通知相机设备变化（B 级，无参数）。</summary>
    public Task<bool> NotifyCameraDeviceChangeAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.CameraDeviceChange, null, cancellationToken);

    /// <summary>清除响铃能力位（B 级，无参数）。</summary>
    public Task<bool> ClearDeviceRingingCapabilityAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.DeviceRingClearCapability, null, cancellationToken);

    /// <summary>响铃初始化完成上报（B 级，无参数）。</summary>
    public Task<bool> NotifyDeviceRingInitFinishedAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.DeviceRingInitFinished, null, cancellationToken);

    // ---------------------------------------------------------------- featureSettings

    /// <summary>设备互联总开关（A 级：返回 <c>{globalEnabled}</c>）。</summary>
    public Task<bool> GetGlobalFeatureEnabledAsync(CancellationToken cancellationToken = default)
        => ReadToggleAsync(SmartShareMethods.FeatureSettingsGetGlobal, ["globalEnabled"], cancellationToken);

    /// <summary>设置设备互联总开关（A 级：<c>{enabled}</c>）。</summary>
    public Task<bool> SetGlobalFeatureEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.FeatureSettingsSetGlobal,
            new JsonObject { ["enabled"] = enabled },
            cancellationToken);

    /// <summary>读取单项设置（B 级：<c>{key}</c>，返回原始载荷）。</summary>
    public Task<JsonNode?> GetFeatureSettingValueAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _backend.InvokeAsync(
            SmartShareMethods.FeatureSettingsGetSetting,
            new JsonObject { ["key"] = key },
            cancellationToken);
    }

    /// <summary>耳机快捷连接入口是否可见（B 级：返回 <c>{visible}</c>）。</summary>
    public Task<bool> GetEarphoneQuickConnectEntryVisibilityAsync(CancellationToken cancellationToken = default)
        => ReadToggleAsync(SmartShareMethods.FeatureSettingsGetEarphoneQuickConnectEntryVisibility, ["visible"], cancellationToken);

    // ---------------------------------------------------------------- shareSearch

    /// <summary>扫码添加初始化（B 级，无参数）。</summary>
    public Task<bool> InitShareSearchAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.ShareSearchInit, null, cancellationToken);

    /// <summary>读取扫码快捷键（B 级：返回 <c>{firstKey, secondKey}</c>，拼成 <c>A+B</c>）。</summary>
    public async Task<string?> GetShareSearchShortcutAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.ShareSearchGetShortcutKey, null, cancellationToken).ConfigureAwait(false);
        var first = ReadTextOrField(result, "firstKey");
        var second = ReadTextOrField(result, "secondKey");
        return string.IsNullOrWhiteSpace(first) && string.IsNullOrWhiteSpace(second)
            ? null
            : $"{first}+{second}".Trim('+');
    }

    /// <summary>修改扫码快捷键（B 级：<c>{firstKey, secondKey, thirdKey}</c>）。</summary>
    public Task<bool> UpdateShareSearchShortcutAsync(
        string firstKey,
        string secondKey,
        string thirdKey = "",
        CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.ShareSearchUpdateShortcutKey,
            BuildShortcutParameters(0, firstKey, secondKey, thirdKey),
            cancellationToken);

    /// <summary>校验扫码快捷键（B 级：<c>{firstKey, secondKey, thirdKey}</c> → 三态）。</summary>
    public async Task<bool?> CheckShareSearchShortcutAsync(
        string firstKey,
        string secondKey,
        string thirdKey = "",
        CancellationToken cancellationToken = default)
    {
        var parameters = BuildShortcutParameters(0, firstKey, secondKey, thirdKey);
        var result = await _backend.InvokeAsync(
            SmartShareMethods.ShareSearchCheckShortcut,
            parameters,
            cancellationToken).ConfigureAwait(false);

        return ReadOptionalToggle(result, "available", "ok", "valid");
    }
}
