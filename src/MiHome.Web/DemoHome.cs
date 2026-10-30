using MiHome.Cloud.Models;
using MiHome.Spec;

namespace MiHome.Web;

/// <summary>
/// 演示模式的内置家庭：几台典型的米家设备 + 手写的 MIoT-Spec 片段。
/// </summary>
/// <remarks>
/// 用途是「没有账号也能看界面」以及离线开发前端。规格片段只保留平台会用到的字段，
/// 结构与官方 <c>miot-spec-v2/instance</c> 一致，因此面板生成逻辑与真实设备完全相同。
/// </remarks>
public static class DemoHome
{
    /// <summary>构造演示设备与规格。</summary>
    public static IReadOnlyList<(DeviceInfo Info, MiotSpec Spec)> Create()
    {
        return new List<(DeviceInfo, MiotSpec)>
        {
            Build("demo-lamp", "客厅主灯", "yeelink.light.lamp4",
                "urn:miot-spec-v2:device:light:0000A001:yeelink-lamp4:1", LightSpec, true),
            Build("demo-strip", "书房灯带", "yeelink.light.strip2",
                "urn:miot-spec-v2:device:light:0000A001:yeelink-strip2:1", LightSpec, true),
            Build("demo-plug", "书桌插座", "chuangmi.plug.212a01",
                "urn:miot-spec-v2:device:outlet:0000A002:chuangmi-plug:1", PlugSpec, true),
            Build("demo-ht", "卧室温湿度", "miaomiaoce.sensor_ht.t2",
                "urn:miot-spec-v2:device:sensor-ht:0000A00B:miaomiaoce-t2:1", SensorSpec, true),
            Build("demo-motion", "玄关人体传感器", "lumi.sensor_motion.aq2",
                "urn:miot-spec-v2:device:motion-sensor:0000A013:lumi-aq2:1", MotionSpec, true),
            Build("demo-curtain", "客厅窗帘", "honyar.curtain.ha03",
                "urn:miot-spec-v2:device:curtain:0000A00F:honyar-ha03:1", CurtainSpec, false),
        };

        static (DeviceInfo, MiotSpec) Build(string did, string name, string model, string urn, string specJson, bool online)
        {
            var info = new DeviceInfo
            {
                Did = did,
                Name = name,
                Model = model,
                SpecType = urn,
                HomeId = "demo-home",
                Uid = "demo",
                IsOnline = online,
            };

            return (info, MiotSpec.Parse(specJson));
        }
    }

    private const string LightSpec = """
    {
      "type": "urn:miot-spec-v2:device:light:0000A001:yeelink-lamp4:1",
      "description": "灯",
      "services": [
        {
          "iid": 2,
          "type": "urn:miot-spec-v2:service:light:00007803:yeelink-lamp4:1",
          "description": "灯光",
          "properties": [
            { "iid": 1, "type": "urn:miot-spec-v2:property:on:00000006:yeelink-lamp4:1", "description": "开关", "format": "bool", "access": ["read", "write", "notify"] },
            { "iid": 2, "type": "urn:miot-spec-v2:property:brightness:0000000E:yeelink-lamp4:1", "description": "亮度", "format": "uint8", "access": ["read", "write", "notify"], "value-range": [1, 100, 1], "unit": "percentage" },
            { "iid": 3, "type": "urn:miot-spec-v2:property:color-temperature:0000000F:yeelink-lamp4:1", "description": "色温", "format": "uint16", "access": ["read", "write", "notify"], "value-range": [2700, 6500, 1], "unit": "kelvin" },
            { "iid": 4, "type": "urn:miot-spec-v2:property:mode:00000008:yeelink-lamp4:1", "description": "模式", "format": "uint8", "access": ["read", "write", "notify"], "value-list": [
              { "value": 0, "description": "阅读", "description_zh_cn": "阅读" },
              { "value": 1, "description": "影院", "description_zh_cn": "影院" },
              { "value": 2, "description": "夜灯", "description_zh_cn": "夜灯" }
            ]},
            { "iid": 5, "type": "urn:miot-spec-v2:property:color:00000010:yeelink-lamp4:1", "description": "颜色", "format": "uint32", "access": ["read", "write", "notify"], "value-range": [0, 16777215, 1] }
          ],
          "actions": [
            { "iid": 1, "type": "urn:miot-spec-v2:action:toggle:00002807:yeelink-lamp4:1", "description": "切换开关", "in": [], "out": [] }
          ],
          "events": []
        }
      ]
    }
    """;

