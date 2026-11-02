using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.SmartShare;
using MiHome.Interconnect.SmartShare.Mock;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 电脑管家 <c>smartshare.*</c> 类型化门面：参数形状（逐条对齐反编译实现）、返回值解析
/// （数字/字符串、<c>result</c>/<c>{code,data}</c> 信封）、能力位与设备类型推导。
/// </summary>
public class SmartShareGatewayTests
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
    public async Task GetDevices_ParsesDeviceCenterShape()
    {
        var (_, backend, gateway) = await CreateAsync();
        await using var backendScope = backend;

        var devices = await gateway.GetDevicesAsync();

        Assert.Equal(3, devices.Count);

        var phone = devices[0];
        Assert.Equal("mock-phone-1", phone.IdHash);
        Assert.Equal(SmartShareDeviceKind.Phone, phone.Kind);
        Assert.True(phone.ConnectedDevice);
        Assert.True(phone.IsOnline);
        Assert.Equal(76, phone.BatteryPercent);
        Assert.Equal("76%", phone.BatteryText);
        Assert.Equal("在线", phone.OnlineText);
        Assert.True(phone.HasFeature(SmartShareFeatures.Mirror));
        Assert.True(phone.HasFeature(SmartShareFeatures.RingDevice));

        var pad = devices[1];
        Assert.Equal(SmartShareDeviceKind.Pad, pad.Kind);
        Assert.True(pad.HasFeature(SmartShareFeatures.PadShare));
        Assert.False(pad.IsOnline);
        Assert.Equal("离线", pad.OnlineText);
        Assert.Equal("58%", pad.BatteryText);

        var buds = devices[2];
        Assert.Equal(SmartShareDeviceKind.Earphone, buds.Kind);
        Assert.Equal(12, buds.LocalId);
        Assert.True(buds.HasEarphoneSnapshot);
        Assert.Equal(88, buds.LeftBatteryPercent);
        Assert.Equal(EarphoneNoiseMode.NoiseCancellation, buds.NoiseMode);
    }

    [Fact]
    public async Task GetDevices_FallsBackToConnectionListWhenDeviceCenterFails()
    {
        var (_, backend, gateway) = await CreateAsync((method, _) => method switch
        {
            SmartShareMethods.GetDeviceList => throw new MockRpcError(-32601, "Method not found"),
            SmartShareMethods.ConnectionGetDeviceList => new JsonObject
            {
                ["devices"] = new JsonArray
                {
                    new JsonObject { ["deviceId"] = "fallback-1", ["name"] = "Fallback Phone", ["type"] = 1 },
                },
            },
            _ => new JsonObject { ["ok"] = true },
        });
        await using var backendScope = backend;

        var devices = await gateway.GetDevicesAsync();

        Assert.Single(devices);
        Assert.Equal("fallback-1", devices[0].IdHash);
        Assert.Equal(SmartShareDeviceKind.Phone, devices[0].Kind);
    }

    [Fact]
    public async Task Clipboard_UsesEnabledFieldForBothDirections()
    {
        JsonNode? setParameters = null;
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method == SmartShareMethods.ClipboardSetSwitch)
            {
                setParameters = parameters?.DeepClone();
            }

            return method == SmartShareMethods.ClipboardGetSwitch
                ? new JsonObject { ["enabled"] = true }
                : new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.GetClipboardSyncSwitchAsync());
        Assert.True(await gateway.SetClipboardSyncSwitchAsync(false));

        Assert.NotNull(setParameters);
        Assert.False(setParameters!["enabled"]!.GetValue<bool>());
    }

    [Fact]
    public async Task MockHost_PadShareAndClipboardKeepState()
    {
        var (_, backend, gateway) = await CreateAsync();
        await using var backendScope = backend;

        Assert.False(await gateway.IsPadShareRunningAsync());
        Assert.True(await gateway.StartPadShareAsync("mock-pad-1"));
        Assert.True(await gateway.IsPadShareRunningAsync());
        Assert.True(await gateway.ExitPadShareAsync("mock-pad-1"));
        Assert.False(await gateway.IsPadShareRunningAsync());

        Assert.True(await gateway.GetClipboardSyncSwitchAsync());
        Assert.True(await gateway.SetClipboardSyncSwitchAsync(false));
        Assert.False(await gateway.GetClipboardSyncSwitchAsync());

        Assert.True(await gateway.SetPadShareMonitorPositionAsync(3));
        Assert.Equal(3, await gateway.GetPadShareMonitorPositionAsync());
    }

    [Fact]
    public async Task Handoff_UsesOnField()
    {
        JsonNode? setParameters = null;
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method == SmartShareMethods.HandoffSetSwitch)
            {
                setParameters = parameters?.DeepClone();
            }

            return method == SmartShareMethods.HandoffGetSwitch
                ? new JsonObject { ["on"] = true }
                : new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.GetHandoffSwitchAsync());
        Assert.True(await gateway.SetHandoffSwitchAsync(true));
        Assert.True(setParameters!["on"]!.GetValue<bool>());
    }

    [Fact]
    public async Task RemoteFileManagement_RoundTripsToggle()
    {
        var (_, backend, gateway) = await CreateAsync((_, _) => new JsonObject { ["enabled"] = false });
        await using var backendScope = backend;

        Assert.False(await gateway.GetRemoteFileManagementAsync());
        Assert.True(await gateway.SetRemoteFileManagementAsync(true));
    }

    [Fact]
    public async Task PadShare_UsesDeviceIdAndCanPreemptOther()
    {
        JsonNode? startParameters = null;
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method == SmartShareMethods.PadShareStart)
            {
                startParameters = parameters?.DeepClone();
            }

            return method switch
            {
                SmartShareMethods.PadShareIsRunning => new JsonObject { ["running"] = false },
                SmartShareMethods.PadShareGetMonitorPosition => new JsonObject { ["position"] = 1 },
                _ => new JsonObject { ["ok"] = true },
            };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.StartPadShareAsync("pad-1", canPreemptOther: false));
        Assert.Equal("pad-1", startParameters!["deviceId"]!.GetValue<string>());
        Assert.False(startParameters["canPreemptOther"]!.GetValue<bool>());

        Assert.True(await gateway.ExitPadShareAsync("pad-1"));
        Assert.False(await gateway.IsPadShareRunningAsync());
        Assert.Equal(1, await gateway.GetPadShareMonitorPositionAsync());
        Assert.True(await gateway.SetPadShareMonitorPositionAsync(0));
        Assert.True(await gateway.ConfirmPadShareMouseAsync("pad-1"));
    }

    [Fact]
    public async Task PadCooperation_MapsProjectStatusAndReadsMode()
    {
        JsonNode? parameters = null;
        var (_, backend, gateway) = await CreateAsync((method, nodes) =>
        {
            if (method == SmartShareMethods.PadCoopDropToPad)
            {
                parameters = nodes?.DeepClone();
            }

            return method == SmartShareMethods.PadCoopGetCurMode
                ? new JsonObject { ["mode"] = 1 }
                : new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.StartPadCooperationAsync("pad-1", PadCooperationMode.Clone));
        Assert.Equal(0, parameters!["projectStatus"]!.GetValue<int>());
        Assert.Equal(PadCooperationMode.Extend, await gateway.GetPadCooperationModeAsync("pad-1"));
    }

    [Fact]
    public async Task MiracastWindowList_ParsesHwndAndStartPayloadOnlyCarriesWindowWhenSelected()
    {
        JsonNode? withoutWindow = null;
        JsonNode? withWindow = null;
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method == SmartShareMethods.MiracastGetWindowList)
            {
                return new JsonObject
                {
                    ["windows"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["hwnd"] = 65537,
                            ["windowTitle"] = "Notepad",
                            ["windowPath"] = @"C:\Windows\notepad.exe",
                            ["width"] = 800,
                            ["height"] = 600,
                        },
                        new JsonObject { ["hwnd"] = 0, ["windowTitle"] = "invalid" },
                    },
                };
            }

            if (method == SmartShareMethods.MiracastStart)
            {
                if (parameters!["selectWindow"] is null)
                {
                    withoutWindow = parameters.DeepClone();
                }
                else
                {
                    withWindow = parameters.DeepClone();
                }
            }

            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        var windows = await gateway.GetMiracastWindowsAsync();
        Assert.Single(windows);
        Assert.Equal(65537UL, windows[0].Hwnd);
        Assert.Equal("Notepad", windows[0].Title);

        await gateway.StartMiracastAsync("tv-1", MiracastProjectionMode.Extend);
        await gateway.StartMiracastAsync("tv-1", MiracastProjectionMode.Window, 65537);

        Assert.Null(withoutWindow!["selectWindow"]);
        Assert.Equal(1, withoutWindow["mode"]!.GetValue<int>());
        Assert.Equal(65537L, withWindow!["selectWindow"]!.GetValue<long>());
        Assert.Equal(2, withWindow["mode"]!.GetValue<int>());
    }

    [Fact]
    public async Task Earphone_NoiseModeSelectsDedicatedMethodAndChecksResultCode()
    {
        string? invoked = null;
        JsonNode? payload = null;
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            invoked = method;
            payload = parameters?.DeepClone();
            return new JsonObject { ["result"] = 100 };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.SetEarphoneNoiseModeAsync(12, EarphoneNoiseMode.Transparency));
        Assert.Equal(SmartShareMethods.EarphoneSetTransparencyMode, invoked);
        Assert.Equal(12, payload!["id"]!.GetValue<int>());

        Assert.True(await gateway.SetEarphoneNoiseModeAsync(12, EarphoneNoiseMode.NoiseCancellation));
        Assert.Equal(SmartShareMethods.EarphoneSetNoiseCancellationMode, invoked);

        Assert.True(await gateway.SetEarphoneNoiseModeAsync(12, EarphoneNoiseMode.Close));
        Assert.Equal(SmartShareMethods.EarphoneSetCloseMode, invoked);
    }

    [Fact]
    public async Task Earphone_RejectsNonPositiveLocalId()
    {
        var (_, backend, gateway) = await CreateAsync();
        await using var backendScope = backend;

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => gateway.ConnectEarphoneAsync(0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => gateway.SetEarphoneNoiseModeAsync(-1, EarphoneNoiseMode.Close));
    }

    [Fact]
    public async Task Earphone_AutoConnectWritesThenReadsBack()
    {
        var enabled = false;
        JsonNode? enablePayload = null;
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            switch (method)
            {
                case SmartShareMethods.EarphoneIsAutoFlowSupported:
                    return new JsonObject { ["support"] = true };
                case SmartShareMethods.EarphoneEnableAutoFlow:
                    enablePayload = parameters?.DeepClone();
                    enabled = parameters!["enable"]!.GetValue<bool>();
                    return new JsonObject { ["ok"] = true };
                case SmartShareMethods.EarphoneIsAutoFlowEnabled:
                    return new JsonObject { ["enable"] = enabled };
                default:
                    return new JsonObject { ["ok"] = true };
            }
        });
        await using var backendScope = backend;

        Assert.True(await gateway.GetEarphoneAutoConnectSupportedAsync(12));
        Assert.False(await gateway.GetEarphoneAutoConnectEnabledAsync(12));
        Assert.True(await gateway.SetEarphoneAutoConnectEnabledAsync(12, true));
        Assert.True(enablePayload!["enable"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Telephone_OperationsUseDeviceId()
    {
        var calls = new List<(string Method, string? DeviceId)>();
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method.StartsWith("smartshare.telephoneCooperation.", StringComparison.Ordinal))
            {
                calls.Add((method, parameters?["deviceId"]?.GetValue<string>()));
            }

            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.AnswerTelephoneAsync("phone-1"));
        Assert.True(await gateway.RejectTelephoneAsync("phone-1"));
        Assert.True(await gateway.HangupTelephoneAsync("phone-1"));
        Assert.True(await gateway.SetTelephoneSilenceAsync("phone-1", true));

        Assert.Equal(
            new[]
            {
                SmartShareMethods.TelephoneAnswer,
                SmartShareMethods.TelephoneReject,
                SmartShareMethods.TelephoneHangup,
                SmartShareMethods.TelephoneSilence,
            },
            calls.Select(c => c.Method).ToArray());
        Assert.All(calls, call => Assert.Equal("phone-1", call.DeviceId));

        await Assert.ThrowsAsync<ArgumentException>(() => gateway.AnswerTelephoneAsync(" "));
    }

    [Fact]
    public async Task Nfc_ReceiveAndRejectAreParameterless()
    {
        var methods = new List<string>();
        var (_, backend, gateway) = await CreateAsync((method, _) =>
        {
            methods.Add(method);
            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.ReceiveNfcTouchFilesAsync());
        Assert.True(await gateway.RejectNfcTouchFilesAsync());
        Assert.Equal(
            new[] { SmartShareMethods.NfcReceiveTouchFiles, SmartShareMethods.NfcRejectTouchFiles },
            methods.Where(m => m.StartsWith("smartshare.nfcShare.", StringComparison.Ordinal)).ToArray());
    }

    [Fact]
    public async Task Cameras_ParsesFacingAndSelectionPayload()
    {
        JsonNode? selectPayload = null;
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method == SmartShareMethods.CameraGetList)
            {
                return new JsonObject
                {
                    ["cameras"] = new JsonArray
                    {
                        new JsonObject { ["cameraId"] = "phone-1_back", ["deviceName"] = "后置", ["cameraType"] = 1 },
                        new JsonObject { ["cameraId"] = "phone-1_front", ["deviceName"] = "前置", ["facing"] = "front" },
                        new JsonObject { ["deviceName"] = "缺 id" },
                    },
                };
            }

            if (method == SmartShareMethods.CameraSelectCombined)
            {
                selectPayload = parameters?.DeepClone();
            }

            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        var cameras = await gateway.GetCamerasAsync();
        Assert.Equal(2, cameras.Count);
        Assert.Equal("back", cameras[0].Facing);
        Assert.Equal("front", cameras[1].Facing);

        Assert.True(await gateway.SelectCombinedCameraAsync("phone-1_back", "back", selected: true, reset: false));
        Assert.Equal("phone-1_back", selectPayload!["cameraId"]!.GetValue<string>());
        Assert.True(selectPayload["isSelected"]!.GetValue<bool>());
        Assert.False(selectPayload["isReset"]!.GetValue<bool>());
    }

    [Fact]
    public async Task BatteryLevel_AcceptsObjectAndRawNumber()
    {
        var (_, backend, gateway) = await CreateAsync((_, _) => new JsonObject { ["batteryLevel"] = 76 });
        await using var backendScope = backend;
        Assert.Equal(76, await gateway.GetBatteryLevelAsync("phone-1"));

        var (_, rawBackend, rawGateway) = await CreateAsync((_, _) => JsonValue.Create(88));
        await using var rawScope = rawBackend;
        Assert.Equal(88, await rawGateway.GetBatteryLevelAsync("phone-1"));
    }

    [Fact]
    public async Task AutoConnectCar_UsesStateField()
    {
        var (_, backend, gateway) = await CreateAsync((method, _) => method == SmartShareMethods.NetCollabGetAutoConnectCar
            ? new JsonObject { ["state"] = true }
            : new JsonObject { ["ok"] = true });
        await using var backendScope = backend;

        Assert.True(await gateway.GetAutoConnectCarAsync());
        Assert.True(await gateway.SetAutoConnectCarAsync(false));
    }

    [Fact]
    public async Task NetCollab_UsesConnectWithModeOnlyWhenModeProvided()
    {
        var methods = new List<string>();
        var (_, backend, gateway) = await CreateAsync((method, _) =>
        {
            methods.Add(method);
            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.ConnectNetCollabAsync("phone-1"));
        Assert.True(await gateway.ConnectNetCollabAsync("phone-1", mode: 2));

        Assert.Equal(
            new[] { SmartShareMethods.NetCollabConnect, SmartShareMethods.NetCollabConnectWithMode },
            methods.Where(m => m.StartsWith("smartshare.netcollab.", StringComparison.Ordinal)).ToArray());
    }

    [Fact]
    public async Task PinAndMiracastDriver_PayloadShapesMatchNative()
    {
        JsonNode? pin = null;
        JsonNode? driver = null;
        var (_, backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method == SmartShareMethods.SetDevicePinned)
            {
                pin = parameters?.DeepClone();
            }

            if (method == SmartShareMethods.MiracastUpdateDriver)
            {
                driver = parameters?.DeepClone();
            }

            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.SetPinnedAsync("phone-1", pinned: false));
        Assert.Equal("phone-1", pin!["deviceId"]!.GetValue<string>());
        Assert.False(pin["pinned"]!.GetValue<bool>());

        Assert.True(await gateway.UpdateMiracastDriverAsync("phone-1", cancel: true));
        Assert.Equal("phone-1", driver!["idhash"]!.GetValue<string>());
        Assert.True(driver["cancel"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("""{"features":[{"batteryLevel":true},{"ringDevice":true}]}""")]
    [InlineData("""{"features":[3]}""")]
    [InlineData("""{"features":"mirror"}""")]
    public void ParseFeatures_AcceptsAllNativeShapes(string json)
    {
        var device = SmartShareJson.ParseDevice(JsonNode.Parse(json)!.AsObject());
        Assert.True(device.HasFeature(SmartShareFeatures.Mirror) || device.HasFeature(SmartShareFeatures.RingDevice));
        Assert.NotEqual(SmartShareFeatures.None, device.Features);
    }

    [Fact]
    public void ParseFeatures_ObjectMapOnlyCountsTrueValues()
    {
        var device = SmartShareJson.ParseDevice(new JsonObject
        {
            ["features"] = new JsonObject
            {
                ["batteryLevel"] = true,
                ["ringDevice"] = false,
                ["padShare"] = true,
            },
        });

        Assert.Equal(SmartShareFeatures.BatteryLevel | SmartShareFeatures.PadShare, device.Features);
        Assert.False(device.HasFeature(SmartShareFeatures.RingDevice));
    }

    [Fact]
    public void Unwrap_AcceptsCodeDataMessageEnvelope()
    {
        var payload = new JsonObject
        {
            ["result"] = new JsonObject
            {
                ["code"] = 0,
                ["message"] = string.Empty,
                ["data"] = new JsonObject
                {
                    ["devices"] = new JsonArray
                    {
                        new JsonObject { ["idhash"] = "x", ["name"] = "Phone", ["source"] = "padshare" },
                    },
                },
            },
        };

        var devices = SmartShareJson.ParseDevices(payload);

        Assert.Single(devices);
        Assert.Equal("x", devices[0].IdHash);
        Assert.Equal(SmartShareDeviceKind.Pad, devices[0].Kind);
    }

    [Fact]
    public void Unwrap_IgnoresEnvelopeWithNonZeroCode()
    {
        var payload = new JsonObject
        {
            ["code"] = 5,
            ["message"] = "failed",
            ["data"] = new JsonObject { ["devices"] = new JsonArray() },
        };

        var devices = SmartShareJson.ParseDevices(payload);

        Assert.Empty(devices);
    }

    [Fact]
    public void ResolveFacing_AndKindFallbacks()
    {
        Assert.Equal("back", SmartShareJson.ResolveFacing("id_back"));
        Assert.Equal("front", SmartShareJson.ResolveFacing("id_front"));
        Assert.Equal(string.Empty, SmartShareJson.ResolveFacing("id"));

        Assert.Equal(SmartShareDeviceKind.Tv, SmartShareJson.ParseDevice(new JsonObject { ["name"] = "客厅电视" }).Kind);
        Assert.Equal(SmartShareDeviceKind.Pad, SmartShareJson.ParseDevice(new JsonObject { ["modelName"] = "Tablet" }).Kind);
        Assert.Equal(SmartShareDeviceKind.Phone, SmartShareJson.ParseDevice(new JsonObject { ["name"] = "Xiaomi 15" }).Kind);
    }
}
