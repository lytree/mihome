using System.Text.Json.Nodes;
using MiHome.Interconnect.SmartShare;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 强类型事件解析测试：方法名拆分（<c>smartshare.&lt;family&gt;.event.&lt;name&gt;</c>）、
/// 各族字段映射（依据 <c>_re/XiaomiPCManager/08-static/event-fields.csv</c>）、
/// camelCase / snake_case 双命名兼容、未知族回落与后端事件联通。
/// </summary>
public class SmartShareEventTests
{
    [Theory]
    [InlineData("smartshare.relayBox.event.clipboardSync.switchChanged", SmartShareEventFamily.RelayBox, "clipboardSync.switchChanged")]
    [InlineData("smartshare.padshare.event.share.startShareMode", SmartShareEventFamily.PadShare, "share.startShareMode")]
    [InlineData("smartshare.debug.event.message", SmartShareEventFamily.Debug, "message")]
    [InlineData("smartshare.connection.event.devicesChanged", SmartShareEventFamily.Connection, "devicesChanged")]
    [InlineData("smartshare.deviceRing.event.deviceSupportRing", SmartShareEventFamily.DeviceRing, "deviceSupportRing")]
    [InlineData("smartshare.iot.event.bind", SmartShareEventFamily.Unknown, "bind")]
    [InlineData("register_smart_share_service_error", SmartShareEventFamily.Service, "register_smart_share_service_error")]
    public void SplitMethod_ResolvesFamilyAndEventName(string method, SmartShareEventFamily family, string name)
    {
        var split = SmartShareEventParser.SplitMethod(method);

        Assert.Equal(family, split.Family);
        Assert.Equal(name, split.Name);
    }

    [Fact]
    public void AllNativeSubscriptions_MapToKnownFamily()
    {
        foreach (var subscription in SmartShareEvents.Subscriptions)
        {
            // 通配订阅去掉 "*" 后只剩前缀，族解析仍应命中（service 错误那条单独判定）
            var token = subscription.StartsWith("smartshare.", StringComparison.Ordinal)
                ? subscription["smartshare.".Length..].Split('.')[0]
                : string.Empty;

            var family = SmartShareEventParser.ResolveFamily(token);

            if (subscription == SmartShareEvents.ServiceError)
            {
                Assert.Equal(SmartShareEventFamily.Service, SmartShareEventParser.SplitMethod(subscription).Family);
                continue;
            }

            Assert.NotEqual(SmartShareEventFamily.Unknown, family);
        }
    }

    [Fact]
    public void ClipboardSwitchChanged_ReadsProtocolField()
    {
        var evt = SmartShareEventParser.Parse(
            "smartshare.relayBox.event.clipboardSync.switchChanged",
            (JsonObject)JsonNode.Parse("""{"enabled":true}""")!);

        var clipboard = Assert.IsType<ClipboardSyncEvent>(evt);
        Assert.True(clipboard.Enabled);
        Assert.True(clipboard.Is(SmartShareEventFamily.RelayBox, SmartShareEventNames.ClipboardSwitchChanged));
        Assert.Equal("RelayBox.clipboardSync.switchChanged", clipboard.Key);
    }

    [Fact]
    public void ClipboardRequestResult_AcceptsSnakeCaseFromClipboardProcess()
    {
        // XiaomiClipboard.exe 的事件字段是 snake_case（04 文档 §4.8）
        var evt = (ClipboardSyncEvent)SmartShareEventParser.Parse(
            "smartshare.relayBox.event.clipboardSync.requestResult",
            (JsonObject)JsonNode.Parse("""{"device_id":"d1","error_type":"timeout","seq_id":12}""")!);

        Assert.Equal("d1", evt.DeviceId);
        Assert.Equal("timeout", evt.ErrorType);
        Assert.Equal("12", evt.SeqId);
    }

    [Fact]
    public void ClipboardTransferProgress_ComputesNormalizedProgress()
    {
        var evt = (ClipboardSyncEvent)SmartShareEventParser.Parse(
            "smartshare.relayBox.event.clipboardSync.transferProgress",
            (JsonObject)JsonNode.Parse("""{"textShow":"正在同步","totalLength":"1000","transferredLength":250}""")!);

        Assert.Equal("正在同步", evt.TextShow);
        Assert.Equal(1000L, evt.TotalLength);
        Assert.Equal(250L, evt.TransferredLength);
        Assert.Equal(0.25d, evt.Progress);
    }

    [Fact]
    public void ClipboardEvent_FallsBackToDataEnvelope()
    {
        var evt = (ClipboardSyncEvent)SmartShareEventParser.Parse(
            "smartshare.relayBox.event.clipboardSync.switchChanged",
            (JsonObject)JsonNode.Parse("""{"data":{"enabled":false}}""")!);

        Assert.False(evt.Enabled);
    }

