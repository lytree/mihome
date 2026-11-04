using System.Text.Json;
using System.Text.Json.Nodes;

namespace MiHome.Interconnect.SmartShare;

/// <summary>
/// 设备能力位。逐位对齐电脑管家 <c>DeviceFeatureType</c>（A 级，反编译
/// <c>XiaomiPCManager2.ControlCenter.Models/DeviceFeatureType.cs</c>）。
/// </summary>
[Flags]
public enum SmartShareFeatures
{
    None = 0,
    BatteryLevel = 1,
    RingDevice = 2,
    Hotspot = 4,
    Mirror = 8,
    PadShare = 0x10,
    PadMirror = 0x20,
    All = 0xFFFF,
}

/// <summary>设备类型：1 手机 / 2 平板 / 3 车机 / 4 电视 / 5 耳机 / 6 相机。</summary>
public enum SmartShareDeviceKind
{
    Unknown = 0,
    Phone = 1,
    Pad = 2,
    Car = 3,
    Tv = 4,
    Earphone = 5,
    Camera = 6,
}

/// <summary>耳机降噪模式（<c>smartshare.earphone.info.*</c>）。</summary>
public enum EarphoneNoiseMode
{
    Close = 0,
    NoiseCancellation = 1,
    Transparency = 2,
}

/// <summary>投屏模式（<c>smartshare.miracast.*</c>）。</summary>
public enum MiracastProjectionMode
{
    Unknown = -1,
    Clone = 0,
    Extend = 1,
    Window = 2,
}

/// <summary>平板协同模式（<c>smartshare.padshare.coop.*</c>）。</summary>
public enum PadCooperationMode
{
    Clone = 0,
    Extend = 1,
    OneMonitor = 2,
}

/// <summary>通话状态（<c>telephoneCooperation.callState</c>）。</summary>
public enum TelephoneCallState
{
    Unknown = 0,
    Ringing = 2,
    Active = 4,
    Disconnected = 6,
}

/// <summary>
/// 协同控制栏（docker）位置（<c>padshare.coop.get/setDockerStatus</c>）。
/// 枚举值取自电脑管家 WebView 打包脚本里的 <c>sp={conceal:0,left:1,right:2}</c>（A 级）。
/// </summary>
public enum PadDockPosition
{
    Conceal = 0,
    Left = 1,
    Right = 2,
}

/// <summary>
/// 无线状态类型（<c>hwRadio.getState</c> 的 <c>type</c>）。
/// 枚举值对齐 <c>HWRadioTypeWrapper</c>（A 级：<c>kHWBluetooth=0</c> / <c>kHWWiFi=1</c>）。
/// </summary>
public enum HwRadioType
{
    Bluetooth = 0,
    Wifi = 1,
}

/// <summary>
/// 耳机设备能力（<c>earphone.devices.getSupport</c> 返回体，B 级：字段来自宿主字符串表）。
/// </summary>
public sealed record EarphoneDeviceSupport(
    int PodType,
    bool PairedFlow,
    bool UnpairedFlow,
    bool ShowBattery,
    bool EnableAnti,
    bool EnableTransparent,
    int WearType);


