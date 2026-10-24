using MiHome.Devices;
using MiHome.Spec;
using Xunit;

namespace MiHome.Tests;

/// <summary>miio2miot 适配层：数据继承、读写转换、模板驱动的命令。</summary>
public class Miio2MiotTests
{
    private const string PlugSpecJson = """
    {
      "type": "urn:miot-spec-v2:device:plug:0000A002:test:1",
      "description": "Test Plug",
      "services": [
        {
          "iid": 2,
          "type": "urn:miot-spec-v2:service:switch:0000780A:test:1",
          "description": "Switch",
          "properties": [
            {
              "iid": 1,
              "type": "urn:miot-spec-v2:property:on:00000006:test:1",
              "description": "Switch Status",
              "format": "bool",
              "access": ["read", "write"]
            },
            {
              "iid": 2,
              "type": "urn:miot-spec-v2:property:temperature:00000020:test:1",
              "description": "Temperature",
              "format": "float",
              "access": ["read"],
              "value-range": [0, 100, 0.1]
            }
          ],
          "actions": [
            {
              "iid": 1,
              "type": "urn:miot-spec-v2:action:toggle:00002803:test:1",
              "description": "Toggle",
              "in": [],
              "out": []
            }
          ]
        }
      ]
    }
    """;

    private static MiotSpec Spec() => MiotSpec.Parse(PlugSpecJson);

    [Fact]
    public void Registry_ResolvesAliasToSameConfig()
    {
        var alias = Miio2MiotRegistry.Get("090615.switch.switch01");
        var target = Miio2MiotRegistry.Get("090615.switch.xswitch01");

        Assert.NotNull(alias);
        Assert.NotNull(target);
        Assert.Equal(target!.Specs.Keys.OrderBy(x => x), alias!.Specs.Keys.OrderBy(x => x));
        Assert.Equal("power1", alias.Specs["prop.2.1"].Prop);
    }

    [Fact]
    public void Registry_MergesExtendedModelSpecs()
    {
        var child = Miio2MiotRegistry.Get("090615.switch.xswitch02");

        Assert.NotNull(child);
        Assert.True(child!.WithoutProps, "without_props 应从父配置继承");
        Assert.True(child.IgnoreResult, "ignore_result 应从父配置继承");
        Assert.Equal("power1", child.Specs["prop.2.1"].Prop);
        Assert.Equal("power2", child.Specs["prop.3.1"].Prop);
        Assert.Equal(3, child.Commands.Count);
    }

    [Fact]
    public void Adapter_CollectsPropsFromSpecsAndConfig()
    {
        var adapter = new Miio2Miot(Miio2MiotRegistry.Get("chuangmi.plug.v1")!);

        Assert.Equal(new[] { "on", "temperature", "usb_on", "wifi_led" }, adapter.MiioProps);
        Assert.Null(Miio2MiotRegistry.Get("no.such.model"));
    }

    [Fact]
    public async Task ReadMiioProps_RunsCommandsAndMapsValues()
    {
        var adapter = new Miio2Miot(Miio2MiotRegistry.Get("090615.switch.xswitch02")!);
        var transport = new FakeTransport
        {
            Responder = (method, parameters) => method == "get_prop" && parameters.Count > 1
                ? new List<object?> { "on", "off", 1L }
                : method == "get_prop" && parameters[0]?.ToString() == "switchname1"
                    ? new List<object?> { "kitchen" }
                    : new List<object?> { "living" },
        };

        var values = await adapter.ReadMiioPropsAsync(transport);

        // without_props 继承自父配置：不发 get_prop(所有属性)，只跑 miio_commands
        Assert.DoesNotContain(transport.Calls, c => c.Method == "get_prop" && c.Parameters.Count == 0);
        Assert.Equal("on", values["power1"]);
        Assert.Equal("off", values["power2"]);
        Assert.Equal(1L, values["led"]);
        Assert.Equal("kitchen", values["name1"]);
        Assert.Equal("living", values["name2"]);
    }

    [Fact]
    public void MapProperties_AppliesOnOffFormat()
    {
        var adapter = new Miio2Miot(Miio2MiotRegistry.Get("qmi.powerstrip.v1")!, Spec());
        adapter.SetPropValues(new Dictionary<string, object?> { ["power"] = "on" });

        var mapped = adapter.MapProperties(new[] { "prop.2.1" });

        var property = Assert.Single(mapped);
        Assert.Equal(2, property.Siid);
        Assert.Equal(1, property.Piid);
        Assert.Equal(true, property.Value);
        Assert.Equal(0, property.Code);
    }

    [Fact]
    public void BuildSetCommand_UsesOnOffFormatReversed()
    {
        var adapter = new Miio2Miot(Miio2MiotRegistry.Get("qmi.powerstrip.v1")!, Spec());

        var plan = adapter.BuildSetCommand(2, 1, true);

        Assert.NotNull(plan);
        Assert.Equal("set_power", plan!.Method);
        Assert.Equal(new object?[] { "on" }, plan.Parameters.ToArray());
    }

    [Fact]
    public void BuildSetCommand_UsesSetTemplateDict()
    {
        var adapter = new Miio2Miot(Miio2MiotRegistry.Get("chuangmi.plug.v1")!, Spec());

        Assert.Equal("set_on", adapter.BuildSetCommand(2, 1, 1)!.Method);
        Assert.Equal("set_off", adapter.BuildSetCommand(2, 1, 0)!.Method);
        Assert.Equal("set_usb_on", adapter.BuildSetCommand(3, 1, 1)!.Method);
    }