    [Fact]
    public void TransferProgress_ParsesNumericStringsAndKeepsTaskContext()
    {
        var evt = (TransferEvent)SmartShareEventParser.Parse(
            "smartshare.midrop.event.updateProgress",
            (JsonObject)JsonNode.Parse(
                """{"taskId":"t1","deviceId":"d1","totalProgress":"42.5","currentProgress":0.5,"remainedSeconds":"7"}""")!);

        Assert.Equal("t1", evt.TaskId);
        Assert.Equal("d1", evt.DeviceId);
        Assert.Equal(42.5d, evt.TotalProgress);
        Assert.Equal(0.5d, evt.CurrentProgress);
        Assert.Equal(7, evt.RemainedSeconds);
        Assert.Null(evt.State);
    }

    [Fact]
    public void TransferFailed_KeepsErrorDirectionAndTaskId()
    {
        var evt = (TransferEvent)SmartShareEventParser.Parse(
            "smartshare.midrop.event.taskFailed",
            (JsonObject)JsonNode.Parse("""{"deviceId":"d1","error":-3,"receive":true,"taskId":"t1"}""")!);

        Assert.Equal(-3, evt.Error);
        Assert.True(evt.Receive);
        Assert.Equal("t1", evt.TaskId);
    }

    [Fact]
    public void TransferTaskSucceeded_KeepsNestedTaskObject()
    {
        var evt = (TransferEvent)SmartShareEventParser.Parse(
            "smartshare.midrop.event.taskSucceeded",
            (JsonObject)JsonNode.Parse("""{"taskId":"t1","task":{"id":"t1","state":2}}""")!);

        Assert.Equal("2", evt.Task!["state"]!.ToString());
    }

    [Fact]
    public void HandoffProgress_UsesTotalAndTransferred()
    {
        var evt = (HandoffEvent)SmartShareEventParser.Parse(
            "smartshare.handoff.event.updateProgress",
            (JsonObject)JsonNode.Parse("""{"businessType":"wps","total":100,"transferred":42}""")!);

        Assert.Equal("wps", evt.BusinessType);
        Assert.Equal(0.42d, evt.Progress);
        Assert.False(evt.Is(SmartShareEventFamily.RelayBox, SmartShareEventNames.HandoffProgress));
    }

    [Fact]
    public void DeviceInfoBattery_MapsIdHashAndChargingState()
    {
        var evt = (DeviceInfoEvent)SmartShareEventParser.Parse(
            "smartshare.deviceInfo.event.phoneBatteryLevelResult",
            (JsonObject)JsonNode.Parse("""{"idhash":"h1","batteryLevel":80,"powerStatus":1}""")!);

        Assert.Equal("h1", evt.IdHash);
        Assert.Equal(80, evt.BatteryLevel);
        Assert.True(evt.IsCharging);
        Assert.True(evt.Is(SmartShareEventFamily.DeviceInfo, SmartShareEventNames.DeviceBatteryLevel));
    }

    [Fact]
    public void DeviceInfoBattery_NotChargingWhenPowerStatusIsZero()
    {
        var evt = (DeviceInfoEvent)SmartShareEventParser.Parse(
            "smartshare.deviceInfo.event.phoneBatteryLevelResult",
            (JsonObject)JsonNode.Parse("""{"idhash":"h1","batteryLevel":55,"powerStatus":0}""")!);

        Assert.False(evt.IsCharging);
    }

    [Fact]
    public void EarphoneConnectState_MapsLocalIdAndState()
    {
        var evt = (EarphoneEvent)SmartShareEventParser.Parse(
            "smartshare.earphone.event.connectState",
            (JsonObject)JsonNode.Parse("""{"localId":3,"state":"connected","errorCode":0}""")!);

        Assert.Equal(3, evt.LocalId);
        Assert.Equal("connected", evt.State);
        Assert.Equal(0, evt.ErrorCode);
        Assert.Null(evt.Name);
    }

    [Fact]
    public void EarphonePopup_MapsEntityIdSeparatelyFromLocalId()
    {
        var evt = (EarphoneEvent)SmartShareEventParser.Parse(
            "smartshare.earphone.event.popup.received",
            (JsonObject)JsonNode.Parse(
                """{"id":"abc","name":"Buds 4","connectState":2,"sameAccountDevice":true,"picPath":"/a.png"}""")!);

        Assert.Equal("abc", evt.EarphoneId);
        Assert.Equal("Buds 4", evt.Name);
        Assert.Null(evt.LocalId);
        Assert.True(evt.SameAccountDevice);
        Assert.Equal("/a.png", evt.PicPath);
    }

