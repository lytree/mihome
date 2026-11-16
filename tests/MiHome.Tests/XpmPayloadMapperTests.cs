using System.Text.Json.Nodes;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Xpm;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// XPM 后端（小米电脑管家 <c>xpmcli</c>）的载荷映射。
/// <para>
/// 用例里的 JSON 全部取自 2026-11-16 在 6.0.0.39 上的真实返回，用来钉住字段形状：
/// 映射一旦写错，上层 <see cref="InterconnectDevice"/> / <see cref="FileTransferStatus"/> 会静默变空。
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
        // xpmcli 没有剪贴板命令，不能谎报能力位。
        Assert.False(capabilities["clipboard"]!.GetValue<bool>());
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

    [Theory]
    [InlineData(null, "running")]
    [InlineData("taskSucceeded", "succeeded")]
    [InlineData("taskFailed", "failed")]
    [InlineData("taskCanceled", "canceled")]
    public void MapStatus_TranslatesXpmEventNames(string? eventName, string expected)
        => Assert.Equal(expected, XpmInterconnectCaller.MapStatus(eventName));

    [Fact]
    public void UInt32ToHex_MatchesDesktopDeviceId()
    {
        Assert.Equal("D367017C", XpmInterconnectCaller.UInt32ToHex(JsonValue.Create(3546743164L)));
    }

    [Fact]
    public void SupportedMethods_DoesNotClaimClipboardOrReceiving()
    {
        Assert.Contains(InterconnectMethods.ListDevices, XpmInterconnectCaller.SupportedMethods);
        Assert.Contains(InterconnectMethods.SendFileTransfer, XpmInterconnectCaller.SupportedMethods);
        Assert.DoesNotContain(InterconnectMethods.RespondToTransfer, XpmInterconnectCaller.SupportedMethods);
        Assert.DoesNotContain(InterconnectMethods.CancelReceiveTransfer, XpmInterconnectCaller.SupportedMethods);
        Assert.DoesNotContain(InterconnectMethods.RequestAddDeviceQr, XpmInterconnectCaller.SupportedMethods);
    }
}
