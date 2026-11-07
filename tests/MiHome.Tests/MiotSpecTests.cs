using System.Text.Json.Nodes;
using MiHome.Spec;
using Xunit;

namespace MiHome.Tests;

/// <summary>MIoT-Spec 解析与取值校验测试。</summary>
public class MiotSpecTests
{
    private static MiotSpec Load() => MiotSpec.Parse(JsonNode.Parse(Fixtures.LampSpec)!);

    [Fact]
    public void Parse_ReadsMetadata()
    {
        var spec = Load();

        Assert.Equal("urn:miot-spec-v2:device:light:0000A001:yeelink-lamp4:1", spec.Type);
        Assert.Equal("米家台灯", spec.Description);
        Assert.Equal(2, spec.Services.Count);
        Assert.Equal(6, spec.Properties.Count);
        Assert.Single(spec.Actions);
        Assert.Equal("device-information", spec.DeviceInformation!.Name);
    }

    [Fact]
    public void GetProperty_BySiidPiid_AndName()
    {
        var spec = Load();

        var on = spec.GetProperty(2, 1);
        Assert.NotNull(on);
        Assert.Equal("on", on!.Name);
        Assert.Equal("开关", on.Description);
        Assert.Equal(MiotFormat.Bool, on.Format);
        Assert.True(on.Readable);
        Assert.True(on.Writable);
        Assert.True(on.Access.HasFlag(MiotAccess.Notify));

        Assert.Same(on, spec.GetProperty("on"));
        Assert.Same(on, spec.GetProperty("light.on"));

        var brightness = spec.GetProperty("brightness")!;
        Assert.Equal(MiotFormat.UInt, brightness.Format);
        Assert.Equal(new MiotValueRange(1, 100, 1), brightness.ValueRange);
        Assert.Equal("percentage", brightness.Unit);
    }

    [Fact]
    public void GetProperty_SupportsUnderscoreAlias()
    {
        var spec = Load();
        Assert.Equal("color-temperature", spec.GetProperty("color_temperature")!.Name);
        Assert.Equal("color-temperature", spec.GetProperty("light.color_temperature")!.Name);
        Assert.Contains("color_temperature", spec.PropertiesByName.Keys);
    }

    [Fact]
    public void ValueList_IsParsedWithChineseDescription()
    {
        var mode = Load().GetProperty("mode")!;

        Assert.Equal(2, mode.ValueList.Count);
        Assert.Equal(0L, mode.ValueList[0].Value);
        Assert.Equal("reading", mode.ValueList[1].Description);
        Assert.Equal("reading", mode.ValueList[1].Description);
        Assert.Equal("阅读", mode.ValueList[1].Display);
    }

