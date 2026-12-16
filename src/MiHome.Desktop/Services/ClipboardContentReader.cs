using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;

namespace MiHome.Desktop.Services;

/// <summary>当前系统剪贴板内容的一条只读快照。</summary>
/// <param name="Kind">内容类型：<c>text</c> / <c>files</c> / <c>image</c> / <c>empty</c> / <c>busy</c>。</param>
/// <param name="Text">给界面直接显示的预览文本（已按行数与长度裁剪）。</param>
/// <param name="Meta">类型与规模，例如「文本 · 128 字」「文件 · 2 个」。</param>
/// <param name="HasContent">剪贴板里是否有可展示的内容。</param>
/// <param name="Image">剪贴板里是图片时的缩略图（已 Freeze，可跨线程读）；其它类型为 <c>null</c>。</param>
public readonly record struct ClipboardContentPreview(
    string Kind,
    string Text,
    string Meta,
    bool HasContent,
    BitmapSource? Image = null);

/// <summary>
/// 读取**当前**系统剪贴板内容用于界面展示。
/// </summary>
/// <remarks>
/// 只读：不监听变化、不留历史、不落盘，也不参与跨设备同步（同步本身由小米电脑管家负责）。
/// 手机复制的内容由原生宿主写进本机剪贴板，所以这里读到的就是「跨设备剪贴板」到手的内容。
/// 必须在 STA（界面）线程调用；剪贴板被别的程序独占时返回 <c>busy</c> 而不是抛异常。
/// </remarks>
public static class ClipboardContentReader
{
    /// <summary>预览最多展示的字符数（超出截断并补省略号）。</summary>
    private const int MaxPreviewLength = 280;

    /// <summary>默认预览行数（概览卡片按自己的高度传更小的值）。</summary>
    private const int DefaultPreviewLines = 4;

    private static readonly object Gate = new();
    private static uint _cachedSequence;
    private static int _cachedLines;
    private static ClipboardContentPreview _cached;

    /// <summary>读一次当前剪贴板；调用方线程需为 STA。</summary>
    /// <param name="maxLines">预览最多显示几行（由调用方按控件高度决定，避免文字被裁掉半行）。</param>
    /// <remarks>
    /// 用 <c>GetClipboardSequenceNumber</c> 做缓存：界面每 2 秒回读一次，
    /// 内容没变时直接返回上次结果，不会反复解码那张图片（大图解码一次要几十毫秒）。
    /// </remarks>
    public static ClipboardContentPreview Read(int maxLines = DefaultPreviewLines)
    {
        var lines = Math.Max(1, maxLines);
        var sequence = GetClipboardSequenceNumber();
        if (sequence != 0)
        {
            lock (Gate)
            {
                if (sequence == _cachedSequence && lines == _cachedLines)
                {
                    return _cached;
                }
            }
        }

        var preview = ReadCore(lines);

        // 「被占用」是一次性失败，不写进缓存：下一次回读要重新尝试
        if (sequence != 0 && preview.Kind != "busy")
        {
            lock (Gate)
            {
                _cachedSequence = sequence;
                _cachedLines = lines;
                _cached = preview;
            }
        }

        return preview;
    }

    private static ClipboardContentPreview ReadCore(int maxLines)
    {
        try
        {
            if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
            {
                var raw = Clipboard.GetText(TextDataFormat.UnicodeText);
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    var text = Trim(raw, maxLines);
                    return new ClipboardContentPreview(
                        "text",
                        text,
                        $"文本 · {raw.Length} 字",
                        true);
                }
            }

            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList();
                if (files.Count > 0)
                {
                    var names = files.Cast<string>()
                        .Select(path => Path.GetFileName(path))
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .Take(3)
                        .ToArray();

                    var text = string.Join("\n", names);
                    if (files.Count > names.Length)
                    {
                        text += $"\n…另有 {files.Count - names.Length} 个文件";
                    }

                    return new ClipboardContentPreview(
                        "files",
                        text,
                        $"文件 · {files.Count} 个",
                        true);
                }
            }

            if (Clipboard.ContainsImage())
            {
                var image = Clipboard.GetImage();
                image?.Freeze();
                return new ClipboardContentPreview(
                    "image",
                    "剪贴板里是一张图片",
                    image is null ? "图片" : $"图片 · {image.PixelWidth}×{image.PixelHeight}",
                    true,
                    image);
            }

            return new ClipboardContentPreview("empty", "剪贴板为空", "空", false);
        }
        catch (ExternalException)
        {
            // 剪贴板同一时刻只允许一个占用者：别的程序正在写入时先给一句可读的提示
            return new ClipboardContentPreview("busy", "剪贴板正被其他程序占用", "读取失败", false);
        }
    }

    /// <summary>压掉多余空行并按行数 / 长度裁剪，保留原文的换行结构。</summary>
    private static string Trim(string raw, int maxLines)
    {
        var builder = new StringBuilder(Math.Min(raw.Length, MaxPreviewLength + 1));
        var lines = 0;
        var skipBlank = false;

        foreach (var line in raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var trimmed = line.TrimEnd();
            if (trimmed.Length == 0)
            {
                // 连续空行只留一个
                if (skipBlank || builder.Length == 0)
                {
                    continue;
                }

                skipBlank = true;
                builder.Append('\n');
                continue;
            }

            skipBlank = false;
            if (lines >= maxLines)
            {
                builder.Append('…');
                return builder.ToString();
            }

            if (builder.Length > 0 && builder[^1] != '\n')
            {
                builder.Append('\n');
            }

            var available = MaxPreviewLength - builder.Length;
            if (available <= 0)
            {
                builder.Append('…');
                return builder.ToString();
            }

            builder.Append(trimmed.Length <= available ? trimmed : trimmed[..available] + "…");
            lines++;

            if (builder.Length >= MaxPreviewLength)
            {
                return builder.ToString();
            }
        }

        return builder.ToString().TrimEnd('\n');
    }

    /// <summary>剪贴板内容变更序号（每次 SetClipboardData 递增）；取不到时返回 0。</summary>
    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();
}
