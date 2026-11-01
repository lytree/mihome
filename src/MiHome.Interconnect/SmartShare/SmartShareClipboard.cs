using System.Text.Json.Nodes;

namespace MiHome.Interconnect.SmartShare;

/// <summary>剪贴板条目来源设备类型（对齐反编译 <c>XiaomiClipboard.Models.ClipboardSyncDataSource.cs</c>）。</summary>
public enum ClipboardDeviceSource
{
    Pc = 0,
    Phone = 1,
    Pad = 2,
    Tv = 3,
}

/// <summary>缩略图数据类型（对齐 <c>ThumbnailDataType.cs</c>）。</summary>
public enum ClipboardThumbnailType
{
    Image = 1,
    File = 2,
    Text = 3,
    Html = 4,
}

/// <summary>条目方向（对齐 <c>CopySource.cs</c>：本地 / 远端）。</summary>
public enum ClipboardItemSource
{
    Local = 0,
    Remote = 1,
}

/// <summary>单个缩略图（<c>thumbnailDataList.list[].thumbnailData[]</c>）。</summary>
public sealed record ClipboardThumbnail(
    ClipboardThumbnailType DataType,
    string FileName,
    string TransferData,
    bool IsCompleteData,
    long DataSize)
{
    public bool HasPayload => !string.IsNullOrEmpty(TransferData);
}

/// <summary>
/// 一条剪贴板条目（<c>relayBox.event.clipboardSync.thumbnailDataList</code> 的 <c>list[]</c> 一项，
/// A 级，反编译 <c>SmartShareRpcClient.HandleThumbnailDataList</c>）。
/// </summary>
public sealed record ClipboardItem
{
    public int SeqId { get; init; }

    public string DeviceId { get; init; } = string.Empty;

    public string DeviceName { get; init; } = string.Empty;

    public ClipboardDeviceSource DeviceType { get; init; }

    public ClipboardItemSource Source { get; init; }

    public IReadOnlyList<ClipboardThumbnail> Thumbnails { get; init; } = Array.Empty<ClipboardThumbnail>();

    public string DisplayName => string.IsNullOrWhiteSpace(DeviceName)
        ? DeviceType switch
        {
            ClipboardDeviceSource.Phone => "手机",
            ClipboardDeviceSource.Pad => "平板",
            ClipboardDeviceSource.Tv => "电视",
            _ => "电脑",
        }
        : DeviceName;

    /// <summary>条目的主缩略图（第一项）；空列表时为 null。</summary>
    public ClipboardThumbnail? Primary => Thumbnails.Count > 0 ? Thumbnails[0] : null;

    /// <summary>是否带可直接展示的文本内容。</summary>
    public bool HasText => Thumbnails.Any(static t => t.DataType is ClipboardThumbnailType.Text or ClipboardThumbnailType.Html);

    /// <summary>主缩略图类型的中文名。</summary>
    public string KindText => Primary?.DataType switch
    {
        ClipboardThumbnailType.Image => "图片",
        ClipboardThumbnailType.File => "文件",
        ClipboardThumbnailType.Html => "网页",
        ClipboardThumbnailType.Text => "文本",
        _ => "内容",
    };

    public string SourceText => Source == ClipboardItemSource.Remote ? "远端" : "本机";

    /// <summary>条目标题：文本内容 → 文件名 → 设备名（空条目给占位文案）。</summary>
    public string PreviewText
    {
        get
        {
            var text = Thumbnails.FirstOrDefault(static t => t.DataType is ClipboardThumbnailType.Text or ClipboardThumbnailType.Html && t.HasPayload);
            if (text is not null)
            {
                return Truncate(text.TransferData, 60);
            }

            var file = Thumbnails.FirstOrDefault(static t => !string.IsNullOrWhiteSpace(t.FileName));
            return file is not null ? file.FileName : Primary is not null ? DisplayName : "(空条目)";
        }
    }

