using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Xpm;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// XPM 后端（小米电脑管家 <c>MiSmartShareHost</c>）的载荷映射。
/// <para>
/// 用例里的 JSON 全部取自 2026-11-16 在 6.0.0.39 上的真实返回 / 反编译出的字段形状，
/// 用来钉住字段形状：映射一旦写错，上层 <see cref="InterconnectDevice"/> /
/// <see cref="FileTransferStatus"/> 会静默变空。
/// </para>
/// </summary>
public sealed class XpmPayloadMapperTests
{
    private const string DeviceCenterPayload = """
        {"devices":[{"deviceId":"D367017C","deviceType":2,"displayedFeatures":{"batteryLevel":false,"hotspot":false,"mirror":false,"padMirror":true,"padShare":true,"ringDevice":true},"foundByLyra":true,"idhash":"D367017C","miDropAvailable":true,"modelCode":"","name":"lytree的Xiaomi Pad 9 Pro Max","sameAccount":true,"source":"connection"}],"devicesAreCached":true}
        """;

    private const string TaskStatusPayload = """
        {"statuses":[{"deviceId":3546743164,"event":"taskSucceeded","state":12,"task":{"channel":159,"deviceId":3546743164,"deviceName":"我的Xiaomi Pad 9 Pro Max","deviceType":2,"fileCount":1,"filePath":"","files":[],"filesTotalSize":140732842542240,"nounce":33776,"taskId":43421,"taskType":0,"thumbnailPath":""},"taskId":43421,"type":0}]}
        """;

    private const string TaskProgressPayload = """
        {"progresses":[{"deviceId":3546743164,"taskId":43421,"currentProgress":120,"totalProgress":240,"remainedSeconds":2}]}
        """;

    /// <summary>
    /// 2026-11-17 23:32:05 实测的失败快照（发送 <c>qbank-0.0.62.apk</c> 到平板）：
    /// 通道创建 12 秒后被 lyra 判 <c>kcp trans timeout</c>，midrop 落 <c>error=404</c>、<c>state=6</c>，
    /// 一个字节都没发出去。
    /// </summary>
    private const string FailedStatusPayload = """
        {"statuses":[{"deviceId":3546743164,"error":404,"event":"taskFailed","receive":false,"state":6,"task":{"channel":143,"deviceId":3546743164,"deviceName":"我的Xiaomi Pad 9 Pro Max","deviceType":2,"fileCount":1,"filePath":"C:\\Users\\hiyan\\Downloads\\qbank-0.0.62.apk","files":[],"filesTotalSize":1623103127840,"nounce":62240,"taskId":26144,"taskType":0,"thumbnailPath":""},"taskId":26144,"type":0}]}
        """;

    private const string ReceiveStatusPayload = """
        {"statuses":[{"deviceId":3546743164,"event":"","state":2,"task":{"channel":159,"deviceId":3546743164,"fileCount":2,"nounce":33776,"taskId":500,"taskType":1},"taskId":500,"type":1}]}
        """;

    /// <summary><c>midrop.getCachedDeviceList</c>：uint 设备号 + idhash 的对应关系。</summary>
    private const string CachedDeviceListPayload = """
        {"devices":[{"address":0,"busyWithMe":false,"canUseWlan":true,"deviceId":"D367017C","id":3546743164,"idhash":"D367017C"}]}
        """;

    [Fact]
    public void MapDevices_KeepsNativeHexIdAndCapabilities()
    {
        var devices = XpmInterconnectCaller.MapDevices(JsonNode.Parse(DeviceCenterPayload));

        var device = Assert.Single(devices);
        Assert.Equal("D367017C", device!["id"]!.GetValue<string>());
        Assert.Equal("lytree的Xiaomi Pad 9 Pro Max", device["name"]!.GetValue<string>());
        Assert.True(device["online"]!.GetValue<bool>());
        Assert.True(device["sameAccount"]!.GetValue<bool>());

        var capabilities = Assert.IsType<JsonObject>(device["capabilities"]);
        Assert.True(capabilities["fileTransfer"]!.GetValue<bool>());
        Assert.True(capabilities["sharedDesktop"]!.GetValue<bool>());
        Assert.True(capabilities["ring"]!.GetValue<bool>());
        // 剪贴板是账号级开关（relayBox.clipboardSync），同账号在线设备可用。
        Assert.True(capabilities["clipboard"]!.GetValue<bool>());
    }

    [Fact]
    public void MapDevices_DecodesIntoInterconnectDevice()
    {
        var devices = InterconnectDevice.ListFromJson(
            new JsonObject { ["devices"] = XpmInterconnectCaller.MapDevices(JsonNode.Parse(DeviceCenterPayload)) });

        var device = Assert.Single(devices);
        Assert.Equal("D367017C", device.Id);
        Assert.True(device.IsOnline);
        Assert.True(device.Capabilities.FileTransfer);
        Assert.True(device.Capabilities.Clipboard);
    }

