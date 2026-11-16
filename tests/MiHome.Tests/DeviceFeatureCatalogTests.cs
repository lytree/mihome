using System.Text.Json.Nodes;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;
using Xunit;

namespace MiHome.Tests;

public sealed class DeviceFeatureCatalogTests
{
    private static InterconnectDevice Phone(params (string Key, bool Value)[] capabilities)
        => Device("phone", capabilities);

    private static InterconnectDevice Device(string type, params (string Key, bool Value)[] capabilities)
    {
        var obj = new JsonObject();
        foreach (var (key, value) in capabilities)
        {
            obj[key] = value;
        }

        return new InterconnectDevice
        {
            Id = "7A6B12A2",
            Name = "lytree",
            Type = type,
            MarketName = "Xiaomi 15",
            Capabilities = InterconnectCapabilities.FromJson(obj),
        };
    }

    [Fact]
    public void FromJson_ParsesAllNineHostCapabilityBits()
    {
        var capabilities = InterconnectCapabilities.FromJson(new JsonObject
        {
            ["fileTransfer"] = true,
            ["sharedDesktop"] = false,
            ["keyboardMouseShare"] = true,
            ["clipboard"] = true,
            ["recentApps"] = false,
            ["hotspot"] = true,
            ["networkCollaboration"] = true,
            ["distributedCamera"] = true,
            ["padExtension"] = true,
        });

        Assert.True(capabilities.FileTransfer);
        Assert.True(capabilities.KeyboardMouseShare);
        Assert.True(capabilities.Clipboard);
        Assert.True(capabilities.Hotspot);
        Assert.True(capabilities.NetworkCollaboration);
        Assert.True(capabilities.DistributedCamera);
        Assert.True(capabilities.PadExtension);
        Assert.False(capabilities.SharedDesktop);
        Assert.Equal(7, capabilities.AvailableCount);
    }

    [Fact]
    public void Describe_PhoneWithFileTransferOnly_MarksOthersAsPeerDisabled()
    {
        var features = DeviceFeatureCatalog.Describe(Phone(("fileTransfer", true), ("sharedDesktop", false)));

        var transfer = Assert.Single(features, f => f.Key == "fileTransfer");
        Assert.Equal(DeviceFeatureStatus.Available, transfer.Status);
        Assert.Equal("可用", transfer.StatusText);

        var desktop = Assert.Single(features, f => f.Key == "sharedDesktop");
        Assert.Equal(DeviceFeatureStatus.PeerDisabled, desktop.Status);
        Assert.Equal("对方未开放", desktop.StatusText);
        Assert.True(desktop.IsUnavailable);
    }

    [Fact]
    public void Describe_HostUnimplementedWinsOverPeerFlag()
    {
        // 设备位报 true 也不能说"可用"：宿主若没提供对应方法，一律原生未实现
        var features = DeviceFeatureCatalog.Describe(
            Phone(("ring", true), ("hotspot", true)),
            _ => false);

        Assert.Equal(DeviceFeatureStatus.HostUnimplemented, Assert.Single(features, f => f.Key == "ring").Status);
        Assert.Equal(DeviceFeatureStatus.HostUnimplemented, Assert.Single(features, f => f.Key == "hotspot").Status);
        Assert.Equal("原生未实现", Assert.Single(features, f => f.Key == "ring").StatusText);
    }

    [Fact]
    public void Describe_Ring_IsAvailableWhenHostImplementsDeviceRing()
    {
        var features = DeviceFeatureCatalog.Describe(
            Phone(("ring", true)),
            method => method == InterconnectMethods.RingDevice);

        Assert.Equal(DeviceFeatureStatus.Available, Assert.Single(features, f => f.Key == "ring").Status);
    }

    [Fact]
    public void Describe_UsesHostMethodSurfaceWhenProvided()
    {
        var capabilities = Phone(("fileTransfer", true), ("recentApps", true), ("clipboard", true));

        var features = DeviceFeatureCatalog.Describe(
            capabilities,
            method => method == InterconnectMethods.SendFileTransfer);

        Assert.Equal(
            DeviceFeatureStatus.Available,
            Assert.Single(features, f => f.Key == "fileTransfer").Status);
        // 设备位是 true，但当前后端没有 getRecentApps / setFeatureSetting：必须说「原生未实现」。
        Assert.Equal(
            DeviceFeatureStatus.HostUnimplemented,
            Assert.Single(features, f => f.Key == "recentApps").Status);
        Assert.Equal(
            DeviceFeatureStatus.HostUnimplemented,
            Assert.Single(features, f => f.Key == "clipboard").Status);
    }

    [Fact]
    public void Describe_Phone_ListsPhoneFeaturesWithoutPadExtension()
    {
        var features = DeviceFeatureCatalog.Describe(Phone(("fileTransfer", true)));

        Assert.Equal(
            ["fileTransfer", "sharedDesktop", "recentApps", "clipboard", "screenMirroring",
             "keyboardMouseShare", "ring", "hotspot", "networkCollaboration", "distributedCamera"],
            features.Select(f => f.Key).ToArray());
        Assert.DoesNotContain(features, f => f.Key == "padExtension");
    }

    [Fact]
    public void Describe_Pad_IncludesPadExtension()
    {
        var features = DeviceFeatureCatalog.Describe(Device("pad", ("padExtension", true)));

        Assert.Equal(
            ["fileTransfer", "sharedDesktop", "recentApps", "clipboard", "screenMirroring",
             "keyboardMouseShare", "ring", "hotspot", "networkCollaboration", "distributedCamera",
             "padExtension"],
            features.Select(f => f.Key).ToArray());
    }

    [Theory]
    [InlineData("tv")]
    [InlineData("car")]
    [InlineData("earphone")]
    [InlineData("camera")]
    public void Describe_NonPhoneDevices_ListOnlyCrossDeviceFeatures(string type)
    {
        var features = DeviceFeatureCatalog.Describe(Device(type, ("fileTransfer", true)));

        Assert.Equal(
            ["fileTransfer", "clipboard", "hotspot", "networkCollaboration"],
            features.Select(f => f.Key).ToArray());
    }

    [Fact]
    public void Describe_UnknownType_KeepsEveryFeature()
    {
        var features = DeviceFeatureCatalog.Describe(Device(string.Empty, ("fileTransfer", true)));

        Assert.Equal(11, features.Count);
        Assert.Contains(features, f => f.Key == "padExtension");
    }

    [Fact]
    public void Describe_NullDevice_ReturnsEmpty()
    {
        Assert.Empty(DeviceFeatureCatalog.Describe(null));
    }

    [Fact]
    public void Summarize_CountsOnlyAvailableFeatures()
    {
        var features = DeviceFeatureCatalog.Describe(Phone(("fileTransfer", true), ("clipboard", true)));

        Assert.Equal("对方开放了 2 项", DeviceFeatureCatalog.Summarize(features));
        Assert.Equal("未选择设备", DeviceFeatureCatalog.Summarize([]));
    }
}