    [Fact]
    public void BuildSetCommand_ReturnsNullWhenNoSetter()
    {
        var adapter = new Miio2Miot(Miio2MiotRegistry.Get("chuangmi.plug.v1")!, Spec());
        // prop.2.101 只有 prop 没有 setter
        Assert.Null(adapter.BuildSetCommand(2, 101, 20));
    }

    [Fact]
    public void IsSuccess_MatchesOkListOrIgnoreResult()
    {
        var strict = new Miio2Miot(Miio2MiotRegistry.Get("qmi.powerstrip.v1")!);
        var plan = new MiioCommandPlan("prop.2.1", "set_power", new object?[] { "on" });

        Assert.True(strict.IsSuccess(plan, new List<object?> { "ok" }));
        Assert.False(strict.IsSuccess(plan, new List<object?> { "error" }));
        Assert.False(strict.IsSuccess(plan, new List<object?>()));

        var lenient = new Miio2Miot(Miio2MiotRegistry.Get("090615.switch.xswitch01")!);
        Assert.True(lenient.Config.IgnoreResult);
        Assert.True(lenient.IsSuccess(plan, new List<object?>() ));
    }

    [Fact]
    public async Task SetProperty_SendsCommandAndAppliesCallback()
    {
        var adapter = new Miio2Miot(Miio2MiotRegistry.Get("090615.switch.xswitch01")!);
        adapter.SetPropValues(new Dictionary<string, object?> { ["power1"] = "off" });
        var transport = new FakeTransport { Responder = (_, _) => new List<object?> { "ok" } };

        var result = await adapter.SetPropertyAsync(transport, 2, 1, 1L);

        Assert.NotNull(result);
        Assert.True(result!.Ok);
        Assert.Equal(2, result.Siid);
        Assert.Equal(1, result.Piid);
        var call = Assert.Single(transport.Calls);
        Assert.Equal("SetSwitch1", call.Method);
        Assert.Equal(new object?[] { 1L }, call.Parameters.ToArray());
    }

    [Fact]
    public async Task SetProperty_AppliesSetCallbackOnSuccess()
    {
        const string gatewaySpec = """
        {
          "type": "urn:miot-spec-v2:device:gateway:0000A019:test:1",
          "description": "Gateway",
          "services": [
            {
              "iid": 4,
              "type": "urn:miot-spec-v2:service:indicator-light:00007801:test:1",
              "description": "Indicator Light",
              "properties": [
                {
                  "iid": 1,
                  "type": "urn:miot-spec-v2:property:on:00000006:test:1",
                  "description": "Switch Status",
                  "format": "bool",
                  "access": ["read", "write"]
                }
              ]
            }
          ]
        }
        """;

        var adapter = new Miio2Miot(Miio2MiotRegistry.Get("lumi.gateway.v3")!, MiotSpec.Parse(gatewaySpec));
        adapter.SetPropValues(new Dictionary<string, object?> { ["rgb"] = 0L });
        var transport = new FakeTransport { Responder = (_, _) => new List<object?> { "ok" } };

        var result = await adapter.SetPropertyAsync(transport, 4, 1, true);

        Assert.True(result!.Ok);
        var call = Assert.Single(transport.Calls);
        Assert.Equal("set_rgb", call.Method);
        Assert.Equal(new object?[] { 1694498815L }, call.Parameters.ToArray());
        // set_callback_via_param_index(0) 会把参数第 0 项写回 props.rgb
        Assert.Equal(1694498815L, adapter.MiioPropValues["rgb"]);
    }

    [Fact]
    public void EntityAttrs_ReadsConfiguredProps()
    {
        var config = Miio2MiotRegistry.Get("090615.switch.xswitch01")!;
        Assert.Empty(config.EntityAttrs);

        // 手工塞一个值验证 getter 行为
        var adapter = new Miio2Miot(config);
        adapter.SetPropValues(new Dictionary<string, object?> { ["power1"] = "on", ["led"] = 1L });
        Assert.Equal(new object?[] { "on" }, adapter.GetOnlyMiioProps(new[] { "power1" }).ToArray());
    }

    [Fact]
    public void MiioPropKey_ParsesPropertyAndAction()
    {
        Assert.True(MiioPropKey.TryParse("prop.2.1", out var isAction, out var siid, out var iid));
        Assert.False(isAction);
        Assert.Equal(2, siid);
        Assert.Equal(1, iid);

        Assert.True(MiioPropKey.TryParse("action.2.6", out isAction, out siid, out iid));
        Assert.True(isAction);
        Assert.Equal(6, iid);

        Assert.False(MiioPropKey.TryParse("prop.2", out _, out _, out _));
        Assert.Equal("prop.3.2", MiioPropKey.ForProperty(3, 2));
    }

    private sealed class FakeTransport : IMiioTransport
    {
        public List<(string Method, IReadOnlyList<object?> Parameters)> Calls { get; } = new();

        public Func<string, IReadOnlyList<object?>, object?>? Responder { get; init; }

        public Dictionary<string, object?> Props { get; } = new(StringComparer.Ordinal);

        public Task<IReadOnlyList<object?>> GetMiioPropsAsync(
            IReadOnlyList<string> properties,
            int? maxProperties = null,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(("get_prop", properties));
            IReadOnlyList<object?> values = properties
                .Select(p => Props.TryGetValue(p, out var v) ? v : (object?)null)
                .ToList();
            return Task.FromResult(values);
        }

        public Task<object?> SendMiioCommandAsync(
            string method,
            IReadOnlyList<object?> parameters,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((method, parameters));
            return Task.FromResult(Responder?.Invoke(method, parameters));
        }
    }
}