    [Fact]
    public void MapDevices_CarriesBatteryWhenListProvidesIt()
    {
        const string payload = """
            {"devices":[{"deviceId":"D367017C","deviceType":2,"idhash":"D367017C","modelCode":"","name":"手机","sameAccount":true,"source":"connection","batteryLevel":86,"powerStatus":1}]}
            """;

        var devices = InterconnectDevice.ListFromJson(
            new JsonObject { ["devices"] = XpmInterconnectCaller.MapDevices(JsonNode.Parse(payload)) });

        var device = Assert.Single(devices);
        Assert.Equal(86, device.BatteryLevel);
        Assert.True(device.Charging);
    }

    [Fact]
    public void MapDevices_TreatsOutOfRangeBatteryAsUnknown()
    {
        const string payload = """
            {"devices":[{"deviceId":"D367017C","deviceType":2,"idhash":"D367017C","name":"手机","batteryLevel":-1,"powerStatus":0}]}
            """;

        var devices = InterconnectDevice.ListFromJson(
            new JsonObject { ["devices"] = XpmInterconnectCaller.MapDevices(JsonNode.Parse(payload)) });

        var device = Assert.Single(devices);
        Assert.Null(device.BatteryLevel);
        Assert.False(device.Charging);
    }

    [Fact]
    public void MapFileTransferStatus_DecodesIntoFileTransferStatus()
    {
        var mapped = XpmInterconnectCaller.MapFileTransferStatus(JsonNode.Parse(TaskStatusPayload));

        var status = FileTransferCodec.DecodeStatus(mapped);
        Assert.NotNull(status);
        var item = Assert.Single(status!.Transfers);
        Assert.Equal("43421", item.OperationId);
        Assert.Equal("D367017C", item.DeviceId);
        Assert.Equal("send", item.Direction);
        Assert.Equal("succeeded", item.Status);
    }

    [Fact]
    public void MapFileTransferStatus_DoesNotTrustGarbageTotalSize()
    {
        var mapped = XpmInterconnectCaller.MapFileTransferStatus(JsonNode.Parse(TaskStatusPayload));
        var transfer = Assert.Single(Assert.IsType<JsonArray>(mapped["transfers"]));

        // 实测过 filesTotalSize=140732842542240 这种未初始化值，映射里必须丢弃。
        Assert.Null(transfer!["totalSize"]);
    }

    [Fact]
    public void MapFileTransferStatus_MergesProgressIntoSize()
    {
        var mapped = XpmInterconnectCaller.MapFileTransferStatus(
            JsonNode.Parse(TaskStatusPayload),
            JsonNode.Parse(TaskProgressPayload));
        var transfer = Assert.Single(Assert.IsType<JsonArray>(mapped["transfers"]));

        Assert.Equal(120, transfer!["currentSize"]!.GetValue<long>());
        Assert.Equal(240, transfer["totalSize"]!.GetValue<long>());
        Assert.Equal(0.5, transfer["progress"]!.GetValue<double>());
    }

    [Fact]
    public void MapFileTransferStatus_CarriesNativeErrorCodeForFailedTask()
    {
        var mapped = XpmInterconnectCaller.MapFileTransferStatus(JsonNode.Parse(FailedStatusPayload));

        var status = FileTransferCodec.DecodeStatus(mapped);
        var item = Assert.Single(status!.Transfers);
        Assert.Equal("failed", item.Status);
        // 原生确实给了 error=404，映射不能把它丢掉，否则界面只能显示「原生未说明失败原因」。
        Assert.Equal("404", item.Message);
        Assert.Contains("传输通道", TransferFailureText.Describe(item.Message, 0, item.TotalSize ?? 0));
    }

    [Fact]
    public void MapFileTransferStatus_SuccessTaskHasNoErrorCode()
    {
        var mapped = XpmInterconnectCaller.MapFileTransferStatus(JsonNode.Parse(TaskStatusPayload));
        var transfer = Assert.Single(Assert.IsType<JsonArray>(mapped["transfers"]));

        Assert.Null(transfer!["error"]);
    }

