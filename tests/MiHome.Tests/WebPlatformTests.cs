using System.Text.Json;
using MiHome.Cloud;
using MiHome.Cloud.Models;
using MiHome.Devices;
using MiHome.Spec;
using MiHome.Web;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 管理平台的纯逻辑测试：规格 → 控件映射、规则比较、设备自定义持久化、演示数据。
/// 不涉及网络与凭据，因此可以稳定跑在 CI 里。
/// </summary>
public sealed class WebPlatformTests
{
    // ------------------------------------------------------------ 控件映射

    [Fact]
    public void KindOf_Bool_IsSwitch()
    {
        var spec = DemoHome.Create()[0].Spec;
        var property = spec.GetProperty("on");

        Assert.NotNull(property);
        Assert.Equal("switch", ControlModel.KindOf(property!));
    }

    [Fact]
    public void KindOf_RangedNumber_IsRange()
    {
        var spec = DemoHome.Create()[0].Spec;
        Assert.Equal("range", ControlModel.KindOf(spec.GetProperty("brightness")!));
        Assert.Equal("range", ControlModel.KindOf(spec.GetProperty("color-temperature")!));
    }

    [Fact]
    public void KindOf_ValueList_IsEnum()
    {
        var spec = DemoHome.Create()[0].Spec;
        var mode = spec.GetProperty("mode");

        Assert.NotNull(mode);
        Assert.Equal("enum", ControlModel.KindOf(mode!));
        Assert.Equal(3, mode!.ValueList.Count);
    }

    [Fact]
    public void KindOf_ColorProperty_IsColor()
    {
        var spec = DemoHome.Create()[0].Spec;
        var color = spec.GetProperty("color");

        Assert.NotNull(color);
        Assert.Equal("color", ControlModel.KindOf(color!));
        Assert.True(ControlModel.IsColor(color!, out var max));
        Assert.Equal(16_777_215, max);
    }

    [Fact]
    public void KindOf_ReadOnlySensor_IsNotWritableControl()
    {
        var sensor = DemoHome.Create().First(d => d.Info.Did == "demo-ht").Spec;
        var temperature = sensor.GetProperty("temperature")!;

        var dto = ControlModel.BuildProperty(temperature, 23.4, isPrimaryService: false);

        Assert.Equal("readonly", dto.Kind);
        Assert.False(dto.Writable);
        Assert.Equal("°C", dto.Unit);
        Assert.Equal(23.4, dto.Value);
    }

    [Theory]
    [InlineData("urn:miot-spec-v2:device:light:0000A001:yeelink-lamp4:1", null, "light")]
    [InlineData("urn:miot-spec-v2:device:sensor-ht:0000A00B:miaomiaoce-t2:1", null, "sensor-ht")]
    [InlineData(null, "yeelink.light.strip2", "light")]
    [InlineData(null, "chuangmi.plug.212a01", "switch")]
    [InlineData(null, "honyar.curtain.ha03", "curtain")]
    [InlineData(null, "unknown.model", "unknown")]
    public void Category_ComesFromSpecUrnOrModel(string? specType, string? model, string expected)
        => Assert.Equal(expected, ControlModel.Category(specType, model));

    [Fact]
    public void BuildPanel_GroupsServices_AndHidesDeviceInformation()
    {
        var (info, spec) = DemoHome.Create().First(d => d.Info.Did == "demo-plug");
        using var api = new MijiaApiClient(new MijiaApiOptions
        {
            AuthFilePath = Path.Combine(Path.GetTempPath(), "mihome-tests", Guid.NewGuid().ToString("n") + ".json"),
        });

        var device = MijiaDevice.From(api, info, spec, TimeSpan.Zero);
        var values = new Dictionary<string, object?>
        {
            ["2.1"] = true,
            ["2.2"] = 12.4,
        };

        var panel = ControlModel.BuildPanel(device, new DeviceCustomization { Alias = "书桌插座", Room = "书房" }, values, "LanMiio", null);

        Assert.Equal("书桌插座", panel.DisplayName);
        Assert.Equal("书房", panel.Room);
        Assert.Equal("outlet", panel.Category);
        Assert.Equal("LanMiio", panel.LastChannel);
        Assert.Equal(2, panel.Services.Count);
        Assert.Equal(2, panel.Services[0].Properties.Count);
        Assert.Equal(true, panel.Services[0].Properties[0].Value);
        Assert.Contains(panel.Sensors, s => s.Name == "electrical-power");
    }

    [Fact]
    public void BuildPanel_AppliesCustomName_AndKeepsOriginal()
    {
        var (info, spec) = DemoHome.Create()[0];
        using var api = new MijiaApiClient(new MijiaApiOptions
        {
            AuthFilePath = Path.Combine(Path.GetTempPath(), "mihome-tests", Guid.NewGuid().ToString("n") + ".json"),
        });

        var device = MijiaDevice.From(api, info, spec, TimeSpan.Zero);
        var panel = ControlModel.BuildPanel(device, new DeviceCustomization { Alias = "客厅顶灯" }, new Dictionary<string, object?>(), null, null);

        Assert.Equal("客厅顶灯", panel.DisplayName);
        Assert.Equal("客厅主灯", panel.Name);
    }

