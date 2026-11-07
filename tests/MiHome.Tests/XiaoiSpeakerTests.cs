using System.Text.Json.Nodes;
using MiHome.Cloud.Models;
using MiHome.Devices;
using MiHome.Spec;
using Xunit;

namespace MiHome.Tests;

/// <summary>小爱音箱：识别、语音动作定位与入参拼装。</summary>
public class XiaoiSpeakerTests
{
    /// <summary>照着小爱音箱真实规格（intelligent-speaker 用属性 iid 声明入参）缩出来的一份。</summary>
    private static MiotSpec SpeakerSpec(string argumentOrder = "[1, 2]") => MiotSpec.Parse(JsonNode.Parse($$"""
    {
      "type": "urn:miot-spec-v2:device:speaker:0000A015:xiaomi-l05c:1",
      "description": "Speaker",
      "services": [
        {
          "iid": 2,
          "type": "urn:miot-spec-v2:service:speaker:0000781C:xiaomi-l05c:1",
          "description": "Speaker",
          "properties": [
            { "iid": 1, "type": "urn:miot-spec-v2:property:volume:00000013:xiaomi-l05c:1", "description": "Volume", "format": "uint8", "access": ["read", "write"], "value-range": [0, 100, 1] },
            { "iid": 2, "type": "urn:miot-spec-v2:property:mute:00000040:xiaomi-l05c:1", "description": "Mute", "format": "bool", "access": ["read", "write"] }
          ]
        },
        {
          "iid": 5,
          "type": "urn:miot-spec-v2:service:intelligent-speaker:0000789B:xiaomi-l05c:1",
          "description": "Intelligent Speaker",
          "properties": [
            { "iid": 1, "type": "urn:miot-spec-v2:property:text-content:000000FA:xiaomi-l05c:1", "description": "Text Content", "format": "string", "access": [] },
            { "iid": 2, "type": "urn:miot-spec-v2:property:silent-execution:000000FB:xiaomi-l05c:1", "description": "Silent Execution", "format": "bool", "access": [] }
          ],
          "actions": [
            { "iid": 3, "type": "urn:miot-spec-v2:action:play-text:00002841:xiaomi-l05c:1", "description": "Play Text", "in": [1], "out": [] },
            { "iid": 4, "type": "urn:miot-spec-v2:action:execute-text-directive:00002842:xiaomi-l05c:1", "description": "Execute Text Directive", "in": {{argumentOrder}}, "out": [] }
          ]
        }
      ]
    }
    """)!);

    [Theory]
    [InlineData("xiaomi.wifispeaker.l05c", null, true)]
    [InlineData("xiaomi.wifispeaker.l15a", null, true)]
    [InlineData("yeelink.light.lamp4", null, false)]
    [InlineData(null, "urn:miot-spec-v2:device:speaker:0000A015:xiaomi-l05c:1", true)]
    [InlineData(null, null, false)]
    public void IsSpeaker_MatchesModelOrSpecType(string? model, string? specType, bool expected)
    {
        var info = new DeviceInfo { Model = model, SpecType = specType };
        Assert.Equal(expected, XiaoiSpeaker.IsSpeaker(info));
        Assert.False(XiaoiSpeaker.IsSpeaker(null));
    }

    [Fact]
    public void FindAction_PrefersIntelligentSpeakerService()
    {
        var spec = SpeakerSpec();

        var directive = XiaoiSpeaker.FindAction(spec, XiaoiSpeaker.DirectiveAction);
        Assert.NotNull(directive);
        Assert.Equal(5, directive!.Service.Iid);
        Assert.Equal(4, directive.Iid);

        var play = XiaoiSpeaker.FindAction(spec, XiaoiSpeaker.PlayTextAction);
        Assert.NotNull(play);
        Assert.Equal(new[] { "text-content" }, play!.In);

        Assert.True(XiaoiSpeaker.SupportsDirective(spec));
        Assert.True(XiaoiSpeaker.SupportsPlayText(spec));
        Assert.Null(XiaoiSpeaker.FindAction(spec, "no-such-action"));
    }

    [Fact]
    public void BuildDirectiveArguments_FillsByParameterName()
    {
        var action = XiaoiSpeaker.FindAction(SpeakerSpec(), XiaoiSpeaker.DirectiveAction)!;

        Assert.Equal(new object?[] { "打开卧室台灯", 1 }, XiaoiSpeaker.BuildDirectiveArguments(action, "打开卧室台灯", quiet: true));
        Assert.Equal(new object?[] { "打开卧室台灯", 0 }, XiaoiSpeaker.BuildDirectiveArguments(action, "打开卧室台灯", quiet: false));
    }

    [Fact]
    public void BuildDirectiveArguments_FollowsSpecOrder()
    {
        // 入参顺序反过来的型号（先静默位再文本）也要按名字填，不能按位置硬塞
        var action = XiaoiSpeaker.FindAction(SpeakerSpec("[2, 1]"), XiaoiSpeaker.DirectiveAction)!;

        Assert.Equal(new object?[] { 1, "关灯" }, XiaoiSpeaker.BuildDirectiveArguments(action, "关灯", quiet: true));
    }

    [Fact]
    public void BuildPlayTextArguments_OnlyCarriesText()
    {
        var action = XiaoiSpeaker.FindAction(SpeakerSpec(), XiaoiSpeaker.PlayTextAction)!;
        Assert.Equal(new object?[] { "该起床了" }, XiaoiSpeaker.BuildPlayTextArguments(action, "该起床了"));
    }

    [Fact]
    public void MissingActionMessage_ListsAvailableVoiceActions()
    {
        var spec = MiotSpec.Parse(JsonNode.Parse("""
        {
          "type": "urn:miot-spec-v2:device:speaker:0000A015:xiaomi-l05c:1",
          "description": "Speaker",
          "services": [{
            "iid": 5,
            "type": "urn:miot-spec-v2:service:intelligent-speaker:0000789B:xiaomi-l05c:1",
            "description": "Intelligent Speaker",
            "properties": [{ "iid": 1, "type": "urn:miot-spec-v2:property:text-content:000000FA:xiaomi-l05c:1", "description": "Text Content", "format": "string", "access": [] }],
            "actions": [{ "iid": 3, "type": "urn:miot-spec-v2:action:play-text:00002841:xiaomi-l05c:1", "description": "Play Text", "in": [1], "out": [] }]
          }]
        }
        """)!);

        var message = XiaoiSpeaker.MissingActionMessage("客厅音箱", spec, XiaoiSpeaker.DirectiveAction);
        Assert.Contains("客厅音箱", message);
        Assert.Contains("play-text", message);

        var empty = XiaoiSpeaker.MissingActionMessage("旧音箱", null, XiaoiSpeaker.DirectiveAction);
        Assert.Contains("没有语音控制动作", empty);
    }
}
