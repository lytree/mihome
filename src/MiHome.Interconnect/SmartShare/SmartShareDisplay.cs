using System.Text.Json.Nodes;

namespace MiHome.Interconnect.SmartShare;

/// <summary>
/// 一档显示器分辨率（<c>system.display.getSettings</c> 的 <c>resolutions[]</c> 一项）。
/// 字段名来自宿主字符串表：<c>width</c>/<c>height</c>/<c>frequency</c>/<c>monitorId</c>/<c>current</c>
/// （<c>_re/XiaomiPCManager/02-native/strings/MiSmartShareHost.exe.strings.txt</c>，B 级）。
/// </summary>
public sealed record DisplayResolution(int Width, int Height, int? Frequency = null)
{
    public string DisplayText => Frequency is { } hz ? $"{Width} × {Height} @ {hz}Hz" : $"{Width} × {Height}";
}

/// <summary>
/// 本机显示设置（<c>system.display.getSettings</c>）。分辨率/缩放直接决定扩展屏与协同画面的渲染规格，
/// 因此归在「屏幕扩展」支撑层，而不是系统工具。
/// <para>
/// 逆向证据：宿主字符串表里 <c>getSettings</c> 紧邻 <c>resolutions</c>/<c>scalePercent</c>/<c>scaleOptions</c>/
/// <c>monitorId</c>/<c>current</c>（B 级，无客户端调用点，字段名比结构更确定）。
/// </para>
/// </summary>
public sealed record DisplaySettings
{
    public string MonitorId { get; init; } = string.Empty;

    public DisplayResolution? Current { get; init; }

    public IReadOnlyList<DisplayResolution> Resolutions { get; init; } = Array.Empty<DisplayResolution>();

    public int? ScalePercent { get; init; }

    public IReadOnlyList<int> ScaleOptions { get; init; } = Array.Empty<int>();

    public bool HasResolutions => Resolutions.Count > 0;
}

/// <summary>显示设置负载解析（<c>resolutions[]</c> / <c>current</c> / <c>scaleOptions[]</code>）。</summary>
public static class DisplayProtocol
{
    public static DisplaySettings ParseSettings(JsonNode? payload)
    {
        var node = SmartShareJson.Unwrap(payload);
        if (node is not JsonObject obj)
        {
            return new DisplaySettings();
        }

        return new DisplaySettings
        {
            MonitorId = SmartShareJson.ReadFirstString(obj, "monitorId", "monitor_id"),
            Current = ParseResolution(obj["current"]),
            Resolutions = ParseResolutions(obj["resolutions"]),
            ScalePercent = SmartShareJson.TryReadInt32(obj["scalePercent"], out var scale)
                ? scale
                : null,
            ScaleOptions = ParseScaleOptions(obj["scaleOptions"]),
        };
    }

    /// <summary>单个分辨率对象；非对象或宽高非法时返回 null。</summary>
    public static DisplayResolution? ParseResolution(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return null;
        }

        if (!SmartShareJson.TryReadInt32(obj["width"], out var width) || width <= 0)
        {
            return null;
        }

        if (!SmartShareJson.TryReadInt32(obj["height"], out var height) || height <= 0)
        {
            return null;
        }

        var frequency = SmartShareJson.TryReadInt32(obj["frequency"], out var hz) && hz > 0 ? hz : (int?)null;
        return new DisplayResolution(width, height, frequency);
    }

    public static IReadOnlyList<DisplayResolution> ParseResolutions(JsonNode? node)
    {
        if (node is not JsonArray array)
        {
            return Array.Empty<DisplayResolution>();
        }

        var list = new List<DisplayResolution>(array.Count);
        foreach (var item in array)
        {
            if (ParseResolution(item) is { } resolution)
            {
                list.Add(resolution);
            }
        }

        return list;
    }

    public static IReadOnlyList<int> ParseScaleOptions(JsonNode? node)
    {
        if (node is not JsonArray array)
        {
            return Array.Empty<int>();
        }

        var list = new List<int>(array.Count);
        foreach (var item in array)
        {
            if (SmartShareJson.TryReadInt32(item, out var value) && value > 0)
            {
                list.Add(value);
            }
        }

        return list;
    }
}