/// <summary>
/// 电脑管家 <c>SmartShareDevice</c>（A 级，反编译 <c>SmartShareDevice.cs</c> + <c>ParseDevice</c>）。
/// 字段名与原生 JSON 的多个别名（<c>idhash/idHash/deviceId/devId/id</c>）在
/// <see cref="SmartShareJson.ParseDevice"/> 里统一。
/// </summary>
public sealed record SmartShareDevice
{
    public string IdHash { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string ModelName { get; init; } = string.Empty;

    public string ModelCode { get; init; } = string.Empty;

    public SmartShareDeviceKind Kind { get; init; }

    /// <summary>来源（<c>earphone</c> / <c>padshare</c> / <c>miracast</c> / <c>camera</c> …）。</summary>
    public string Source { get; init; } = string.Empty;

    public bool Pinned { get; init; }

    public bool SameAccount { get; init; }

    public bool FoundByLyra { get; init; }

    public SmartShareFeatures Features { get; init; }

    public bool HasExplicitFeatures { get; init; }

    /// <summary>耳机等外设的本地 id（连接/断开/降噪模式都按它寻址）。</summary>
    public int LocalId { get; init; }

    public bool HasConnectionStateSnapshot { get; init; }

    /// <summary>1 请求连接 / 2、3 已连接。</summary>
    public int ConnectStatus { get; init; }

    public bool ConnectedDevice { get; init; }

    public bool HasBatterySnapshot { get; init; }

    public int BatteryPercent { get; init; }

    public bool IsCharging { get; init; }

    public bool HasEarphoneSnapshot { get; init; }

    public int LeftBatteryPercent { get; init; }

    public int RightBatteryPercent { get; init; }

    public int BoxBatteryPercent { get; init; }

    public EarphoneNoiseMode NoiseMode { get; init; }

    public MiracastProjectionMode LastMiracastMode { get; init; } = MiracastProjectionMode.Unknown;

    /// <summary>UI 用：名字为空时回退型号，再回退 id。</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Name)
        ? (string.IsNullOrWhiteSpace(ModelName) ? IdHash : ModelName)
        : Name;

    public bool HasFeature(SmartShareFeatures feature) => (Features & feature) == feature;

    /// <summary>
    /// 妙享桌面（<c>desktop.open</c>）可用：手机且带 <see cref="SmartShareFeatures.Mirror"/> 能力位。
    /// 对齐电脑管家 <c>DeviceCenterListViewModel.ForSmartshareDesktop</c>
    /// （<c>DeviceType == Phone &amp;&amp; HasFeature(Mirror)</c>）；宿主没下发能力位时按手机兜底。
    /// </summary>
    public bool SupportsDesktopShare => Kind == SmartShareDeviceKind.Phone
        && (!HasExplicitFeatures || HasFeature(SmartShareFeatures.Mirror));

    public bool IsOnline => HasConnectionStateSnapshot
        ? ConnectedDevice || ConnectStatus is 2 or 3
        : true;

    /// <summary>UI 用：电量文本（无电量快照时为空串）。</summary>
    public string BatteryText => HasBatterySnapshot ? $"{BatteryPercent}%" : string.Empty;

    /// <summary>UI 用：在线态文本。</summary>
    public string OnlineText => IsOnline ? "在线" : "离线";

    /// <summary>设备选择器的第二行摘要：类型 · 电量 · 能力位（无能力位时只显示类型）。</summary>
    public string CapabilitiesText
    {
        get
        {
            var parts = new List<string>(4)
            {
                Kind switch
                {
                    SmartShareDeviceKind.Phone => "手机",
                    SmartShareDeviceKind.Pad => "平板",
                    SmartShareDeviceKind.Car => "车机",
                    SmartShareDeviceKind.Tv => "电视",
                    SmartShareDeviceKind.Earphone => "耳机",
                    SmartShareDeviceKind.Camera => "相机",
                    _ => "设备",
                },
            };

            if (HasBatterySnapshot)
            {
                parts.Add($"{BatteryPercent}%{(IsCharging ? " 充电中" : string.Empty)}");
            }

            if (HasFeature(SmartShareFeatures.RingDevice))
            {
                parts.Add("响铃");
            }

            if (HasFeature(SmartShareFeatures.Mirror))
            {
                parts.Add("妙享桌面");
            }

            if (HasFeature(SmartShareFeatures.PadShare))
            {
                parts.Add("平板协同");
            }

            if (HasFeature(SmartShareFeatures.PadMirror))
            {
                parts.Add("屏幕镜像");
            }

            if (HasFeature(SmartShareFeatures.Hotspot))
            {
                parts.Add("网络协同");
            }

            return string.Join(" · ", parts);
        }
    }
}

/// <summary>投屏可选窗口（<c>miracast.getWindowList</c> 的真实形状 <c>{windows:[{hwnd,...}]}</c>）。</summary>
public sealed record MiracastWindowInfo(ulong Hwnd, string Title, string WindowPath, int Width, int Height)
{
    public string DisplayText => string.IsNullOrWhiteSpace(Title) ? $"窗口 {Hwnd}" : Title;
}

/// <summary>分布式相机（<c>cameraCooperation.getCameraList</c> 的 <c>cameras[]</c>）。</summary>
public sealed record CameraCooperationCamera
{
    public string CameraId { get; init; } = string.Empty;

    public string DeviceName { get; init; } = string.Empty;

    public int CameraType { get; init; }

    /// <summary>front / back（原生可能不填，按 cameraId 后缀推导）。</summary>
    public string Facing { get; init; } = string.Empty;

