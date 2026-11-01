using System.Text.Json.Nodes;
using MiHome.Interconnect.SmartShare;
using MiHome.Interconnect.SmartShare.Mock;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 显示规格 / 省电同步测试：<c>system.display.getSettings</code> 负载解析（字段名来自宿主字符串表，
/// B 级）、<c>setResolution</code>/<c>setScale</code> 参数形状、<c>openDisplaySettings</code>（A 级无参数）、
/// <c>power.setBatteryPowerSaveMode</code>（A 级 <c>powerSaveMode</c>）。
/// </summary>
public class SmartShareDisplayTests
{
    private static async Task<(SmartShareBackend Backend, SmartShareGateway Gateway)> CreateAsync(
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
        return (backend, new SmartShareGateway(backend));
    }

    [Fact]
    public void ParseSettings_MapsHostFieldNames()
    {
        var payload = (JsonObject)JsonNode.Parse(
            """
            {"monitorId":"MON-1",
             "current":{"width":2560,"height":1600,"frequency":60},
             "resolutions":[
               {"width":1920,"height":1080,"frequency":60},
               {"width":"2560","height":"1600","frequency":"120"},
               {"width":0,"height":1080}
             ],
             "scalePercent":150,
             "scaleOptions":[100,125,150,175]}
            """)!;

        var settings = DisplayProtocol.ParseSettings(payload);

        Assert.Equal("MON-1", settings.MonitorId);
        Assert.Equal(2560, settings.Current!.Width);
        Assert.Equal(1600, settings.Current.Height);
        Assert.Equal(60, settings.Current.Frequency);
        Assert.True(settings.HasResolutions);
        Assert.Equal(2, settings.Resolutions.Count);
        Assert.Equal("1920 × 1080 @ 60Hz", settings.Resolutions[0].DisplayText);
        Assert.Equal(120, settings.Resolutions[1].Frequency);
        Assert.Equal(150, settings.ScalePercent);
        Assert.Equal([100, 125, 150, 175], settings.ScaleOptions);
    }

    [Fact]
    public void ParseSettings_ReturnsEmptyWhenHostHasNoDisplayInfo()
    {
        var settings = DisplayProtocol.ParseSettings(new JsonObject { ["ok"] = true });

        Assert.Equal(string.Empty, settings.MonitorId);
        Assert.Null(settings.Current);
        Assert.Empty(settings.Resolutions);
        Assert.Empty(settings.ScaleOptions);
        Assert.Null(settings.ScalePercent);
        Assert.False(settings.HasResolutions);
    }

    [Fact]
    public void ParseResolution_RejectsInvalidSize()
    {
        Assert.Null(DisplayProtocol.ParseResolution(JsonValue.Create(1)));
        Assert.Null(DisplayProtocol.ParseResolution((JsonObject)JsonNode.Parse("""{"height":1080}""")!));
        Assert.Null(DisplayProtocol.ParseResolution((JsonObject)JsonNode.Parse("""{"width":1920,"height":0}""")!));

        var resolution = DisplayProtocol.ParseResolution((JsonObject)JsonNode.Parse("""{"width":1920,"height":1080}""")!);
        Assert.NotNull(resolution);
        Assert.Null(resolution!.Frequency);
        Assert.Equal("1920 × 1080", resolution.DisplayText);
    }

    [Fact]
    public void ParseScaleOptions_SkipsInvalidEntries()
    {
        var options = DisplayProtocol.ParseScaleOptions(
            (JsonArray)JsonNode.Parse("""[100,"125",0,-10,"abc"]""")!);

        Assert.Equal([100, 125], options);
    }

    [Fact]
    public async Task GetDisplaySettings_InvokesWithoutParameters()
    {
        var calls = new List<(string Method, JsonNode? Parameters)>();
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            calls.Add((method, parameters?.DeepClone()));
            return method == SmartShareMethods.SystemDisplayGetSettings
                ? new JsonObject
                {
                    ["current"] = new JsonObject { ["width"] = 1920, ["height"] = 1080, ["frequency"] = 60 },
                    ["resolutions"] = new JsonArray { new JsonObject { ["width"] = 1920, ["height"] = 1080 } },
                    ["scalePercent"] = 125,
                    ["scaleOptions"] = new JsonArray { 100, 125 },
                }
                : new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        calls.Clear();
        var settings = await gateway.GetDisplaySettingsAsync();

        Assert.Equal(SmartShareMethods.SystemDisplayGetSettings, calls[0].Method);
        Assert.Empty(calls[0].Parameters!.AsObject());
        Assert.Equal(1920, settings.Current!.Width);
        Assert.Single(settings.Resolutions);
        Assert.Equal(125, settings.ScalePercent);
        Assert.Equal(2, settings.ScaleOptions.Count);
    }

    [Fact]
    public async Task SetDisplayResolution_SendsWidthHeightAndOptionalFrequency()
    {
        JsonNode? captured = null;
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method == SmartShareMethods.SystemDisplaySetResolution)
            {
                captured = parameters?.DeepClone();
            }

            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.SetDisplayResolutionAsync(2560, 1600));
        Assert.Equal("2560", captured!["width"]!.ToString());
        Assert.Equal("1600", captured["height"]!.ToString());
        Assert.Null(captured["frequency"]);

        Assert.True(await gateway.SetDisplayResolutionAsync(1920, 1080, frequency: 120));
        Assert.Equal("120", captured!["frequency"]!.ToString());
    }

    [Fact]
    public async Task SetDisplayResolution_RejectsNonPositiveSize()
    {
        var (backend, gateway) = await CreateAsync();
        await using var backendScope = backend;

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => gateway.SetDisplayResolutionAsync(0, 1080));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => gateway.SetDisplayResolutionAsync(1920, -1));
    }

    [Fact]
    public async Task SetDisplayScale_SendsScalePercent()
    {
        JsonNode? captured = null;
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method == SmartShareMethods.SystemDisplaySetScale)
            {
                captured = parameters?.DeepClone();
            }

            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.SetDisplayScaleAsync(150));
        Assert.Equal("150", captured!["scalePercent"]!.ToString());

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => gateway.SetDisplayScaleAsync(0));
    }

    [Fact]
    public async Task OpenDisplaySettings_InvokesWithoutParameters()
    {
        var calls = new List<(string Method, JsonNode? Parameters)>();
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            calls.Add((method, parameters?.DeepClone()));
            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        calls.Clear();
        Assert.True(await gateway.OpenDisplaySettingsAsync());

        Assert.Equal(SmartShareMethods.SystemOpenDisplaySettings, calls[0].Method);
        Assert.Empty(calls[0].Parameters!.AsObject());
    }

    [Fact]
    public async Task PowerSaveModes_SendPowerSaveModeField()
    {
        var calls = new List<(string Method, JsonNode? Parameters)>();
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            calls.Add((method, parameters?.DeepClone()));
            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        calls.Clear();
        Assert.True(await gateway.SetBatteryPowerSaveModeAsync(false));
        Assert.True(await gateway.SetPowerSaveModeAsync(true));

        Assert.Equal(SmartShareMethods.PowerSetBatteryPowerSaveMode, calls[0].Method);
        Assert.False(calls[0].Parameters!["powerSaveMode"]!.GetValue<bool>());
        Assert.Equal(SmartShareMethods.PowerSetPowerSaveMode, calls[1].Method);
        Assert.True(calls[1].Parameters!["powerSaveMode"]!.GetValue<bool>());
    }
}