    [Fact]
    public void SelectReadable_PrefersOn_AndSkipsHiddenServices()
    {
        var spec = DemoHome.Create()[0].Spec;
        var props = ControlModel.SelectReadable(spec);

        Assert.Equal("on", props[0].Name);
        Assert.DoesNotContain(props, p => p.Name == "manufacturer");
        Assert.All(props, p => Assert.True(p.Readable));
    }

    // ------------------------------------------------------------ 规则比较

    [Theory]
    [InlineData("eq", 30, true)]
    [InlineData("eq", 31, false)]
    [InlineData("ne", 31, true)]
    [InlineData("gt", 29, true)]
    [InlineData("gt", 30, false)]
    [InlineData("gte", 30, true)]
    [InlineData("lt", 31, true)]
    [InlineData("lte", 30, true)]
    [InlineData("lte", 29, false)]
    public void Matches_NumericOperators(string op, double expected, bool result)
        => Assert.Equal(result, RuleEngine.Matches(30, op, JsonSerializer.SerializeToElement(expected)));

    [Fact]
    public void Matches_BoolAndString()
    {
        Assert.True(RuleEngine.Matches(true, "eq", JsonSerializer.SerializeToElement(true)));
        Assert.False(RuleEngine.Matches(true, "eq", JsonSerializer.SerializeToElement(false)));
        Assert.True(RuleEngine.Matches("on", "eq", JsonSerializer.SerializeToElement("ON")));
        Assert.True(RuleEngine.Matches(1, "eq", JsonSerializer.SerializeToElement(true)));
    }

    [Fact]
    public void Matches_ChangedAlwaysTrue_AndNullTargetFalse()
    {
        Assert.True(RuleEngine.Matches(null, "changed", null));
        Assert.False(RuleEngine.Matches(1, "eq", null));
    }

    [Fact]
    public void Matches_NonNumericComparisonIsFalse()
        => Assert.False(RuleEngine.Matches("abc", "gt", JsonSerializer.SerializeToElement(1)));

    // ------------------------------------------------------------ 自定义配置

    [Fact]
    public void CustomizationStore_RoundTrips()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mihome-tests", Guid.NewGuid().ToString("n"));
        try
        {
            var store = new CustomizationStore(directory);
            store.Update("did-1", item =>
            {
                item.Alias = "客厅灯";
                item.Room = "客厅";
                item.Favorite = true;
            });

            var reloaded = new CustomizationStore(directory);
            var item = reloaded.Get("did-1");

            Assert.Equal("客厅灯", item.Alias);
            Assert.Equal("客厅", item.Room);
            Assert.True(item.Favorite);
            Assert.Contains("客厅", reloaded.Snapshot.Rooms);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void CustomizationStore_BlankAliasBecomesNull()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mihome-tests", Guid.NewGuid().ToString("n"));
        try
        {
            var store = new CustomizationStore(directory);
            store.Update("did-1", item => item.Alias = "临时");
            store.Update("did-1", item => item.Alias = "   ");

            Assert.Null(store.Get("did-1").Alias);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    // ------------------------------------------------------------ 演示数据

    [Fact]
    public void DemoHome_ProvidesParsableSpecs()
    {
        var devices = DemoHome.Create();

        Assert.Equal(6, devices.Count);
        Assert.All(devices, d =>
        {
            Assert.False(string.IsNullOrEmpty(d.Info.Did));
            Assert.False(string.IsNullOrEmpty(d.Info.EffectiveSpecType));
            Assert.NotEmpty(d.Spec.Properties);
            Assert.NotEmpty(d.Spec.Services);
        });
    }

    [Fact]
    public void DemoHome_CurtainExposesMotorControlEnum()
    {
        var curtain = DemoHome.Create().First(d => d.Info.Did == "demo-curtain").Spec;
        var motor = curtain.GetProperty("motor-control");

        Assert.NotNull(motor);
        Assert.True(motor!.Writable);
        Assert.Equal(3, motor.ValueList.Count);
        Assert.Equal("停止", motor.ValueList[0].Display);
    }

    // ------------------------------------------------------------ 参数解析

    [Fact]
    public void StartupOptions_ParsesFlags()
    {
        var options = StartupOptions.Parse(new[]
        {
            "--demo", "--listen", "http://0.0.0.0:9000", "--auth", "D:\\x\\auth.json", "--no-lan", "-v",
        });

        Assert.True(options.Options.Demo);
        Assert.Equal("http://0.0.0.0:9000", options.Options.Listen);
        Assert.Equal("D:\\x\\auth.json", options.Options.AuthFile);
        Assert.False(options.Options.EnableLan);
        Assert.True(options.Options.Verbose);
        Assert.True(options.Options.EnableCentral);
    }

    [Fact]
    public void StartupOptions_HelpFlag()
    {
        var options = StartupOptions.Parse(new[] { "--help" });
        Assert.True(options.ShowHelp);
    }

    [Fact]
    public void StartupOptions_DefaultsToLoopback()
    {
        var options = StartupOptions.Parse(Array.Empty<string>());
        Assert.Equal("http://127.0.0.1:5080", options.Options.Listen);
        Assert.False(options.Options.Demo);
    }
}