    private const string PlugSpec = """
    {
      "type": "urn:miot-spec-v2:device:outlet:0000A002:chuangmi-plug:1",
      "description": "插座",
      "services": [
        {
          "iid": 2,
          "type": "urn:miot-spec-v2:service:switch:0000780B:chuangmi-plug:1",
          "description": "开关",
          "properties": [
            { "iid": 1, "type": "urn:miot-spec-v2:property:on:00000006:chuangmi-plug:1", "description": "开关", "format": "bool", "access": ["read", "write", "notify"] },
            { "iid": 2, "type": "urn:miot-spec-v2:property:electrical-power:0000002B:chuangmi-plug:1", "description": "功率", "format": "float", "access": ["read", "notify"], "value-range": [0, 2500, 0.1], "unit": "watt" }
          ],
          "actions": [],
          "events": []
        },
        {
          "iid": 3,
          "type": "urn:miot-spec-v2:service:electricity:0000781F:chuangmi-plug:1",
          "description": "电量统计",
          "properties": [
            { "iid": 1, "type": "urn:miot-spec-v2:property:power-consumption:00000026:chuangmi-plug:1", "description": "今日用电", "format": "float", "access": ["read", "notify"], "value-range": [0, 10000, 0.01], "unit": "kilowatt" }
          ],
          "actions": [],
          "events": []
        }
      ]
    }
    """;

    private const string SensorSpec = """
    {
      "type": "urn:miot-spec-v2:device:sensor-ht:0000A00B:miaomiaoce-t2:1",
      "description": "温湿度传感器",
      "services": [
        {
          "iid": 2,
          "type": "urn:miot-spec-v2:service:environment:00007805:miaomiaoce-t2:1",
          "description": "环境",
          "properties": [
            { "iid": 1, "type": "urn:miot-spec-v2:property:temperature:00000014:miaomiaoce-t2:1", "description": "温度", "format": "float", "access": ["read", "notify"], "value-range": [-30, 80, 0.1], "unit": "celsius" },
            { "iid": 2, "type": "urn:miot-spec-v2:property:relative-humidity:00000016:miaomiaoce-t2:1", "description": "相对湿度", "format": "uint8", "access": ["read", "notify"], "value-range": [0, 100, 1], "unit": "percentage" }
          ],
          "actions": [],
          "events": []
        },
        {
          "iid": 4,
          "type": "urn:miot-spec-v2:service:battery:00007806:miaomiaoce-t2:1",
          "description": "电池",
          "properties": [
            { "iid": 1, "type": "urn:miot-spec-v2:property:battery-level:00000024:miaomiaoce-t2:1", "description": "电量", "format": "uint8", "access": ["read", "notify"], "value-range": [0, 100, 1], "unit": "percentage" }
          ],
          "actions": [],
          "events": []
        }
      ]
    }
    """;

    private const string MotionSpec = """
    {
      "type": "urn:miot-spec-v2:device:motion-sensor:0000A013:lumi-aq2:1",
      "description": "人体传感器",
      "services": [
        {
          "iid": 3,
          "type": "urn:miot-spec-v2:service:motion-sensor:0000780E:lumi-aq2:1",
          "description": "人体感应",
          "properties": [
            { "iid": 1, "type": "urn:miot-spec-v2:property:motion-detection:00000023:lumi-aq2:1", "description": "有人移动", "format": "bool", "access": ["read", "notify"] }
          ],
          "actions": [],
          "events": []
        },
        {
          "iid": 4,
          "type": "urn:miot-spec-v2:service:battery:00007806:lumi-aq2:1",
          "description": "电池",
          "properties": [
            { "iid": 1, "type": "urn:miot-spec-v2:property:battery-level:00000024:lumi-aq2:1", "description": "电量", "format": "uint8", "access": ["read", "notify"], "value-range": [0, 100, 1], "unit": "percentage" }
          ],
          "actions": [],
          "events": []
        }
      ]
    }
    """;

    private const string CurtainSpec = """
    {
      "type": "urn:miot-spec-v2:device:curtain:0000A00F:honyar-ha03:1",
      "description": "窗帘",
      "services": [
        {
          "iid": 2,
          "type": "urn:miot-spec-v2:service:curtain:0000780D:honyar-ha03:1",
          "description": "窗帘",
          "properties": [
            { "iid": 1, "type": "urn:miot-spec-v2:property:motor-control:00000025:honyar-ha03:1", "description": "电机控制", "format": "uint8", "access": ["read", "write", "notify"], "value-list": [
              { "value": 0, "description": "停止", "description_zh_cn": "停止" },
              { "value": 1, "description": "打开", "description_zh_cn": "打开" },
              { "value": 2, "description": "关闭", "description_zh_cn": "关闭" }
            ]},
            { "iid": 2, "type": "urn:miot-spec-v2:property:current-position:00000028:honyar-ha03:1", "description": "当前开合度", "format": "uint8", "access": ["read", "notify"], "value-range": [0, 100, 1], "unit": "percentage" },
            { "iid": 3, "type": "urn:miot-spec-v2:property:target-position:0000002A:honyar-ha03:1", "description": "目标开合度", "format": "uint8", "access": ["read", "write", "notify"], "value-range": [0, 100, 1], "unit": "percentage" }
          ],
          "actions": [],
          "events": []
        }
      ]
    }
    """;
}