    public string DisplayName => string.IsNullOrWhiteSpace(DeviceName) ? CameraId : DeviceName;
}

/// <summary>
/// SmartShare 返回值解析。原生宿主把业务字段放在 <c>result</c>，部分方法再套一层
/// <c>{code,data,message}</c>；这里按 <c>SmartShareRpcResponseProtocol.UnwrapPayload</c> 的语义展开。
/// </summary>
public static class SmartShareJson
{
    /// <summary>展开 <c>result</c> 与 <c>{code:0,data,message}</c> 信封。</summary>
    public static JsonNode? Unwrap(JsonNode? payload)
    {
        if (payload is not JsonObject root)
        {
            return payload;
        }

        var node = root["result"] ?? root;
        if (node is JsonObject envelope
            && envelope["code"] is not null
            && envelope["data"] is not null
            && envelope["message"] is not null
            && IsZeroCode(envelope["code"]))
        {
            return envelope["data"];
        }

        return node;
    }

    /// <summary>从设备列表响应里解析设备数组；形状不合法时返回空列表。</summary>
    public static IReadOnlyList<SmartShareDevice> ParseDevices(JsonNode? payload)
    {
        var node = Unwrap(payload);
        var array = node switch
        {
            JsonArray direct => direct,
            JsonObject obj when obj["devices"] is JsonArray devices => devices,
            _ => null,
        };

        if (array is null)
        {
            return Array.Empty<SmartShareDevice>();
        }

        var list = new List<SmartShareDevice>(array.Count);
        foreach (var item in array)
        {
            if (item is JsonObject obj)
            {
                list.Add(ParseDevice(obj));
            }
        }

        return list;
    }

    /// <summary>解析单个设备（<c>SmartShareService.ParseDevice</c> 的等价实现）。</summary>
    public static SmartShareDevice ParseDevice(JsonObject obj)
    {
        var id = ReadFirstString(obj, "idhash", "idHash", "deviceId", "devId", "id");
        var source = ReadFirstString(obj, "source");
        var modelName = ReadFirstString(obj, "modelName", "deviceModelName", "model");
        var name = ReadFirstString(obj, "name", "deviceName");
        if (string.IsNullOrWhiteSpace(name))
        {
            name = modelName;
        }

        var noise = TryParseNoiseMode(ReadFirstString(obj, "mod", "mode"));
        var battery = TryReadFirstInt32(obj, out var level, "batteryLevel", "battery_level") && level >= 0;

        return new SmartShareDevice
        {
            IdHash = id,
            Name = name,
            ModelName = modelName,
            ModelCode = ReadFirstString(obj, "modelCode", "model_code"),
            Kind = ResolveKind(obj, source, name, modelName),
            Source = source,
            Pinned = ReadFirstBoolean(obj, "pinned", "isPinned"),
            SameAccount = ReadFirstBoolean(obj, "sameAccount", "isSameAccount", "sameAccountDevice"),
            FoundByLyra = ReadFirstBoolean(obj, "foundByLyra"),
            Features = ParseFeatures(obj),
            HasExplicitFeatures = obj["features"] is not null || obj["displayedFeatures"] is not null,
            LocalId = ReadFirstInt32(obj, "localId", "deviceId", "id"),
            HasConnectionStateSnapshot = obj["connectStatus"] is not null || obj["connectedDevice"] is not null,
            ConnectStatus = ReadFirstInt32(obj, "connectStatus"),
            ConnectedDevice = ReadFirstBoolean(obj, "connectedDevice"),
            HasBatterySnapshot = battery,
            BatteryPercent = battery ? Math.Clamp(level, 0, 100) : 0,
            IsCharging = ReadFirstBoolean(obj, "isCharging", "is_charging", "charging")
                || ReadFirstInt32(obj, "powerStatus", "power_status") != 0,
            HasEarphoneSnapshot = source.Equals("earphone", StringComparison.OrdinalIgnoreCase)
                && (obj["mod"] is not null || obj["leftBattery"] is not null || obj["rightBattery"] is not null || obj["boxBattery"] is not null),
            LeftBatteryPercent = ReadFirstInt32(obj, "leftBattery"),
            RightBatteryPercent = ReadFirstInt32(obj, "rightBattery"),
            BoxBatteryPercent = ReadFirstInt32(obj, "boxBattery"),
            NoiseMode = noise.GetValueOrDefault(),
            LastMiracastMode = TryParseMiracastMode(obj),
        };
    }