    [Fact]
    public void MapFileTransferStatus_ReceiveTaskUsesWaitStateAndDirection()
    {
        var mapped = XpmInterconnectCaller.MapFileTransferStatus(JsonNode.Parse(ReceiveStatusPayload));
        var transfer = Assert.Single(Assert.IsType<JsonArray>(mapped["transfers"]));

        Assert.Equal("receive", transfer!["direction"]!.GetValue<string>());
        Assert.Equal("waiting", transfer["status"]!.GetValue<string>());
        Assert.Equal(2, transfer["fileCount"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(null, "running")]
    [InlineData("taskSucceeded", "succeeded")]
    [InlineData("taskFailed", "failed")]
    [InlineData("taskCanceled", "canceled")]
    [InlineData("taskArrived", "waiting")]
    public void MapStatus_TranslatesXpmEventNames(string? eventName, string expected)
        => Assert.Equal(expected, XpmInterconnectCaller.MapStatus(eventName));

    [Theory]
    [InlineData(0, "waiting")]
    [InlineData(2, "waiting")]
    [InlineData(3, "connecting")]
    [InlineData(5, "running")]
    [InlineData(6, "failed")]
    [InlineData(8, "canceled")]
    [InlineData(11, "canceled")]
    [InlineData(12, "succeeded")]
    public void MapTaskState_TranslatesMiDropTaskState(int state, string expected)
        => Assert.Equal(expected, XpmInterconnectCaller.MapTaskState(state));

    [Fact]
    public void UInt32ToHex_MatchesDesktopDeviceId()
    {
        Assert.Equal("D367017C", XpmInterconnectCaller.UInt32ToHex(JsonValue.Create(3546743164L)));
    }

    [Fact]
    public void RememberTask_FeedsPendingReceiveParameters()
    {
        var caller = new XpmInterconnectCaller(new XpmSmartShareClient("unused.exe"));
        caller.RememberTask(JsonNode.Parse(
            """{"taskId":500,"deviceId":3546743164,"fileCount":3,"nounce":33776,"channel":159,"taskType":1}"""));

        var pending = caller.TryGetPending("500");
        Assert.NotNull(pending);
        Assert.Equal(500, pending!.TaskId);
        Assert.Equal("3546743164", pending.DeviceId);
        Assert.Equal(3, pending.FileCount);
        Assert.Equal(33776, pending.Nounce);
        Assert.Equal(159, pending.Channel);
        Assert.Equal("receive", caller.DirectionOf("500"));
    }

    [Fact]
    public void RememberTask_AssumesReceiveWhenTaskTypeMissing()
    {
        var caller = new XpmInterconnectCaller(new XpmSmartShareClient("unused.exe"));
        caller.RememberTask(
            JsonNode.Parse("""{"taskId":600,"deviceId":"3546743164","fileCount":1,"nounce":7,"channel":9}"""),
            assumeReceive: true);

        Assert.NotNull(caller.TryGetPending("600"));
        Assert.Equal("receive", caller.DirectionOf("600"));
    }

    [Fact]
    public void ParseHostUpdate_ReadsVersionAndDropsEmptyChangeLogs()
    {
        var parsed = XpmCallbackServer.ParseHostUpdate(
            JsonNode.Parse("""{"canSkip":false,"changeLogs":"","version":"6.0.0.39"}"""));

        Assert.NotNull(parsed);
        Assert.Equal("6.0.0.39", parsed!.Value.Version);
        Assert.Null(parsed.Value.ChangeLogs);
    }

    [Fact]
    public void ParseHostUpdate_WithoutVersion_ReturnsNull()
    {
        Assert.Null(XpmCallbackServer.ParseHostUpdate(JsonNode.Parse("""{"canSkip":false}""")));
        Assert.Null(XpmCallbackServer.ParseHostUpdate(null));
    }

    [Fact]
    public void TranslateEvent_TaskArrived_EmitsHcArrival()
    {
        var translated = XpmCallbackServer.TranslateEvent(
            "smartshare.midrop.event.taskArrived",
            JsonNode.Parse(
                """{"task":{"taskId":500,"deviceId":3546743164,"fileCount":3,"nounce":1,"channel":2,"taskType":1,"files":[{"fileName":"a.jpg"}]},"device":{"deviceId":3546743164}}"""));

        Assert.NotNull(translated);
        Assert.Equal(InterconnectEvents.TransferArrived, translated!.Value.Topic);
        var payload = translated.Value.Payload!;
        Assert.Equal("500", payload["operationId"]!.GetValue<string>());
        Assert.Equal("D367017C", payload["deviceId"]!.GetValue<string>());
        Assert.Equal(3, payload["fileCount"]!.GetValue<int>());
        Assert.Equal("a.jpg", payload["fileName"]!.GetValue<string>());
    }

    [Fact]
    public void TranslateEvent_TaskArrived_OutgoingTask_EmitsProgressNotArrival()
    {
        // 宿主对本端自己发起的任务也发 taskArrived：不能弹成对端请求（界面会显示「发给自己」）。
        var translated = XpmCallbackServer.TranslateEvent(
            "smartshare.midrop.event.taskArrived",
            JsonNode.Parse(
                """{"task":{"taskId":500,"deviceId":3546743164,"fileCount":3,"taskType":0}}"""),
            _ => "send");

        Assert.NotNull(translated);
        Assert.Equal(InterconnectEvents.TransferProgress, translated!.Value.Topic);
        var payload = translated.Value.Payload!;
        Assert.Equal("send", payload["direction"]!.GetValue<string>());
        Assert.Equal("running", payload["status"]!.GetValue<string>());
    }

    [Fact]
    public void TranslateEvent_UpdateProgress_UsesTrackedDirection()
    {
        var translated = XpmCallbackServer.TranslateEvent(
            "smartshare.midrop.event.updateProgress",
            JsonNode.Parse(
                """{"taskId":500,"deviceId":3546743164,"currentProgress":120,"totalProgress":240,"remainedSeconds":1}"""),
            _ => "receive");

        Assert.NotNull(translated);
        Assert.Equal(InterconnectEvents.TransferProgress, translated!.Value.Topic);
        var payload = translated.Value.Payload!;
        Assert.Equal("receive", payload["direction"]!.GetValue<string>());
        Assert.Equal("running", payload["status"]!.GetValue<string>());
        Assert.Equal(0.5, payload["progress"]!.GetValue<double>());
    }

    [Fact]
    public void TranslateEvent_DesktopOpened_EmitsOpenStatus()
    {
        var translated = XpmCallbackServer.TranslateEvent(
            "smartshare.desktop.event.deviceScreenShareOpened",
            JsonNode.Parse("""{"deviceId":"D367017C","state":1}"""));

        Assert.NotNull(translated);
        Assert.Equal(InterconnectEvents.SharedDesktopStatus, translated!.Value.Topic);
        Assert.Equal("open", translated.Value.Payload!["status"]!.GetValue<string>());
    }

    [Fact]
    public void TranslateEvent_DeviceRingStatus_EmitsRingStatus()
    {
        var translated = XpmCallbackServer.TranslateEvent(
            "smartshare.deviceRing.event.updateDeviceRingStatus",
            JsonNode.Parse("""{"deviceId":"D367017C","status":3}"""));

        Assert.NotNull(translated);
        Assert.Equal(InterconnectEvents.RingStatusChanged, translated!.Value.Topic);
        Assert.Equal("D367017C", translated.Value.Payload!["deviceId"]!.GetValue<string>());
        Assert.Equal("ringing", translated.Value.Payload!["status"]!.GetValue<string>());
    }

    [Fact]
    public void TranslateEvent_PhoneBatteryLevel_EmitsBatteryChanged()
    {
        var translated = XpmCallbackServer.TranslateEvent(
            "smartshare.deviceInfo.event.phoneBatteryLevelResult",
            JsonNode.Parse("""{"idhash":"D367017C","batteryLevel":86,"powerStatus":1}"""));

        Assert.NotNull(translated);
        Assert.Equal(InterconnectEvents.DeviceBatteryChanged, translated!.Value.Topic);
        Assert.Equal("D367017C", translated.Value.Payload!["deviceId"]!.GetValue<string>());
        Assert.Equal(86, translated.Value.Payload!["batteryLevel"]!.GetValue<int>());
        Assert.True(translated.Value.Payload!["charging"]!.GetValue<bool>());
    }

    [Fact]
    public void TranslateEvent_UnknownEvent_ReturnsNull()
    {
        Assert.Null(XpmCallbackServer.TranslateEvent(
            "smartshare.connection.event.deviceAdded",
            JsonNode.Parse("""{"deviceId":"D367017C"}""")));
    }

    [Fact]
    public void SupportedMethods_ClaimsOnlyHostImplementedFeatures()
    {
        Assert.Contains(InterconnectMethods.ListDevices, XpmInterconnectCaller.SupportedMethods);
        Assert.Contains(InterconnectMethods.SendFileTransfer, XpmInterconnectCaller.SupportedMethods);
        Assert.Contains(InterconnectMethods.RespondToTransfer, XpmInterconnectCaller.SupportedMethods);
        Assert.Contains(InterconnectMethods.CancelReceiveTransfer, XpmInterconnectCaller.SupportedMethods);
        Assert.Contains(InterconnectMethods.SwitchDevice, XpmInterconnectCaller.SupportedMethods);
        Assert.Contains(InterconnectMethods.RingDevice, XpmInterconnectCaller.SupportedMethods);
        Assert.Contains(InterconnectMethods.StopRing, XpmInterconnectCaller.SupportedMethods);
        Assert.Contains(InterconnectMethods.GetDeviceBatteryLevel, XpmInterconnectCaller.SupportedMethods);
        Assert.Contains(InterconnectMethods.OpenFileTransferFolder, XpmInterconnectCaller.SupportedMethods);
        Assert.Contains(InterconnectMethods.ResetSharedDesktopShortcuts, XpmInterconnectCaller.SupportedMethods);
        // 宿主没有扫码添加 / 移除设备 / 返回键。
        Assert.DoesNotContain(InterconnectMethods.RequestAddDeviceQr, XpmInterconnectCaller.SupportedMethods);
        Assert.DoesNotContain(InterconnectMethods.RemoveDevice, XpmInterconnectCaller.SupportedMethods);
        Assert.DoesNotContain(InterconnectMethods.SendNavigationCommand, XpmInterconnectCaller.SupportedMethods);
    }

    [Fact]
    public async Task RingDevice_PreservesNativeIdCase()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.deviceRing.startRingingDevice", """{"accepted":true}""");
        var caller = new XpmInterconnectCaller(fake);

        var result = await caller.CallAsync(
            InterconnectMethods.RingDevice,
            new JsonObject { ["deviceId"] = "D367017C" },
            null,
            CancellationToken.None);

        Assert.True(NativeReceipt.FromJson(result).Accepted);
        var call = Assert.Single(fake.Calls, c => c.Method == "smartshare.deviceRing.startRingingDevice");
        Assert.Equal("D367017C", call.Parameters!["deviceId"]!.GetValue<string>());
    }

    [Fact]
    public async Task StopRing_PreservesNativeIdCase()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.deviceRing.stopRingingDevice", """{"accepted":true}""");
        var caller = new XpmInterconnectCaller(fake);

        await caller.CallAsync(
            InterconnectMethods.StopRing,
            new JsonObject { ["deviceId"] = "D367017C" },
            null,
            CancellationToken.None);

        var call = Assert.Single(fake.Calls, c => c.Method == "smartshare.deviceRing.stopRingingDevice");
        Assert.Equal("D367017C", call.Parameters!["deviceId"]!.GetValue<string>());
    }

    [Fact]
    public async Task GetDeviceBatteryLevel_PassesThroughBatteryAndCharging()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.deviceInfo.getDeviceBatteryLevel", """{"batteryLevel":86,"powerStatus":1}""");
        var caller = new XpmInterconnectCaller(fake);

        var result = await caller.CallAsync(
            InterconnectMethods.GetDeviceBatteryLevel,
            new JsonObject { ["deviceId"] = "D367017C" },
            null,
            CancellationToken.None);

        Assert.Equal(86, result!["batteryLevel"]!.GetValue<int>());
        Assert.True(result["charging"]!.GetValue<bool>());
        var call = Assert.Single(fake.Calls, c => c.Method == "smartshare.deviceInfo.getDeviceBatteryLevel");
        Assert.Equal("D367017C", call.Parameters!["deviceId"]!.GetValue<string>());
    }

    [Fact]
    public async Task FeatureSettings_IncludesSharedDesktopTaskbarSwitch()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.relayBox.clipboardSync.getSwitch", """{"enabled":true}""")
            .Map("smartshare.midrop.getDownloadFolder", """{"downloadFolder":"C:\\Receive"}""")
            .Map("smartshare.desktop.getTaskbarSwitch", """{"on":true}""");
        var caller = new XpmInterconnectCaller(fake);

        var settings = await caller.CallAsync(
            InterconnectMethods.GetFeatureSettings,
            null,
            null,
            CancellationToken.None);

        var decoded = FeatureSettings.FromJson(settings);
        Assert.True(decoded.CrossDeviceClipboardEnabled);
        Assert.True(decoded.SharedDesktopTaskbarEntryEnabled);
    }

    [Fact]
    public async Task SetFeatureSettings_SharedDesktopTaskbarSwitch_CallsTaskbarSet()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.desktop.setTaskbarSwitch", """{"accepted":true}""");
        var caller = new XpmInterconnectCaller(fake);

        await caller.CallAsync(
            InterconnectMethods.SetFeatureSetting,
            new JsonObject { ["key"] = "sharedDesktopTaskbarEntryEnabled", ["value"] = false },
            null,
            CancellationToken.None);

        var call = Assert.Single(fake.Calls, c => c.Method == "smartshare.desktop.setTaskbarSwitch");
        Assert.False(call.Parameters!["on"]!.GetValue<bool>());
    }

    [Fact]
    public async Task FeatureSettings_ReadsClipboardAndDesktopShortcuts()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.relayBox.clipboardSync.getSwitch", """{"enabled":true}""")
            .Map("smartshare.midrop.getDownloadFolder", """{"downloadFolder":"C:\\Receive"}""")
            .Map("smartshare.relayBox.clipboardSync.getShortcutKey", """{"firstKey":"Alt","secondKey":"V"}""")
            .Map("smartshare.desktop.getShortcutKey", """{"state":1,"firstKey":"Alt","secondKey":"B"}""")
            .Map("smartshare.desktop.getCanSupportWlan", """{"support":true}""")
            .Map("smartshare.desktop.getTitleState", """{"show":false}""");
        var caller = new XpmInterconnectCaller(fake);

        var settings = FeatureSettings.FromJson(await caller.CallAsync(
            InterconnectMethods.GetFeatureSettings, null, null, CancellationToken.None));

        Assert.Equal("Alt+V", settings.ClipboardShortcut);
        Assert.Equal("Alt+B", settings.SharedDesktopBackShortcut);
        // 宿主回的 state 与请求不一致（这里只有 state=1）时按默认值。
        Assert.Equal("Alt+H", settings.SharedDesktopHomeShortcut);
        Assert.Equal("Alt+R", settings.SharedDesktopRecentShortcut);
        Assert.True(settings.SharedDesktopWlanPreferred);
        Assert.False(settings.SharedDesktopTitleVisible);
    }

    [Fact]
    public async Task SetFeatureSetting_SharedDesktopWlanAndTitle_UseSupportAndShow()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.desktop.setCanSupportWlan", """{"accepted":true}""")
            .Map("smartshare.desktop.setTitleState", """{"accepted":true}""");
        var caller = new XpmInterconnectCaller(fake);

        await caller.CallAsync(
            InterconnectMethods.SetFeatureSetting,
            new JsonObject { ["key"] = "sharedDesktopWlanPreferred", ["value"] = true },
            null,
            CancellationToken.None);
        await caller.CallAsync(
            InterconnectMethods.SetFeatureSetting,
            new JsonObject { ["key"] = "sharedDesktopTitleVisible", ["value"] = false },
            null,
            CancellationToken.None);

        var wlan = Assert.Single(
            fake.Calls, c => c.Method == "smartshare.desktop.setCanSupportWlan");
        Assert.True(wlan.Parameters!["support"]!.GetValue<bool>());
        var title = Assert.Single(fake.Calls, c => c.Method == "smartshare.desktop.setTitleState");
        Assert.False(title.Parameters!["show"]!.GetValue<bool>());
    }

    [Fact]
    public async Task SetFeatureSetting_SharedDesktopShortcut_ChecksStateThenUpdates()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.desktop.checkShortcut", """{"available":true}""")
            .Map("smartshare.desktop.updateShortcutKey", """{"accepted":true}""");
        var caller = new XpmInterconnectCaller(fake);

        await caller.CallAsync(
            InterconnectMethods.SetFeatureSetting,
            new JsonObject { ["key"] = "sharedDesktopHomeShortcut", ["value"] = "alt+h" },
            null,
            CancellationToken.None);

        var check = Assert.Single(fake.Calls, c => c.Method == "smartshare.desktop.checkShortcut");
        Assert.Equal(2, check.Parameters!["state"]!.GetValue<int>());
        Assert.Equal("Alt", check.Parameters["firstKey"]!.GetValue<string>());
        Assert.Equal("H", check.Parameters["secondKey"]!.GetValue<string>());

        var update = Assert.Single(fake.Calls, c => c.Method == "smartshare.desktop.updateShortcutKey");
        Assert.Equal(2, update.Parameters!["state"]!.GetValue<int>());
    }

    [Fact]
    public async Task SetFeatureSetting_SharedDesktopShortcutConflict_IsRejected()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.desktop.checkShortcut", """{"available":false}""");
        var caller = new XpmInterconnectCaller(fake);

        var error = await Assert.ThrowsAsync<InterconnectException>(() => caller.CallAsync(
            InterconnectMethods.SetFeatureSetting,
            new JsonObject { ["key"] = "sharedDesktopBackShortcut", ["value"] = "Alt+B" },
            null,
            CancellationToken.None));

        Assert.Contains("占用", error.Message);
        Assert.DoesNotContain(fake.Calls, c => c.Method == "smartshare.desktop.updateShortcutKey");
    }

    [Fact]
    public async Task SetFeatureSetting_ClipboardShortcut_ChecksThenUpdatesState10()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.relayBox.clipboardSync.checkShortcut", """{"available":true}""")
            .Map("smartshare.relayBox.clipboardSync.updateShortcutKey", """{"accepted":true}""");
        var caller = new XpmInterconnectCaller(fake);

        await caller.CallAsync(
            InterconnectMethods.SetFeatureSetting,
            new JsonObject { ["key"] = "clipboardShortcut", ["value"] = "alt+v" },
            null,
            CancellationToken.None);

        var check = Assert.Single(
            fake.Calls, c => c.Method == "smartshare.relayBox.clipboardSync.checkShortcut");
        Assert.Equal(10, check.Parameters!["state"]!.GetValue<int>());
        Assert.Equal("Alt", check.Parameters["firstKey"]!.GetValue<string>());
        Assert.Equal("V", check.Parameters["secondKey"]!.GetValue<string>());
        Assert.Equal(string.Empty, check.Parameters["thirdKey"]!.GetValue<string>());

        var update = Assert.Single(
            fake.Calls, c => c.Method == "smartshare.relayBox.clipboardSync.updateShortcutKey");
        Assert.Equal(10, update.Parameters!["state"]!.GetValue<int>());
        Assert.Equal("Alt", update.Parameters["firstKey"]!.GetValue<string>());
        Assert.Equal("V", update.Parameters["secondKey"]!.GetValue<string>());
    }

    [Fact]
    public async Task SetFeatureSetting_ClipboardShortcutConflict_IsRejectedBeforeUpdate()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.relayBox.clipboardSync.checkShortcut", """{"available":false}""");
        var caller = new XpmInterconnectCaller(fake);

        var error = await Assert.ThrowsAsync<InterconnectException>(() => caller.CallAsync(
            InterconnectMethods.SetFeatureSetting,
            new JsonObject { ["key"] = "clipboardShortcut", ["value"] = "Alt+V" },
            null,
            CancellationToken.None));

        Assert.Contains("占用", error.Message);
        Assert.DoesNotContain(
            fake.Calls, c => c.Method == "smartshare.relayBox.clipboardSync.updateShortcutKey");
    }

    [Fact]
    public async Task SetFeatureSetting_InvalidShortcutFormat_IsRejected()
    {
        var caller = new XpmInterconnectCaller(new FakeXpmClient());

        var error = await Assert.ThrowsAsync<InterconnectException>(() => caller.CallAsync(
            InterconnectMethods.SetFeatureSetting,
            new JsonObject { ["key"] = "clipboardShortcut", ["value"] = "V" },
            null,
            CancellationToken.None));

        Assert.Contains("修饰键", error.Message);
    }

    [Fact]
    public async Task OpenFileTransferFolder_CallsHostExplorer()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.midrop.downloadFileExplorer", """{"accepted":true}""");
        var caller = new XpmInterconnectCaller(fake);

        var result = await caller.CallAsync(
            InterconnectMethods.OpenFileTransferFolder, null, null, CancellationToken.None);

        Assert.True(NativeReceipt.FromJson(result).Accepted);
        Assert.Contains(fake.Calls, c => c.Method == "smartshare.midrop.downloadFileExplorer");
    }

    [Fact]
    public async Task ResetSharedDesktopShortcuts_CallsHostReset()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.desktop.resetShortcuts", """{"ok":true}""");
        var caller = new XpmInterconnectCaller(fake);

        var result = await caller.CallAsync(
            InterconnectMethods.ResetSharedDesktopShortcuts, null, null, CancellationToken.None);

        Assert.True(NativeReceipt.FromJson(result).Accepted);
        Assert.Contains(fake.Calls, c => c.Method == "smartshare.desktop.resetShortcuts");
    }

    [Fact]
    public async Task RespondToTransfer_RefreshesTaskStatusWhenEventCacheMisses()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.midrop.task.status.get", ReceiveStatusPayload)
            .Map("smartshare.midrop.receiveTask", """{"accepted":true}""");
        var caller = new XpmInterconnectCaller(fake);

        var result = await caller.CallAsync(
            InterconnectMethods.RespondToTransfer,
            new JsonObject { ["operationId"] = "500", ["accept"] = true },
            null,
            CancellationToken.None);

        Assert.True(NativeReceipt.FromJson(result).Accepted);
        var receive = fake.Calls.Single(call => call.Method == "smartshare.midrop.receiveTask");
        Assert.Equal(500, receive.Parameters!["taskId"]!.GetValue<int>());
        Assert.Equal("3546743164", receive.Parameters["deviceId"]!.GetValue<string>());
        Assert.Equal(2, receive.Parameters["fileCount"]!.GetValue<int>());
        Assert.Equal(33776, receive.Parameters["nounce"]!.GetValue<int>());
        Assert.Equal(159, receive.Parameters["channel"]!.GetValue<int>());
    }

    [Fact]
    public async Task RespondToTransfer_RejectsWhenReceiveParametersCannotBeRecovered()
    {
        var fake = new FakeXpmClient();
        var caller = new XpmInterconnectCaller(fake);

        var error = await Assert.ThrowsAsync<InterconnectException>(() => caller.CallAsync(
            InterconnectMethods.RespondToTransfer,
            new JsonObject { ["operationId"] = "500", ["accept"] = true },
            null,
            CancellationToken.None));

        // 拿不到 nounce/channel 时不能拿 0 去调 receiveTask，要明确报错。
        Assert.Equal(InterconnectErrors.InvalidParams, error.Code);
        Assert.DoesNotContain(fake.Calls, call => call.Method == "smartshare.midrop.receiveTask");
    }

    [Fact]
    public void MapFileTransferStatus_FallsBackToFileSizesWhenProgressMissing()
    {
        const string payload = """
            {"statuses":[{"deviceId":3546743164,"event":"taskSucceeded","state":12,"task":{"deviceId":3546743164,"fileCount":2,"files":[{"fileName":"a.jpg","fileSize":120},{"fileName":"b.jpg","fileSize":120}],"filesTotalSize":140732842542240,"taskId":43422,"taskType":0},"taskId":43422,"type":0}]}
            """;

        var mapped = XpmInterconnectCaller.MapFileTransferStatus(JsonNode.Parse(payload));
        var transfer = Assert.Single(Assert.IsType<JsonArray>(mapped["transfers"]));

        // filesTotalSize 是坏值，files[].fileSize 合计可信；成功态按全部字节已传完补齐。
        Assert.Equal(240, transfer!["totalSize"]!.GetValue<long>());
        Assert.Equal(240, transfer["currentSize"]!.GetValue<long>());
        Assert.Equal(1d, transfer["progress"]!.GetValue<double>());
        Assert.Equal("a.jpg", transfer["fileName"]!.GetValue<string>());
    }

    [Fact]
    public void MapFileTransferStatus_TrustsPlausibleFilesTotalSize()
    {
        const string payload = """
            {"statuses":[{"deviceId":3546743164,"event":"taskSucceeded","state":12,"task":{"deviceId":3546743164,"fileCount":1,"files":[],"filesTotalSize":1024,"taskId":43423,"taskType":0},"taskId":43423,"type":0}]}
            """;

        var mapped = XpmInterconnectCaller.MapFileTransferStatus(JsonNode.Parse(payload));
        var transfer = Assert.Single(Assert.IsType<JsonArray>(mapped["transfers"]));

        Assert.Equal(1024, transfer!["totalSize"]!.GetValue<long>());
        Assert.Equal(1024, transfer["currentSize"]!.GetValue<long>());
    }

    [Fact]
    public async Task FileTransferStatus_DoesNotRepeatUnsupportedProgressCall()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.midrop.task.status.get", TaskStatusPayload);
        var caller = new XpmInterconnectCaller(fake);

        await caller.CallAsync(InterconnectMethods.GetFileTransferStatus, null, null, CancellationToken.None);
        await caller.CallAsync(InterconnectMethods.GetFileTransferStatus, null, null, CancellationToken.None);

        // 宿主没有 progress 方法时只探测一次，轮询不会每轮白打一次往返。
        Assert.Equal(
            1,
            fake.Calls.Count(call => call.Method == "smartshare.midrop.task.progress.get"));
    }

    [Fact]
    public async Task SendFileTransfer_UsesNumericMidropDeviceId()
    {
        // 宿主对 deviceId 是字符串的请求也回 ok，但任务落到本机（界面显示「发给自己」），
        // 所以换号后必须传数字。
        var fake = new FakeXpmClient()
            .Map("smartshare.midrop.getCachedDeviceList", CachedDeviceListPayload)
            .Map("smartshare.midrop.createSendTask", """{"ok":true}""");
        var caller = new XpmInterconnectCaller(fake);

        await caller.CallAsync(
            InterconnectMethods.SendFileTransfer,
            new JsonObject
            {
                ["deviceId"] = "D367017C",
                ["filePaths"] = new JsonArray { @"C:\temp\a.jpg" },
            },
            null,
            CancellationToken.None);

        var send = fake.Calls.Single(call => call.Method == "smartshare.midrop.createSendTask");
        Assert.Equal(System.Text.Json.JsonValueKind.Number, send.Parameters!["deviceId"]!.GetValueKind());
        Assert.Equal(3546743164u, send.Parameters["deviceId"]!.GetValue<uint>());
    }

    [Fact]
    public async Task SendFileTransfer_ThrowsReadableError_WhenMidropDeviceMissing()
    {
        var fake = new FakeXpmClient()
            .Map("smartshare.midrop.getCachedDeviceList", """{"devices":[]}""");
        var caller = new XpmInterconnectCaller(fake);

        var ex = await Assert.ThrowsAsync<InterconnectException>(() => caller.CallAsync(
            InterconnectMethods.SendFileTransfer,
            new JsonObject
            {
                ["deviceId"] = "D367017C",
                ["filePaths"] = new JsonArray { @"C:\temp\a.jpg" },
            },
            null,
            CancellationToken.None));

        Assert.Contains("互传通道", ex.Message);
        Assert.DoesNotContain(fake.Calls, call => call.Method == "smartshare.midrop.createSendTask");
    }

    /// <summary>记录调用并返回预置载荷的 XPM 宿主替身（未预置的方法按 -32601 处理）。</summary>
    private sealed class FakeXpmClient : IXpmSmartShareClient
    {
        private readonly Dictionary<string, JsonNode?> _responses = new(StringComparer.Ordinal);

        public List<(string Method, JsonObject? Parameters)> Calls { get; } = [];

        public FakeXpmClient Map(string method, string json)
        {
            _responses[method] = JsonNode.Parse(json);
            return this;
        }

        public Task<JsonNode?> InvokeAsync(
            string method,
            JsonObject? parameters,
            int? timeoutMs,
            CancellationToken cancellationToken)
        {
            Calls.Add((method, parameters?.DeepClone() as JsonObject));
            if (_responses.TryGetValue(method, out var response))
            {
                return Task.FromResult(response);
            }

            throw new InterconnectException(
                InterconnectErrors.MethodNotFound,
                $"fake 未实现 {method}");
        }
    }
}