    [Fact]
    public void DeviceRingError_KeepsTargetMethod()
    {
        var evt = (DeviceRingEvent)SmartShareEventParser.Parse(
            "smartshare.deviceRing.event.deviceRingError",
            (JsonObject)JsonNode.Parse("""{"error":5,"method":"ring","status":2}""")!);

        Assert.Equal(5, evt.Error);
        Assert.Equal("ring", evt.TargetMethod);
        Assert.Equal(2, evt.Status);
    }

    [Fact]
    public void NfcEvents_MapOutcomeByEventName()
    {
        var arrived = (NfcTouchEvent)SmartShareEventParser.Parse(
            "smartshare.nfcShare.event.arrived",
            (JsonObject)JsonNode.Parse("""{"count":2,"deviceName":"Xiaomi 15"}""")!);
        var failed = (NfcTouchEvent)SmartShareEventParser.Parse(
            "smartshare.nfcShare.event.failed",
            (JsonObject)JsonNode.Parse("""{"deviceName":"Xiaomi 15"}""")!);

        Assert.Equal(NfcTouchOutcome.Arrived, arrived.Outcome);
        Assert.Equal(2, arrived.Count);
        Assert.Equal(NfcTouchOutcome.Failed, failed.Outcome);
    }

    [Fact]
    public void PadShareAndMiracast_MapFieldShapes()
    {
        var pad = (PadShareEvent)SmartShareEventParser.Parse(
            "smartshare.padshare.event.triggerWindowClose",
            (JsonObject)JsonNode.Parse("""{"canStart":true,"direction":"right","posX":0.5,"success":false}""")!);
        var cast = (MiracastEvent)SmartShareEventParser.Parse(
            "smartshare.miracast.event.deviceDisconnected",
            (JsonObject)JsonNode.Parse("""{"normally":true}""")!);

        Assert.True(pad.CanStart);
        Assert.Equal("right", pad.Direction);
        Assert.Equal(0.5d, pad.PosX);
        Assert.False(pad.Success);
        Assert.True(cast.Normally);
    }

    [Fact]
    public void NetCollab_UsesDevIdField()
    {
        var evt = (NetCollabEvent)SmartShareEventParser.Parse(
            "smartshare.netcollab.event.status",
            (JsonObject)JsonNode.Parse("""{"devId":"d1","status":3,"error":0,"errorString":""}""")!);

        Assert.Equal("d1", evt.DevId);
        Assert.Equal(3, evt.Status);
        Assert.Equal(0, evt.Error);
    }

    [Fact]
    public void UnknownFamily_FallsBackToRawEvent()
    {
        var payload = (JsonObject)JsonNode.Parse("""{"foo":"bar"}""")!;

        var evt = SmartShareEventParser.Parse("smartshare.iot.event.bind", payload);

        var raw = Assert.IsType<SmartShareRawEvent>(evt);
        Assert.Equal(SmartShareEventFamily.Unknown, raw.Family);
        Assert.Equal("bind", raw.EventName);
        Assert.Equal("bar", raw.Payload["foo"]!.ToString());
    }

    [Fact]
    public void NonObjectPayload_YieldsEmptyFieldsButKeepsFamily()
    {
        var evt = (TransferEvent)SmartShareEventParser.Parse(
            "smartshare.midrop.event.updateProgress",
            JsonValue.Create(5));

        Assert.Empty(evt.Payload);
        Assert.Null(evt.TaskId);
        Assert.Null(evt.TotalProgress);
    }

    [Fact]
    public void Parse_CarriesRawJsonFromCallbackEvent()
    {
        var evt = SmartShareEventParser.Parse(new SmartShareCallbackEvent(
            "smartshare.relayBox.event.clipboardSync.switchChanged",
            (JsonObject)JsonNode.Parse("""{"enabled":true}""")!,
            """{"method":"smartshare.relayBox.event.clipboardSync.switchChanged","params":{"enabled":true}}""",
            null));

        Assert.True(((ClipboardSyncEvent)evt).Enabled);
        Assert.Contains("switchChanged", evt.RawJson!);
    }

    [Fact]
    public async Task Backend_RaisesTypedEventAlongsideRawEvent()
    {
        var server = SmartShareCallbackServer.CreateEventServer(processId: 1, nonce: "abc");
        await using var backend = new SmartShareBackend(new SmartShareBackendOptions
        {
            CallbackServer = server,
            EnableCallbacks = true,
        });

        SmartShareEvent? typed = null;
        backend.TypedEventReceived += evt => typed = evt;

        var dispatched = server.DispatchEvent(
            """{"method":"smartshare.relayBox.event.clipboardSync.switchChanged","params":{"enabled":true}}""");

        Assert.True(dispatched);
        Assert.NotNull(typed);
        Assert.True(((ClipboardSyncEvent)typed!).Enabled);
    }
}