    /// <summary>能力位：支持 <c>features</c>/<c>displayedFeatures</c> 的数组、对象、数字与字符串四种形状。</summary>
    public static SmartShareFeatures ParseFeatures(JsonObject obj)
    {
        var features = SmartShareFeatures.None;
        if (obj["features"] is { } direct)
        {
            features |= ParseFeaturesNode(direct);
        }

        if (obj["displayedFeatures"] is { } displayed)
        {
            features |= ParseFeaturesNode(displayed);
        }

        return features;
    }

    /// <summary>解析投屏窗口列表（<c>{windows:[{hwnd,windowTitle,windowPath,width,height}]}</c>）。</summary>
    public static IReadOnlyList<MiracastWindowInfo> ParseMiracastWindows(JsonNode? payload)
    {
        var node = Unwrap(payload);
        if (node is not JsonObject obj || obj["windows"] is not JsonArray windows)
        {
            return Array.Empty<MiracastWindowInfo>();
        }

        var list = new List<MiracastWindowInfo>(windows.Count);
        foreach (var item in windows)
        {
            if (item is not JsonObject window || !TryReadUInt64(window["hwnd"], out var hwnd) || hwnd == 0)
            {
                continue;
            }

            list.Add(new MiracastWindowInfo(
                hwnd,
                ReadString(window["windowTitle"]),
                ReadString(window["windowPath"]),
                ReadInt32(window["width"]),
                ReadInt32(window["height"])));
        }

        return list;
    }

    /// <summary>解析相机列表（<c>{cameras:[{cameraId,deviceName,cameraType,facing}]}</c>）。</summary>
    public static IReadOnlyList<CameraCooperationCamera> ParseCameras(JsonNode? payload)
    {
        var node = Unwrap(payload);
        if (node is not JsonObject obj || obj["cameras"] is not JsonArray cameras)
        {
            return Array.Empty<CameraCooperationCamera>();
        }

        var list = new List<CameraCooperationCamera>(cameras.Count);
        foreach (var item in cameras)
        {
            if (item is not JsonObject camera)
            {
                continue;
            }

            var cameraId = ReadString(camera["cameraId"]);
            if (string.IsNullOrWhiteSpace(cameraId))
            {
                continue;
            }

            var facing = ReadString(camera["facing"]);
            list.Add(new CameraCooperationCamera
            {
                CameraId = cameraId,
                DeviceName = ReadString(camera["deviceName"]),
                CameraType = ReadInt32(camera["cameraType"]),
                Facing = string.IsNullOrWhiteSpace(facing) ? ResolveFacing(cameraId) : facing,
            });
        }

        return list;
    }

    /// <summary>相机 id 的 facing 后缀（<c>cameraCooperation</c> 的 <c>ComposeCameraId</c> 规则）。</summary>
    public static string ResolveFacing(string cameraId)
    {
        if (cameraId.EndsWith("_front", StringComparison.OrdinalIgnoreCase))
        {
            return "front";
        }

        if (cameraId.EndsWith("_back", StringComparison.OrdinalIgnoreCase))
        {
            return "back";
        }

        return string.Empty;
    }

    /// <summary>耳机操作回执：成功码 100（<c>SmartShareProtocol.IsEarphoneOperationSuccessful</c>）。</summary>
    public static bool IsEarphoneOperationSuccess(int? code) => code == 100;

    /// <summary>解析耳机操作码（可能是数字、数字字符串或 <c>{result: 100}</c>）。</summary>
    public static int? ParseEarphoneOperationCode(JsonNode? payload)
    {
        var node = Unwrap(payload);
        if (TryReadInt32(node, out var code))
        {
            return code;
        }

        if (node is JsonObject obj && TryReadInt32(obj["result"], out var inner))
        {
            return inner;
        }

        return null;
    }

    /// <summary>读取 <c>enabled</c> / <c>on</c> / <c>state</c> 这类布尔字段。</summary>
    public static bool ReadToggle(JsonNode? payload, params string[] names)
    {
        var node = Unwrap(payload);
        if (node is not JsonObject obj)
        {
            return TryReadBooleanNode(node, out var direct) && direct;
        }

        foreach (var name in names)
        {
            if (obj[name] is { } value && TryReadBooleanNode(value, out var result))
            {
                return result;
            }
        }

        return false;
    }

