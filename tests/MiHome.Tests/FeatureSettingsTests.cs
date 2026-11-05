using System.Text.Json.Nodes;
using MiHome.Interconnect.Client;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 功能设置（getFeatureSettings / setFeatureSetting）的模型与键位。
/// 2026-11-05 实机形状：{settings:{crossDeviceClipboardEnabled, downloadPath,
/// fileTransferSaveDirectory, sharedDesktopAutoHideControls, userExperienceProgramEnabled}}。
/// </summary>
public sealed class FeatureSettingsTests
{
    [Fact]
    public void FromJson_ReadsSettingsWrapper()
    {
        var settings = FeatureSettings.FromJson(new JsonObject
        {
            ["settings"] = new JsonObject
            {
                ["crossDeviceClipboardEnabled"] = true,
                ["downloadPath"] = @"C:\Users\hiyan\Downloads",
                ["fileTransferSaveDirectory"] = @"C:\Users\hiyan\Downloads",
                ["sharedDesktopAutoHideControls"] = true,
                ["userExperienceProgramEnabled"] = false,
            },
        });

        Assert.True(settings.CrossDeviceClipboardEnabled);
        Assert.True(settings.SharedDesktopAutoHideControls);
        Assert.False(settings.UserExperienceProgramEnabled);
        Assert.Equal(@"C:\Users\hiyan\Downloads", settings.DownloadPath);
        Assert.Equal(@"C:\Users\hiyan\Downloads", settings.FileTransferSaveDirectory);
    }

    [Fact]
    public void FromJson_ToleratesMissingWrapperAndFields()
    {
        var settings = FeatureSettings.FromJson(new JsonObject
        {
            ["crossDeviceClipboardEnabled"] = true,
        });

        Assert.True(settings.CrossDeviceClipboardEnabled);
        Assert.False(settings.SharedDesktopAutoHideControls);
        Assert.Equal(string.Empty, settings.DownloadPath);
    }

    [Fact]
    public void FromJson_NullYieldsDefaults()
    {
        var settings = FeatureSettings.FromJson(null);

        Assert.False(settings.CrossDeviceClipboardEnabled);
        Assert.False(settings.SharedDesktopAutoHideControls);
        Assert.False(settings.UserExperienceProgramEnabled);
        Assert.Equal(string.Empty, settings.FileTransferSaveDirectory);
    }
}
