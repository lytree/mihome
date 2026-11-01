using System.Reflection;
using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.SmartShare;
using MiHome.Interconnect.SmartShare.Mock;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// §5.2 缺口补全（2026-11-02）：108 个 <c>smartshare.*</c> 方法的常量登记、参数形状与返回解析。
/// 「明确不做」的 update / system / onetrack（11 条）与两条上游粘连串不在本组。
/// </summary>
public class SmartShareMissingMethodsTests
{
    /// <summary>缺口清单里属于「互联」的 108 个方法（逐个对 `_re/.../pcmanager-smartshare-methods-clean.txt`）。</summary>
    private static readonly string[] ExpectedMethods =
    [
        "smartshare.appManager.openAppInNewWindow",
        "smartshare.audioShare.init",
        "smartshare.callback.list",
        "smartshare.cameraCooperation.deviceChange",
        "smartshare.cameraCooperation.init",
        "smartshare.common.mainTabChange",
        "smartshare.common.windowVisibilityChange",
        "smartshare.debug.emitTestEvent",
        "smartshare.debug.log",
        "smartshare.desktop.checkConcurrent",
        "smartshare.desktop.checkShortcut",
        "smartshare.desktop.closeEnterTaskbar",
        "smartshare.desktop.getCanSupportWlan",
        "smartshare.desktop.getCloseWindowForConnecting",
        "smartshare.desktop.getPeerDeviceModel",
        "smartshare.desktop.getTitleState",
        "smartshare.desktop.init",
        "smartshare.desktop.isSupportWlan",
        "smartshare.desktop.resetClipboardShortcuts",
        "smartshare.desktop.resetShortcuts",
        "smartshare.desktop.setActivelyClose",
        "smartshare.desktop.setCanSupportsettingPageStatus",
        "smartshare.desktop.setCanSupportWlan",
        "smartshare.desktop.setCloseWindowForConnecting",
        "smartshare.desktop.setTitleState",
        "smartshare.desktop.showEnterTaskbar",
        "smartshare.desktop.updateShortcutKey",
        "smartshare.deviceInfo.openActiveApp",
        "smartshare.deviceRing.clearDeviceRingingCapability",
        "smartshare.deviceRing.deviceRingInitFinished",
        "smartshare.distributedFile.distFile.toastResponse",
        "smartshare.distributedFile.miTrust.cancelAuthentication",
        "smartshare.distributedFile.miTrust.startAccessAuthentication",
        "smartshare.distributedFile.server.enable",
        "smartshare.distributedFile.server.init",
        "smartshare.earphone.devices.clearAllPods",
        "smartshare.earphone.devices.connectAutoFlow",
        "smartshare.earphone.devices.disableMiPods",
        "smartshare.earphone.devices.disconnectRemote",
        "smartshare.earphone.devices.enableMiPods",
        "smartshare.earphone.devices.enableTws",
        "smartshare.earphone.devices.getCurAnim",
        "smartshare.earphone.devices.getTwsSwitch",
        "smartshare.earphone.devices.isShowTip2TwsOn",
        "smartshare.earphone.devices.reconnect",
        "smartshare.featureSettings.getEarphoneQuickConnectEntryVisibility",
        "smartshare.featureSettings.getGlobal",
        "smartshare.featureSettings.getSetting",
        "smartshare.featureSettings.setGlobal",
        "smartshare.handoff.cancelDownloadApp",
        "smartshare.handoff.init",
        "smartshare.handoff.isAppMirrorExist",
        "smartshare.handoff.isWpsProcessing",
        "smartshare.handoff.openRelayApp",
        "smartshare.handoff.openWps",
        "smartshare.handoff.pauseDownloadApp",
        "smartshare.handoff.resumeDownloadApp",
        "smartshare.handoff.sendAdvancedConnectionResult",
        "smartshare.handoff.taskbarMsg",
        "smartshare.handoff.tryCloseTaskbarApp",
        "smartshare.hwRadio.getState",
        "smartshare.lifecycle.init",
        "smartshare.lifecycle.initLog",
        "smartshare.lifecycle.uninit",
        "smartshare.lowPowerNotification.disconnectChannel",
        "smartshare.lowPowerNotification.powerSavingMode",
        "smartshare.miAccount.getLoginStatus",
        "smartshare.miAccount.login",
        "smartshare.miAccount.logout",
        "smartshare.miAccount.openWebsite",
        "smartshare.netcollab.getPendingConnect",
        "smartshare.netcollab.init",
        "smartshare.netcollab.setLastNetCollabTime",
        "smartshare.netcollab.setManualNetDisconnTime",
        "smartshare.nfcShare.activeWindow",
        "smartshare.nfcShare.getTouchMonitorEnabled",
        "smartshare.nfcShare.ignoreUsage",
        "smartshare.padshare.coop.deviceChange",
        "smartshare.padshare.coop.displayChange",
        "smartshare.padshare.coop.getAudioSource",
        "smartshare.padshare.coop.getDockerStatus",
        "smartshare.padshare.coop.getPadResolution",
        "smartshare.padshare.coop.screenLocked",
        "smartshare.padshare.coop.setAudioSource",
        "smartshare.padshare.coop.setDockerStatus",
        "smartshare.padshare.coop.setPadResolution",
        "smartshare.padshare.coop.takeOver",
        "smartshare.padshare.dragdrop.cancelV10",
        "smartshare.padshare.dragdrop.cancelV20",
        "smartshare.padshare.dragdrop.isUsingV10",
        "smartshare.padshare.dragdrop.isUsingV20",
        "smartshare.padshare.mouseTrigger.addDevice",
        "smartshare.padshare.mouseTrigger.lostDevice",
        "smartshare.padshare.mouseTrigger.padShareStatus",
        "smartshare.padshare.mouseTrigger.triggerWindowStatus",
        "smartshare.padshare.share.deviceChange",
        "smartshare.padshare.share.takeOver",
        "smartshare.padshare.share.takeOvS",
        "smartshare.serviceChecker.ignoreRepairService",
        "smartshare.shareSearch.checkShortcut",
        "smartshare.shareSearch.getShortcutKey",
        "smartshare.shareSearch.updateShortcutKey",
        "smartshare.telephoneCooperation.release",
        "smartshare.telephoneCooperation.ring",
        "smartshare.telephoneCooperation.transfer",
        "smartshare.trayControl.init",
        "smartshare.trayControl.uninit",
        "smartshare.trayControl.updateTheme",
    ];