    /// <summary>数字字段（兼容数字与数字字符串）。</summary>
    public static int ReadInt(JsonNode? payload, int fallback = 0, params string[] names)
    {
        var node = Unwrap(payload);
        if (node is not JsonObject obj)
        {
            return TryReadInt32(node, out var direct) ? direct : fallback;
        }

        foreach (var name in names)
        {
            if (TryReadInt32(obj[name], out var value))
            {
                return value;
            }
        }

        return fallback;
    }

    private static SmartShareFeatures ParseFeaturesNode(JsonNode node)
    {
        switch (node)
        {
            case JsonArray array:
                var features = SmartShareFeatures.None;
                foreach (var item in array)
                {
                    features |= ParseFeatureLeaf(item);
                }
                return features;

            case JsonObject map:
                var mapped = SmartShareFeatures.None;
                foreach (var pair in map)
                {
                    if (TryReadBooleanNode(pair.Value, out var enabled) && enabled)
                    {
                        mapped |= ParseFeatureName(pair.Key);
                    }
                }
                return mapped;

            default:
                return ParseFeatureLeaf(node);
        }
    }

    private static SmartShareFeatures ParseFeatureLeaf(JsonNode? node)
    {
        if (node is JsonObject map)
        {
            var mapped = SmartShareFeatures.None;
            foreach (var pair in map)
            {
                if (TryReadBooleanNode(pair.Value, out var enabled) && enabled)
                {
                    mapped |= ParseFeatureName(pair.Key);
                }
            }

            return mapped;
        }

        if (TryReadInt32(node, out var number))
        {
            return ParseFeatureCode(number);
        }

        return node is JsonValue ? ParseFeatureName(node.GetValue<string>()) : SmartShareFeatures.None;
    }

    private static SmartShareFeatures ParseFeatureCode(int value) => value switch
    {
        0 => SmartShareFeatures.BatteryLevel,
        1 => SmartShareFeatures.RingDevice,
        2 => SmartShareFeatures.Hotspot,
        3 => SmartShareFeatures.Mirror,
        4 => SmartShareFeatures.PadMirror,
        5 => SmartShareFeatures.PadShare,
        _ => Enum.IsDefined(typeof(SmartShareFeatures), value) ? (SmartShareFeatures)value : SmartShareFeatures.None,
    };

    private static SmartShareFeatures ParseFeatureName(string? value) => value?.Trim() switch
    {
        "batteryLevel" => SmartShareFeatures.BatteryLevel,
        "ringDevice" => SmartShareFeatures.RingDevice,
        "hotspot" => SmartShareFeatures.Hotspot,
        "mirror" => SmartShareFeatures.Mirror,
        "padMirror" => SmartShareFeatures.PadMirror,
        "padShare" => SmartShareFeatures.PadShare,
        null or "" => SmartShareFeatures.None,
        _ => Enum.TryParse<SmartShareFeatures>(value, ignoreCase: true, out var parsed) ? parsed : SmartShareFeatures.None,
    };

    private static SmartShareDeviceKind ResolveKind(JsonObject obj, string source, string name, string modelName)
    {
        var explicitKind = ReadFirstInt32(obj, "deviceType", "device_type", "devType", "type");
        if (explicitKind > 0)
        {
            return Enum.IsDefined(typeof(SmartShareDeviceKind), explicitKind)
                ? (SmartShareDeviceKind)explicitKind
                : SmartShareDeviceKind.Unknown;
        }

        switch (source.Trim().ToLowerInvariant())
        {
            case "miracast":
                return SmartShareDeviceKind.Tv;
            case "earphone":
                return SmartShareDeviceKind.Earphone;
            case "padshare":
                return SmartShareDeviceKind.Pad;
            case "camera":
                return SmartShareDeviceKind.Camera;
        }

        var text = $"{name} {modelName}".ToLowerInvariant();
        if (text.Contains("tv") || text.Contains("电视") || text.Contains("投屏"))
        {
            return SmartShareDeviceKind.Tv;
        }

        if (text.Contains("pad") || text.Contains("tablet") || text.Contains("平板"))
        {
            return SmartShareDeviceKind.Pad;
        }

        if (text.Contains("buds") || text.Contains("earphone") || text.Contains("耳机"))
        {
            return SmartShareDeviceKind.Earphone;
        }

        if (text.Contains("camera") || text.Contains("摄像"))
        {
            return SmartShareDeviceKind.Camera;
        }

        if (text.Contains("car") || text.Contains("车"))
        {
            return SmartShareDeviceKind.Car;
        }

        if (text.Contains("phone") || text.Contains("手机") || text.Contains("xiaomi") || text.Contains("redmi"))
        {
            return SmartShareDeviceKind.Phone;
        }

        return SmartShareDeviceKind.Unknown;
    }

