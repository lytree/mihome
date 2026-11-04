using System.Text.Json.Nodes;
using MiHome.Interconnect.SmartShare;
using MiHome.Interconnect.SmartShare.Mock;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 桌面端「设备互联 / 文件互传」页面在 <c>SmartShareGateway</c> 上的调用序列测试：
/// 设备列表 → 设为常用 / 响铃；互传设备 → 发送 / 快照 / 取消；到达事件 → 接收 / 拒绝。
/// 界面本身是 WinUI 3（net10.0-windows），这里用 Mock 宿主锁定它依赖的 RPC 契约。
/// </summary>
public class SmartShareDesktopFlowsTests
{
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

    [Fact]
    public async Task DevicePage_ListPinRingAndRemoveUseDeviceCenterContract()
    {
        var captured = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            captured[method] = parameters?.DeepClone();
            return null;
        });
        await using var scope = backend;

        var devices = await gateway.GetDevicesAsync();
        var phone = Assert.Single(devices, device => device.IdHash == "mock-phone-1");
        Assert.Equal(SmartShareDeviceKind.Phone, phone.Kind);
        Assert.True(phone.IsOnline);
        Assert.Contains("手机", phone.CapabilitiesText, StringComparison.Ordinal);

        Assert.True(await gateway.SetPinnedAsync(phone.IdHash, pinned: true));
        Assert.True(await gateway.RingAsync(phone.IdHash));
        Assert.True(await gateway.StopRingAsync(phone.IdHash));
        Assert.True(await gateway.SetPinnedAsync(phone.IdHash, pinned: false));
        Assert.True(await gateway.DisconnectDeviceAsync(phone.IdHash));

        AssertKeys(captured[SmartShareMethods.SetDevicePinned], "deviceId", "pinned");
        Assert.False(captured[SmartShareMethods.SetDevicePinned]!["pinned"]!.GetValue<bool>());
        AssertKeys(captured[SmartShareMethods.StartRingingDevice], "deviceId");
        AssertKeys(captured[SmartShareMethods.StopRingingDevice], "deviceId");
        AssertKeys(captured[SmartShareMethods.DisconnectDevice], "idhash");
    }

    [Fact]
    public async Task TransferPage_SendSnapshotAndCancelUseMidropContract()
    {
        var captured = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            captured[method] = parameters?.DeepClone();
            return method switch
            {
                SmartShareMethods.GetCachedDeviceList => ParseDevices(),
                SmartShareMethods.TaskStatusGet => ParseStatuses(),
                SmartShareMethods.TaskProgressGet => ParseProgresses(),
                _ => null,
            };
        });
        await using var scope = backend;

        var devices = await gateway.GetMiDropDevicesAsync();
        var device = Assert.Single(devices);
        Assert.Equal("Mock 手机", device.DisplayName);
        Assert.Equal("123456", device.RpcDeviceId);

        Assert.True(await gateway.CreateSendTaskAsync(device.RpcDeviceId, ["C:\\tmp\\a.txt", "C:\\tmp\\b.txt"]));

        var statuses = await gateway.GetTaskStatusesAsync();
        var status = Assert.Single(statuses);
        Assert.Equal(MiDropTaskState.FileSending, status.State);
        Assert.Equal("123456", status.DeviceKey);

        var progresses = await gateway.GetTaskProgressesAsync();
        var progress = Assert.Single(progresses);
        Assert.InRange(progress.Progress!.Value, 0.49, 0.51);

        Assert.True(await gateway.CancelTaskAsync(status.DeviceKey, status.TaskId));

        AssertKeys(captured[SmartShareMethods.CreateSendTask], "deviceId", "selectedParentDir", "type", "files");
        Assert.Equal("123456", captured[SmartShareMethods.CreateSendTask]!["deviceId"]!.GetValue<string>());
        AssertKeys(captured[SmartShareMethods.CancelTask], "deviceId", "taskId", "allTask");
        Assert.Empty(Assert.IsType<JsonObject>(captured[SmartShareMethods.TaskStatusGet]));
    }

    [Fact]
    public async Task TransferPage_TaskArrivedEventFeedsReceiveAndRejectParameters()
    {
        var captured = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            captured[method] = parameters?.DeepClone();
            return null;
        });
        await using var scope = backend;

        var evt = SmartShareEventParser.Parse(
            "smartshare.midrop.event.taskArrived",
            (JsonObject)JsonNode.Parse(
                """
                {
                  "task": {
                    "taskId": 7,
                    "deviceId": "123456",
                    "deviceName": "Mock 手机",
                    "fileCount": 2,
                    "nounce": 88,
                    "channel": 1,
                    "taskType": 1,
                    "files": [{ "fileName": "a.txt" }, { "fileName": "b.txt" }]
                  }
                }
                """)!);

        var transfer = Assert.IsType<TransferEvent>(evt);
        var task = MiDropProtocol.ParseTask(transfer.Task!);
        Assert.Equal(7, task.TaskId);
        Assert.Equal(MiDropTaskType.Receive, task.TaskType);
        Assert.Equal(2, task.FileCount);
        Assert.Equal(88, task.Nounce);

        var pendingTask = Assert.IsType<MiDropTaskInfo>(task);
        Assert.True(await gateway.ReceiveTaskAsync(
            pendingTask.TaskId,
            pendingTask.DeviceId,
            pendingTask.FileCount,
            pendingTask.Nounce,
            pendingTask.Channel));
        Assert.True(await gateway.RejectTaskAsync(pendingTask.TaskId, pendingTask.DeviceId));

        AssertKeys(captured[SmartShareMethods.ReceiveTask], "taskId", "deviceId", "fileCount", "nounce", "channel");
        Assert.Equal(88, captured[SmartShareMethods.ReceiveTask]!["nounce"]!.GetValue<int>());
        AssertKeys(captured[SmartShareMethods.RejectTask], "taskId", "deviceId");
    }

    [Fact]
    public async Task ScreenPage_OpenDesktopUsesIdhashAndIntegerSource()
    {
        var captured = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            captured[method] = parameters?.DeepClone();
            return null;
        });
        await using var scope = backend;

        Assert.True(await gateway.OpenDesktopAsync("phone-1"));
        var payload = Assert.IsType<JsonObject>(captured[SmartShareMethods.DesktopOpen]);
        Assert.Equal("phone-1", payload["deviceId"]!.GetValue<string>());

        // 电脑管家传的是整数 source；字符串会被宿主拒绝为 RPC handler failed
        Assert.Equal(1, payload["source"]!.GetValue<int>());
    }

    [Fact]
    public async Task ScreenPage_IsDesktopScreenShareReadsOpenedField()
    {
        var (_, backend, gateway) = await CreateAsync((method, parameters) => method switch
        {
            SmartShareMethods.DesktopIsOpen => (JsonNode)JsonNode.Parse("""{"ok":true,"opened":true}""")!,
            _ => null,
        });
        await using var scope = backend;

        Assert.True(await gateway.IsDesktopScreenShareAsync("phone-1"));
    }

    [Theory]
    [InlineData(SmartShareDeviceKind.Phone, SmartShareFeatures.Mirror, true, true)]
    [InlineData(SmartShareDeviceKind.Phone, SmartShareFeatures.None, false, true)]
    [InlineData(SmartShareDeviceKind.Pad, SmartShareFeatures.PadMirror, true, false)]
    public void ScreenPage_DesktopShareOnlyForPhonesWithMirrorFeature(
        SmartShareDeviceKind kind,
        SmartShareFeatures features,
        bool explicitFeatures,
        bool expected)
    {
        var device = new SmartShareDevice
        {
            IdHash = "device-1",
            Kind = kind,
            Features = features,
            HasExplicitFeatures = explicitFeatures,
        };

        Assert.Equal(expected, device.SupportsDesktopShare);
    }

    [Fact]
    public void TransferPage_DeviceAddedEventIsTypedAsDeviceListEvent()
    {
        var evt = SmartShareEventParser.Parse(
            "smartshare.midrop.event.deviceAdded",
            (JsonObject)JsonNode.Parse(
                """
                {
                  "device": {
                    "id": 123456,
                    "deviceId": "123456",
                    "name": "Mock 手机",
                    "sameAccount": true,
                    "sendState": 1
                  }
                }
                """)!);

        var deviceEvent = Assert.IsType<MiDropDeviceListEvent>(evt);
        Assert.False(deviceEvent.IsRemoval);
        Assert.NotNull(deviceEvent.Device);
        Assert.Equal("Mock 手机", deviceEvent.Device!.DisplayName);
        Assert.Equal("123456", deviceEvent.Device.RpcDeviceId);
        Assert.Single(deviceEvent.Devices);
    }

    [Fact]
    public void TransferPage_DeviceRemovedEventCarriesNumericId()
    {
        var evt = SmartShareEventParser.Parse(
            "smartshare.midrop.event.deviceRemoved",
            (JsonObject)JsonNode.Parse("""{"deviceId":123456}""")!);

        var deviceEvent = Assert.IsType<MiDropDeviceListEvent>(evt);
        Assert.True(deviceEvent.IsRemoval);
        Assert.Equal("123456", deviceEvent.DeviceId);
    }

    [Fact]
    public void TransferPage_ParseDevicesAcceptsSingleDeviceObject()
    {
        var devices = MiDropProtocol.ParseDevices(
            (JsonObject)JsonNode.Parse("""{"device":{"id":123456,"name":"Mock 手机"}}""")!);

        var device = Assert.Single(devices);
        Assert.Equal("Mock 手机", device.DisplayName);
        Assert.Equal(123456u, device.Id);
    }

    private static JsonNode ParseDevices()
        => JsonNode.Parse(
            """
            {
              "devices": [
                { "id": 123456, "deviceId": "123456", "name": "Mock 手机", "sameAccount": true, "sendState": 1 }
              ]
            }
            """)!;

    private static JsonNode ParseStatuses()
        => JsonNode.Parse(
            """
            {
              "statuses": [
                {
                  "deviceId": 123456,
                  "taskId": 9,
                  "state": 5,
                  "type": 0,
                  "task": {
                    "taskId": 9,
                    "deviceId": "123456",
                    "fileCount": 2,
                    "taskType": 0,
                    "files": [{ "fileName": "a.txt" }, { "fileName": "b.txt" }]
                  }
                }
              ]
            }
            """)!;

    private static JsonNode ParseProgresses()
        => JsonNode.Parse(
            """
            {
              "progresses": [
                { "deviceId": 123456, "taskId": 9, "currentProgress": 512, "totalProgress": 1024, "remainedSeconds": 3 }
              ]
            }
            """)!;

    private static void AssertKeys(JsonNode? payload, params string[] keys)
    {
        var obj = Assert.IsType<JsonObject>(payload);
        foreach (var key in keys)
        {
            Assert.True(obj.ContainsKey(key), $"缺少参数键 {key}");
        }
    }
}