    private static async Task<(MockSmartShareHost Host, SmartShareBackend Backend, SmartShareGateway Gateway)> CreateAsync(
        Func<string, JsonNode?, JsonNode?>? handler = null)
    {
        var host = new MockSmartShareHost { Handler = handler };
        var backend = new SmartShareBackend(new SmartShareBackendOptions
        {
            Client = new SmartShareClientOptions { TransportFactory = host.CreateTransportFactory() },
            EnableCallbacks = false,
            ConnectTimeoutMs = 3_000,
        });

        await backend.StartAsync();
        return (host, backend, new SmartShareGateway(backend));
    }

    private static void AssertKeys(JsonNode? payload, params string[] keys)
    {
        var obj = Assert.IsType<JsonObject>(payload);
        foreach (var key in keys)
        {
            Assert.True(obj.ContainsKey(key), $"缺少参数键 {key}");
        }
    }

    /// <summary>无参方法在协议层会被规范成空对象 <c>{}</c>，而不是 null。</summary>
    private static void AssertEmptyParams(JsonNode? payload)
    {
        var obj = Assert.IsType<JsonObject>(payload);
        Assert.Empty(obj);
    }

    [Fact]
    public void GapMethods_AllHaveConstants()
    {
        var constants = typeof(SmartShareMethods)
            .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);

        var missing = ExpectedMethods.Where(name => !constants.Contains(name)).ToArray();

        Assert.Empty(missing);
        Assert.Equal(ExpectedMethods.Length, ExpectedMethods.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(108, ExpectedMethods.Length);
    }