    private static EarphoneNoiseMode? TryParseNoiseMode(string? value)
    {
        if (!int.TryParse(value, out var mode) || !Enum.IsDefined(typeof(EarphoneNoiseMode), mode))
        {
            return null;
        }

        return (EarphoneNoiseMode)mode;
    }

    private static MiracastProjectionMode TryParseMiracastMode(JsonObject device)
    {
        var node = device["currentMode"] ?? device["current_mode"];
        if (node is null || !TryReadInt32(node, out var mode) || !Enum.IsDefined(typeof(MiracastProjectionMode), mode))
        {
            return MiracastProjectionMode.Unknown;
        }

        return (MiracastProjectionMode)mode;
    }

    private static bool IsZeroCode(JsonNode? code)
    {
        if (code is not null && TryReadInt32(code, out var number))
        {
            return number == 0;
        }

        return false;
    }

    internal static string ReadFirstString(JsonObject obj, params string[] names)
    {
        foreach (var name in names)
        {
            var value = ReadString(obj[name]);
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return string.Empty;
    }

    internal static bool ReadFirstBoolean(JsonObject obj, params string[] names)
    {
        foreach (var name in names)
        {
            if (obj[name] is { } value && TryReadBooleanNode(value, out var result))
            {
                return result;
            }
        }

        return false;
    }

    internal static int ReadFirstInt32(JsonObject obj, params string[] names)
    {
        foreach (var name in names)
        {
            if (TryReadInt32(obj[name], out var value))
            {
                return value;
            }
        }

        return 0;
    }

    internal static bool TryReadFirstInt32(JsonObject obj, out int value, params string[] names)
    {
        foreach (var name in names)
        {
            if (TryReadInt32(obj[name], out value))
            {
                return true;
            }
        }

        value = 0;
        return false;
    }

    internal static string ReadString(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return string.Empty;
        }

        return value.GetValueKind() switch
        {
            JsonValueKind.String => value.GetValue<string>() ?? string.Empty,
            JsonValueKind.Number => value.ToJsonString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty,
        };
    }

    internal static int ReadInt32(JsonNode? node) => TryReadInt32(node, out var value) ? value : 0;

    internal static bool TryReadInt32(JsonNode? node, out int value)
    {
        value = 0;
        if (node is not JsonValue json)
        {
            return false;
        }

        switch (json.GetValueKind())
        {
            case JsonValueKind.Number:
                return json.TryGetValue<int>(out value);
            case JsonValueKind.String:
                return int.TryParse(json.GetValue<string>(), out value);
            default:
                return false;
        }
    }

    internal static bool TryReadUInt64(JsonNode? node, out ulong value)
    {
        value = 0;
        if (node is not JsonValue json)
        {
            return false;
        }

        switch (json.GetValueKind())
        {
            case JsonValueKind.Number:
                return json.TryGetValue<ulong>(out value);
            case JsonValueKind.String:
                return ulong.TryParse(json.GetValue<string>(), out value);
            default:
                return false;
        }
    }

    internal static bool TryReadBooleanNode(JsonNode? node, out bool value)
    {
        value = false;
        if (node is not JsonValue json)
        {
            return false;
        }

        switch (json.GetValueKind())
        {
            case JsonValueKind.True:
                value = true;
                return true;
            case JsonValueKind.False:
                return true;
            case JsonValueKind.Number:
                if (json.TryGetValue<int>(out var number))
                {
                    value = number != 0;
                    return true;
                }
                return false;
            case JsonValueKind.String:
                var text = json.GetValue<string>();
                if (bool.TryParse(text, out value))
                {
                    return true;
                }
                if (int.TryParse(text, out var parsed))
                {
                    value = parsed != 0;
                    return true;
                }
                return false;
            default:
                return false;
        }
    }
}
