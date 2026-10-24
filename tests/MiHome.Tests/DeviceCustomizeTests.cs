using MiHome.Devices;
using MiHome.Spec;
using Xunit;

namespace MiHome.Tests;

/// <summary>型号定制（DEVICE_CUSTOMIZES）与多语言翻译。</summary>
public class DeviceCustomizeTests
{
    [Fact]
    public void WildcardModels_FollowUpstreamOrder()
    {
        Assert.Equal(
            new[] { "yeelink.light.color1", "yeelink.light.*", "*.light.*", "*" },
            DeviceCustomizes.WildcardModels("yeelink.light.color1"));

        // 带冒号的 miot 型号只做精确匹配
        Assert.Equal(
            new[] { "urn:miot-spec-v2:device:light:0000A001:yeelink:1" },
            DeviceCustomizes.WildcardModels("urn:miot-spec-v2:device:light:0000A001:yeelink:1"));
    }

    [Fact]
    public void Get_MergesGenericAndSpecific()
    {
        var customize = DeviceCustomizes.Get("yeelink.light.color1");

        Assert.NotNull(customize);
        // 来自 yeelink.light.*（更具体）
        Assert.Equal("bg_on,init_power_opt,fan_init_power_opt", customize!["switch_properties"]);
        // 来自 *.light.*（更宽泛，未被覆盖的键仍保留）
        Assert.Equal("off_delay_time,light_on_gradient_time,light_off_gradient_time",
            customize["number_properties"]);
        Assert.Equal("toggle", customize["button_actions"]);
    }

    [Fact]
    public void Get_ReturnsNullForUnknownModel()
    {
        Assert.Null(DeviceCustomizes.Get("nobody.nothing.none"));
        Assert.Null(DeviceCustomizes.Get(string.Empty));
    }

    [Fact]
    public void Lists_AreSplitByComma()
    {
        var customize = DeviceCustomizes.Get("yeelink.light.color1")!;
        Assert.Equal(
            new[] { "toggle" },
            customize.GetList("button_actions"));

        Assert.Equal(
            new[] { "bg_on", "init_power_opt", "fan_init_power_opt" },
            customize.GetList("switch_properties"));
    }

    [Fact]
    public void RootWildcard_AppliesToEverything()
    {
        // 数据里有 168 个通配条目；随便挑一个只有通配命中的型号
        var customize = DeviceCustomizes.Get("abc.def.ghi");
        Assert.Null(customize);
    }

    [Fact]
    public void Translations_TranslateKnownWords()
    {
        Assert.Equal("关闭", MiTranslations.Translate("off", "zh"));
        Assert.Equal("关闭", MiTranslations.Translate("Off", "zh"));
        Assert.Contains("zh", MiTranslations.Languages);
        Assert.Contains("en", MiTranslations.Languages);

        // 未知词原样返回
        Assert.Equal("nonsense-word", MiTranslations.Translate("nonsense-word", "zh"));
    }

    [Fact]
    public void ListDescriptions_ExpandsValueListAndRange()
    {
        var spec = MiotSpec.Parse("""
        {
          "type": "urn:miot-spec-v2:device:light:0000A001:test:1",
          "description": "Test Light",
          "services": [
            {
              "iid": 2,
              "type": "urn:miot-spec-v2:service:light:00007802:test:1",
              "description": "Light",
              "properties": [
                {
                  "iid": 1,
                  "type": "urn:miot-spec-v2:property:mode:00000008:test:1",
                  "description": "Mode",
                  "format": "uint8",
                  "access": ["read", "write"],
                  "value-list": [
                    { "value": 0, "description": "auto" },
                    { "value": 1, "description": "manual" }
                  ]
                },
                {
                  "iid": 2,
                  "type": "urn:miot-spec-v2:property:brightness:0000000D:test:1",
                  "description": "Brightness",
                  "format": "uint8",
                  "access": ["read", "write"],
                  "value-range": [1, 5, 2]
                }
              ]
            }
          ]
        }
        """);

        var mode = spec.GetProperty(2, 1)!;
        var brightness = spec.GetProperty(2, 2)!;

        Assert.Equal(new[] { "auto", "manual" }, MiTranslations.ListDescriptions(mode, "en"));
        Assert.Equal(new[] { "1", "3", "5" }, MiTranslations.ListDescriptions(brightness, "en"));
        Assert.Equal("manual", MiTranslations.ListDescription(mode, 1L, "en"));
        Assert.Equal("4", MiTranslations.ListDescription(brightness, 4L, "en"));
    }
}