    [Fact]
    public async Task Desktop_MethodsUseWebViewParameterShapes()
    {
        var captured = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            captured[method] = parameters?.DeepClone();
            return method switch
            {
                SmartShareMethods.DesktopCheckShortcut => new JsonObject { ["available"] = true },
                SmartShareMethods.DesktopGetCanSupportWlan => new JsonObject { ["support"] = true },
                SmartShareMethods.DesktopGetTitleState => new JsonObject { ["show"] = true },
                _ => new JsonObject { ["ok"] = true },
            };
        });
        await using var scope = backend;

        Assert.True(await gateway.GetDesktopCanSupportWlanAsync());
        Assert.True(await gateway.GetDesktopTitleStateAsync());
        Assert.True(await gateway.SetDesktopTitleStateAsync(false));
        Assert.True(await gateway.SetDesktopCanSupportWlanAsync(true));
        Assert.True(await gateway.UpdateDesktopShortcutKeyAsync(1, "Alt", "B"));
        Assert.True((await gateway.CheckDesktopShortcutAsync(1, "Alt", "B")) == true);
        Assert.True(await gateway.ResetDesktopShortcutsAsync());
        Assert.True(await gateway.ResetDesktopClipboardShortcutsAsync());

        AssertKeys(captured[SmartShareMethods.DesktopSetTitleState], "show");
        Assert.False(captured[SmartShareMethods.DesktopSetTitleState]!["show"]!.GetValue<bool>());
        AssertKeys(captured[SmartShareMethods.DesktopSetCanSupportWlan], "support");
        AssertKeys(captured[SmartShareMethods.DesktopUpdateShortcutKey], "state", "firstKey", "secondKey");
        AssertKeys(captured[SmartShareMethods.DesktopCheckShortcut], "state", "firstKey", "secondKey", "thirdKey");
        AssertEmptyParams(captured[SmartShareMethods.DesktopGetCanSupportWlan]);
        AssertEmptyParams(captured[SmartShareMethods.DesktopResetShortcuts]);
    }

    [Fact]
    public async Task PadShare_MethodsKeepCoopState()
    {
        var captured = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            captured[method] = parameters?.DeepClone();
            return null;
        });
        await using var scope = backend;

        Assert.True(await gateway.SetPadCoopUsesPcAudioAsync(2, false));
        Assert.False(await gateway.GetPadCoopUsesPcAudioAsync(2));
        Assert.True(await gateway.SetPadCoopDockPositionAsync(2, PadDockPosition.Right));
        Assert.Equal(PadDockPosition.Right, await gateway.GetPadCoopDockPositionAsync(2));
        Assert.True(await gateway.SetPadResolutionFollowPcAsync(true));
        Assert.True(await gateway.IsPadResolutionFollowingPcAsync());
        Assert.False(await gateway.IsPadDragDropUsingV10Async());
        Assert.True(await gateway.CancelPadDragDropV20Async());
        Assert.True(await gateway.SetPadMouseTriggerWindowStatusAsync(true));
        Assert.True(await gateway.SetPadMouseTriggerPadShareStatusAsync(false));
        Assert.True(await gateway.TakeOverPadCoopAsync("mock-pad-1"));

        AssertKeys(captured[SmartShareMethods.PadCoopSetAudioSource], "projectStatus", "usePcAudio");
        AssertKeys(captured[SmartShareMethods.PadCoopGetAudioSource], "projectStatus");
        AssertKeys(captured[SmartShareMethods.PadCoopSetDockerStatus], "projectStatus", "dockerStatus");
        AssertKeys(captured[SmartShareMethods.PadCoopSetPadResolution], "followPc");
        AssertKeys(captured[SmartShareMethods.PadMouseTriggerTriggerWindowStatus], "show");
        AssertKeys(captured[SmartShareMethods.PadMouseTriggerPadShareStatus], "on");
        AssertEmptyParams(captured[SmartShareMethods.PadDragDropIsUsingV10]);
        AssertEmptyParams(captured[SmartShareMethods.PadDragDropCancelV20]);
    }

    [Fact]
    public async Task Handoff_MethodsUseHostStringKeys()
    {
        var captured = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            captured[method] = parameters?.DeepClone();
            return method switch
            {
                SmartShareMethods.HandoffIsWpsProcessing => new JsonObject { ["processing"] = true },
                SmartShareMethods.HandoffIsAppMirrorExist => new JsonObject { ["accept"] = true },
                _ => new JsonObject { ["ok"] = true },
            };
        });
        await using var scope = backend;

        Assert.True(await gateway.IsHandoffWpsProcessingAsync());
        Assert.True((await gateway.IsHandoffAppMirrorExistAsync(true)) == true);
        Assert.True(await gateway.OpenHandoffWpsAsync("explorer"));
        Assert.True(await gateway.SendHandoffTaskbarMessageAsync(42));
        Assert.True(await gateway.TryCloseHandoffTaskbarAppAsync(false));
        Assert.True(await gateway.SendHandoffAdvancedConnectionResultAsync("accepted"));

        AssertKeys(captured[SmartShareMethods.HandoffOpenWps], "createFrom");
        AssertKeys(captured[SmartShareMethods.HandoffTaskbarMsg], "lParam");
        AssertKeys(captured[SmartShareMethods.HandoffTryCloseTaskbarApp], "connected");
        AssertKeys(captured[SmartShareMethods.HandoffSendAdvancedConnectionResult], "connectionResult");
        AssertKeys(captured[SmartShareMethods.HandoffIsAppMirrorExist], "accept");
    }

    [Fact]
    public async Task Telephone_MethodsMatchDecompiledShapes()
    {
        var captured = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            captured[method] = parameters?.DeepClone();
            return new JsonObject { ["ok"] = true };
        });
        await using var scope = backend;

        Assert.True(await gateway.RingTelephoneAsync("device-1", "13800000000", "Mock 手机"));
        Assert.True(await gateway.TransferTelephoneAsync("device-1", "13800000000", "Mock 手机", 1000, 2000));
        Assert.True(await gateway.ReleaseTelephoneAsync("device-1", "13800000000", 3));

        AssertKeys(captured[SmartShareMethods.TelephoneRing], "deviceId", "address", "deviceName");
        AssertKeys(
            captured[SmartShareMethods.TelephoneTransfer],
            "deviceId",
            "address",
            "deviceName",
            "connectTimeMillis",
            "connectDurationMillis");
        AssertKeys(captured[SmartShareMethods.TelephoneRelease], "deviceId", "address", "releaseType");
    }

    [Fact]
    public async Task Earphone_MethodsReturnExpectedShapes()
    {
        var captured = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            captured[method] = parameters?.DeepClone();
            return method switch
            {
                SmartShareMethods.EarphoneGetSupport => new JsonObject
                {
                    ["podType"] = 2,
                    ["pairedFlow"] = true,
                    ["unpairedFlow"] = false,
                    ["showBattery"] = true,
                    ["enableAnti"] = true,
                    ["enableTransparent"] = true,
                    ["wearType"] = 1,
                },
                _ => null,
            };
        });
        await using var scope = backend;

        Assert.True(await gateway.GetEarphoneTwsSwitchAsync());
        Assert.Equal("idle", await gateway.GetEarphoneCurrentAnimationAsync());
        Assert.True(await gateway.IsEarphoneTwsTipVisibleAsync());
        Assert.True(await gateway.EnableEarphoneTwsAsync(false));
        Assert.True(await gateway.EnableEarphoneMiPodsAsync(true));
        Assert.True(await gateway.DisableEarphoneMiPodsAsync(true));
        Assert.True(await gateway.ClearAllEarphonePodsAsync());

        var support = await gateway.GetEarphoneSupportAsync(12);
        Assert.Equal(2, support.PodType);
        Assert.True(support.PairedFlow);
        Assert.False(support.UnpairedFlow);
        Assert.True(support.ShowBattery);
        Assert.Equal(1, support.WearType);

        AssertKeys(captured[SmartShareMethods.EarphoneEnableTws], "enable");
        AssertKeys(captured[SmartShareMethods.EarphoneEnableMiPods], "enable");
        AssertKeys(captured[SmartShareMethods.EarphoneDisableMiPods], "powerSameMode");
        AssertKeys(captured[SmartShareMethods.EarphoneGetSupport], "localId");
    }

    [Fact]
    public async Task FeatureSettings_MethodsMatchWebViewAndHost()
    {
        var captured = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            captured[method] = parameters?.DeepClone();
            return method switch
            {
                SmartShareMethods.FeatureSettingsGetGlobal => new JsonObject { ["globalEnabled"] = false },
                SmartShareMethods.FeatureSettingsGetEarphoneQuickConnectEntryVisibility
                    => new JsonObject { ["visible"] = false },
                SmartShareMethods.FeatureSettingsGetSetting => new JsonObject { ["key"] = "powerSavingMode", ["value"] = 1 },
                _ => new JsonObject { ["ok"] = true },
            };
        });
        await using var scope = backend;

        Assert.False(await gateway.GetGlobalFeatureEnabledAsync());
        Assert.False(await gateway.GetEarphoneQuickConnectEntryVisibilityAsync());
        Assert.NotNull(await gateway.GetFeatureSettingValueAsync("powerSavingMode"));
        Assert.True(await gateway.SetGlobalFeatureEnabledAsync(true));

        AssertKeys(captured[SmartShareMethods.FeatureSettingsSetGlobal], "enabled");
        AssertKeys(captured[SmartShareMethods.FeatureSettingsGetSetting], "key");
        AssertEmptyParams(captured[SmartShareMethods.FeatureSettingsGetGlobal]);
    }

    [Fact]
    public async Task PlatformMisc_MethodsUseExpectedKeys()
    {
        var captured = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            captured[method] = parameters?.DeepClone();
            return method switch
            {
                SmartShareMethods.MiAccountGetLoginStatus => new JsonObject { ["loggedIn"] = true },
                SmartShareMethods.HwRadioGetState => new JsonObject { ["state"] = true },
                SmartShareMethods.ShareSearchGetShortcutKey => new JsonObject
                {
                    ["firstKey"] = "Alt",
                    ["secondKey"] = "S",
                },
                SmartShareMethods.NetCollabGetPendingConnect => new JsonObject { ["pending"] = true },
                _ => new JsonObject { ["ok"] = true },
            };
        });
        await using var scope = backend;

        Assert.True((await gateway.GetAccountLoginStatusAsync()) == true);
        Assert.True(await gateway.GetRadioStateAsync(HwRadioType.Wifi));
        Assert.True(await gateway.NotifyWindowVisibilityAsync(true));
        Assert.True(await gateway.NotifyMainTabChangeAsync(2));
        Assert.True(await gateway.InitLifecycleAsync("--pipe test"));
        Assert.True(await gateway.InitLifecycleLogAsync());
        Assert.True(await gateway.UninitLifecycleAsync());
        Assert.True(await gateway.OpenAppInNewWindowAsync("com.miui.notes", 300));
        Assert.Equal("Alt+S", await gateway.GetShareSearchShortcutAsync());
        Assert.True(await gateway.UpdateShareSearchShortcutAsync("Alt", "S"));
        Assert.NotNull(await gateway.GetPendingNetCollabConnectAsync(7));
        Assert.True(await gateway.SetLastNetCollabTimeAsync(123456789));
        Assert.True(await gateway.SetManualNetDisconnectTimeAsync(987654321));

        AssertKeys(captured[SmartShareMethods.CommonWindowVisibilityChange], "visible");
        AssertKeys(captured[SmartShareMethods.CommonMainTabChange], "tabType");
        AssertKeys(captured[SmartShareMethods.LifecycleInit], "cmdline");
        AssertKeys(captured[SmartShareMethods.AppManagerOpenAppInNewWindow], "appId", "openWindowDelayMillis");
        AssertKeys(captured[SmartShareMethods.HwRadioGetState], "type");
        AssertKeys(captured[SmartShareMethods.ShareSearchUpdateShortcutKey], "firstKey", "secondKey", "thirdKey");
        AssertKeys(captured[SmartShareMethods.NetCollabGetPendingConnect], "requestId");
        AssertKeys(captured[SmartShareMethods.NetCollabSetLastNetCollabTime], "time");
        AssertKeys(captured[SmartShareMethods.NetCollabSetManualNetDisconnTime], "time");
        AssertEmptyParams(captured[SmartShareMethods.LifecycleUninit]);
    }

    [Fact]
    public async Task DistributedFileAndNfc_UseInferredKeys()
    {
        var captured = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            captured[method] = parameters?.DeepClone();
            return method switch
            {
                SmartShareMethods.NfcGetTouchMonitorEnabled => new JsonObject { ["enabled"] = false },
                _ => new JsonObject { ["ok"] = true },
            };
        });
        await using var scope = backend;

        Assert.True(await gateway.InitDistributedFileServerAsync());
        Assert.True(await gateway.EnableDistributedFileServerAsync(true));
        Assert.True(await gateway.StartDistributedFileAccessAuthenticationAsync("device-1"));
        Assert.True(await gateway.CancelDistributedFileAccessAuthenticationAsync());
        Assert.True(await gateway.RespondDistributedFileToastAsync("request-1", true));

        Assert.False(await gateway.GetNfcTouchMonitorEnabledAsync());
        Assert.True(await gateway.SetNfcActiveWindowAsync(true));
        Assert.True(await gateway.IgnoreNfcUsageAsync());

        AssertKeys(captured[SmartShareMethods.DistributedFileServerEnable], "enabled");
        AssertKeys(captured[SmartShareMethods.DistributedFileStartAccessAuthentication], "deviceId");
        AssertKeys(captured[SmartShareMethods.DistributedFileToastResponse], "requestId", "accept");
        AssertEmptyParams(captured[SmartShareMethods.DistributedFileServerInit]);
        AssertEmptyParams(captured[SmartShareMethods.DistributedFileCancelAuthentication]);
        AssertKeys(captured[SmartShareMethods.NfcActiveWindow], "active");
        AssertEmptyParams(captured[SmartShareMethods.NfcIgnoreUsage]);
    }
}