    public string SizeText
    {
        get
        {
            var size = Primary?.DataSize;
            if (size is null || size <= 0)
            {
                return string.Empty;
            }

            return size.Value switch
            {
                < 1024 => $"{size} B",
                < 1024 * 1024 => $"{size.Value / 1024d:F1} KB",
                _ => $"{size.Value / (1024d * 1024d):F1} MB",
            };
        }
    }

    /// <summary>一行副标题：设备 · 方向 · 类型（有大小再加大小）。</summary>
    public string MetaText => SizeText.Length == 0
        ? $"{DisplayName} · {SourceText} · {KindText}"
        : $"{DisplayName} · {SourceText} · {KindText} · {SizeText}";

    private static string Truncate(string value, int max)
    {
        var text = value.Replace('\r', ' ').Replace('\n', ' ');
        return text.Length <= max ? text : text[..max] + "…";
    }
}

/// <summary>
/// 剪贴板条目列表解析（<c>list[]</c> 形状）。证据：A 级，反编译
/// <c>XiaomiClipboard/XiaomiClipboard.Interop/SmartShareRpcClient.cs:265–325</c>。
/// </summary>
public static class ClipboardProtocol
{
    /// <summary>解析 <c>{list:[…]}</c>；也接受裸数组与 <c>result</c> 信封。</summary>
    public static IReadOnlyList<ClipboardItem> ParseItems(JsonNode? payload)
    {
        var node = SmartShareJson.Unwrap(payload);
        var array = node switch
        {
            JsonArray direct => direct,
            JsonObject obj when obj["list"] is JsonArray list => list,
            _ => null,
        };

        if (array is null)
        {
            return Array.Empty<ClipboardItem>();
        }

        var items = new List<ClipboardItem>(array.Count);
        foreach (var node2 in array)
        {
            if (node2 is JsonObject obj)
            {
                items.Add(ParseItem(obj));
            }
        }

        return items;
    }

    public static ClipboardItem ParseItem(JsonObject obj)
    {
        var thumbnails = new List<ClipboardThumbnail>();
        if (obj["thumbnailData"] is JsonArray data)
        {
            foreach (var entry in data)
            {
                if (entry is not JsonObject thumb)
                {
                    continue;
                }

                thumbnails.Add(new ClipboardThumbnail(
                    ParseThumbnailType(ReadInt(thumb["dataType"])),
                    ReadText(thumb["fileName"]),
                    ReadText(thumb["transferData"]),
                    ReadBoolean(thumb["isCompleteData"]),
                    ReadLong(thumb["dataSize"])));
            }
        }

        return new ClipboardItem
        {
            SeqId = ReadInt(obj["seqId"]),
            DeviceId = ReadText(obj["deviceId"]),
            DeviceName = ReadText(obj["deviceName"]),
            DeviceType = ParseDeviceSource(ReadInt(obj["deviceType"])),
            Source = ReadInt(obj["source"]) == (int)ClipboardItemSource.Remote
                ? ClipboardItemSource.Remote
                : ClipboardItemSource.Local,
            Thumbnails = thumbnails,
        };
    }

    /// <summary>设备类型码（越界回落 <see cref="ClipboardDeviceSource.Pc"/>，与 <c>ReadEnumOrDefault</c> 一致）。</summary>
    public static ClipboardDeviceSource ParseDeviceSource(int value)
        => value is >= 0 and <= 3 ? (ClipboardDeviceSource)value : ClipboardDeviceSource.Pc;

    /// <summary>缩略图类型码（越界回落 <see cref="ClipboardThumbnailType.Text"/>）。</summary>
    public static ClipboardThumbnailType ParseThumbnailType(int value)
        => value is >= 1 and <= 4 ? (ClipboardThumbnailType)value : ClipboardThumbnailType.Text;

    private static string ReadText(JsonNode? node) => SmartShareJson.ReadString(node);

    private static int ReadInt(JsonNode? node) => SmartShareJson.TryReadInt32(node, out var value) ? value : 0;

    private static long ReadLong(JsonNode? node)
        => SmartShareJson.TryReadUInt64(node, out var value) ? (long)value : ReadInt(node);

    private static bool ReadBoolean(JsonNode? node)
        => SmartShareJson.TryReadBooleanNode(node, out var value) && value;
}
