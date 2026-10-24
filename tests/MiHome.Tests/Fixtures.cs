namespace MiHome.Tests;

internal static class Fixtures
{
    public const string SSecurity = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=";

    /// <summary>与米家 App 写出的 auth.json 同构的凭据。</summary>
    public const string AuthJson = """
    {
      "ua": "Android-15-11.0.701-Xiaomi-23046RP50C-OS2.0.212.0.VMYCNXM-TEST-uu-1|2|0123456789abcdef-64",
      "deviceId": "abcdef1234567890",
      "pass_o": "0123456789abcdef",
      "ssecurity": "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=",
      "userId": 123456,
      "cUserId": "cuserid",
      "serviceToken": "servicetoken",
      "passToken": "passtoken",
      "expireTime": 1893456000000
    }
    """;

    /// <summary>米家台灯（yeelink.light.lamp4）的 MIoT-Spec 实例（截取关键部分）。</summary>
    public const string LampSpec = """
    {
      "type": "urn:miot-spec-v2:device:light:0000A001:yeelink-lamp4:1",
      "description": "米家台灯",
      "services": [
        {
          "iid": 1,
          "type": "urn:miot-spec-v2:service:device-information:00007801:yeelink-lamp4:1",
          "description": "设备信息",
          "properties": [
            {
              "iid": 1,
              "type": "urn:miot-spec-v2:property:manufacturer:00000001:yeelink-lamp4:1",
              "description": "厂商",
              "format": "string",
              "access": ["read"]
            },
            {
              "iid": 4,
              "type": "urn:miot-spec-v2:property:firmware-revision:00000005:yeelink-lamp4:1",
              "description": "固件版本",
              "format": "string",
              "access": ["read"]
            }
          ]
        },
        {
          "iid": 2,
          "type": "urn:miot-spec-v2:service:light:00007802:yeelink-lamp4:1",
          "description": "灯光",
          "properties": [
            {
              "iid": 1,
              "type": "urn:miot-spec-v2:property:on:00000006:yeelink-lamp4:1",
              "description": "开关",
              "format": "bool",
              "access": ["read", "write", "notify"]
            },
            {
              "iid": 2,
              "type": "urn:miot-spec-v2:property:brightness:0000000D:yeelink-lamp4:1",
              "description": "亮度",
              "format": "uint8",
              "access": ["read", "write", "notify"],
              "value-range": [1, 100, 1],
              "unit": "percentage"
            },
            {
              "iid": 3,
              "type": "urn:miot-spec-v2:property:color-temperature:0000000E:yeelink-lamp4:1",
              "description": "色温",
              "format": "uint32",
              "access": ["read", "write", "notify"],
              "value-range": [2700, 6500, 1]
            },
            {
              "iid": 4,
              "type": "urn:miot-spec-v2:property:mode:00000026:yeelink-lamp4:1",
              "description": "模式",
              "format": "uint8",
              "access": ["read", "write"],
              "value-list": [
                { "value": 0, "description": "unset" },
                { "value": 1, "description": "reading", "description_zh_cn": "阅读" }
              ]
            }
          ],
          "actions": [
            {
              "iid": 1,
              "type": "urn:miot-spec-v2:action:toggle:00002803:yeelink-lamp4:1",
              "description": "切换",
              "in": [],
              "out": []
            }
          ]
        }
      ]
    }
    """;
}