    [Fact]
    public void GetAction_ByName()
    {
        var spec = Load();
        var action = spec.GetAction("toggle");

        Assert.NotNull(action);
        Assert.Equal(2, action!.Service.Iid);
        Assert.Equal(1, action.Iid);
        Assert.Empty(action.In);
        Assert.Same(action, spec.GetAction(2, 1));
        Assert.Same(action, spec.GetAction("light.toggle"));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData("true", true)]
    [InlineData("FALSE", false)]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData(1L, true)]
    public void Validate_BoolCoercion(object input, bool expected)
    {
        var on = Load().GetProperty("on")!;
        Assert.Equal(expected, on.Validate(input));
    }

    [Fact]
    public void Validate_RejectsInvalidBool()
    {
        var on = Load().GetProperty("on")!;
        Assert.Throws<ArgumentException>(() => on.Validate(2));
        Assert.Throws<ArgumentException>(() => on.Validate("yes"));
    }

    [Theory]
    [InlineData(50, 50L)]
    [InlineData("80", 80L)]
    public void Validate_IntegerInRange(object input, long expected)
    {
        var brightness = Load().GetProperty("brightness")!;
        Assert.Equal(expected, brightness.Validate(input));
    }

    [Fact]
    public void Validate_RejectsOutOfRange()
    {
        var brightness = Load().GetProperty("brightness")!;
        var error = Assert.Throws<ArgumentException>(() => brightness.Validate(150));
        Assert.Contains("超出数值范围", error.Message);

        Assert.Throws<ArgumentException>(() => brightness.Validate(0));
    }

    [Fact]
    public void Validate_RejectsUnknownEnumValue()
    {
        var mode = Load().GetProperty("mode")!;
        Assert.Equal(1L, mode.Validate(1));
        var error = Assert.Throws<ArgumentException>(() => mode.Validate(9));
        Assert.Contains("请使用其中之一", error.Message);
    }

    [Fact]
    public void Validate_RejectsWriteToReadOnlySemantics()
    {
        var firmware = Load().GetProperty("firmware-revision")!;
        Assert.True(firmware.Readable);
        Assert.False(firmware.Writable);
        Assert.Equal("1.0.0_001", firmware.Validate("1.0.0_001"));
    }

    [Fact]
    public void Validate_FloatStep()
    {
        var spec = MiotSpec.Parse(JsonNode.Parse("""
        {
          "type": "urn:miot-spec-v2:device:test:0000A000:test:1",
          "description": "test",
          "services": [{
            "iid": 2,
            "type": "urn:miot-spec-v2:service:test:00007800:test:1",
            "description": "test",
            "properties": [{
              "iid": 1,
              "type": "urn:miot-spec-v2:property:value:0000000F:test:1",
              "description": "值",
              "format": "float",
              "access": ["read", "write"],
              "value-range": [0.0, 1.0, 0.1]
            }]
          }]
        }
        """)!);

        var property = spec.GetProperty("value")!;
        Assert.Equal(0.5d, property.Validate(0.5));
        Assert.Throws<ArgumentException>(() => property.Validate(0.35));
    }

    [Fact]
    public void DuplicateNames_AreDisambiguated()
    {
        var spec = MiotSpec.Parse(JsonNode.Parse("""
        {
          "type": "urn:miot-spec-v2:device:test:0000A000:test:1",
          "description": "test",
          "services": [
            {
              "iid": 2,
              "type": "urn:miot-spec-v2:service:a:00007800:test:1",
              "description": "A",
              "properties": [{
                "iid": 1,
                "type": "urn:miot-spec-v2:property:on:00000006:test:1",
                "description": "开关",
                "format": "bool",
                "access": ["read"]
              }]
            },
            {
              "iid": 3,
              "type": "urn:miot-spec-v2:service:b:00007801:test:1",
              "description": "B",
              "properties": [{
                "iid": 1,
                "type": "urn:miot-spec-v2:property:on:00000006:test:1",
                "description": "开关",
                "format": "bool",
                "access": ["read"]
              }]
            }
          ]
        }
        """)!);

        Assert.Contains(spec.Properties, p => p.Name == "on-2");
        Assert.Contains(spec.Properties, p => p.Name == "on-3");
    }

    [Fact]
    public void Parse_AcceptsIndexArguments()
    {
        // 小爱音箱这类规格用「属性 iid」下标声明动作入参（"in": [1, 2]），不是对象数组
        var spec = MiotSpec.Parse(JsonNode.Parse("""
        {
          "type": "urn:miot-spec-v2:device:speaker:0000A015:xiaomi-l05c:1",
          "description": "Speaker",
          "services": [{
            "iid": 5,
            "type": "urn:miot-spec-v2:service:intelligent-speaker:0000789B:xiaomi-l05c:1",
            "description": "Intelligent Speaker",
            "properties": [
              { "iid": 1, "type": "urn:miot-spec-v2:property:text-content:000000FA:xiaomi-l05c:1", "description": "Text Content", "format": "string", "access": [] },
              { "iid": 2, "type": "urn:miot-spec-v2:property:silent-execution:000000FB:xiaomi-l05c:1", "description": "Silent Execution", "format": "bool", "access": [] }
            ],
            "actions": [
              { "iid": 3, "type": "urn:miot-spec-v2:action:play-text:00002841:xiaomi-l05c:1", "description": "Play Text", "in": [1], "out": [] },
              { "iid": 4, "type": "urn:miot-spec-v2:action:execute-text-directive:00002842:xiaomi-l05c:1", "description": "Execute Text Directive", "in": [1, 2], "out": [] }
            ]
          }]
        }
        """)!);

        var play = spec.GetAction("play-text")!;
        Assert.Equal(new[] { "text-content" }, play.In);

        var directive = spec.GetAction("execute-text-directive")!;
        Assert.Equal(new[] { "text-content", "silent-execution" }, directive.In);
        Assert.Equal("intelligent-speaker.execute-text-directive", directive.FullName);
    }

    [Fact]
    public void ShortName_ExtractsFourthSegment()
    {
        Assert.Equal("on", MiotSpec.ShortName("urn:miot-spec-v2:property:on:00000006:yeelink-lamp4:1"));
        Assert.Equal(string.Empty, MiotSpec.ShortName(null));
        Assert.Equal("raw", MiotSpec.ShortName("raw"));
    }
}
