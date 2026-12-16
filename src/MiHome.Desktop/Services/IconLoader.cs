using System.IO;
using AwAUI.Svg;

namespace MiHome.Desktop.Services;

/// <summary>
/// SVG 图标的路径解析与解析缓存：<c>btnicon/midrop_normal</c> 这类相对名 → 磁盘上的 .svg。
/// </summary>
/// <remarks>
/// 图标来自小米电脑管家安装目录（ControlCenter/Assets），随产物复制到 <c>Assets/icons</c>。
/// 其中 <c>btnicon</c> 有 <c>Light</c> / <c>Dark</c> 两套：深色那套把描边改成白色，
/// 深色主题下必须换用，否则图标在黑底上完全看不见。
/// </remarks>
public static class IconLoader
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Assets", "icons");
    private static readonly Dictionary<string, SvgDocument?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

    /// <summary>按当前主题解析图标文件路径；文件不存在时返回 <c>null</c>。</summary>
    public static string? Resolve(string? icon)
    {
        if (string.IsNullOrWhiteSpace(icon))
        {
            return null;
        }

        var normalized = icon.Replace('\\', '/').Trim();
        if (normalized.StartsWith("icons/", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized["icons/".Length..];
        }

        if (!normalized.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
        {
            normalized += ".svg";
        }

        if (TryVariant(normalized, out var variant))
        {
            return variant;
        }

        var path = Path.Combine(Root, normalized.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(path) ? path : null;
    }

    /// <summary>按当前主题加载并缓存 <see cref="SvgDocument"/>；找不到或解析失败时返回 <c>null</c>。</summary>
    public static SvgDocument? Load(string? icon)
    {
        var path = Resolve(icon);
        if (path is null)
        {
            return null;
        }

        lock (Gate)
        {
            if (Cache.TryGetValue(path, out var cached))
            {
                return cached;
            }
        }

        SvgDocument? document = null;
        try
        {
            document = SvgDocument.Parse(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"SVG 图标解析失败（{icon}）：{ex.Message}");
        }

        lock (Gate)
        {
            Cache[path] = document;
        }

        return document;
    }

    /// <summary>清空缓存（主题切换或热重载时用）。</summary>
    public static void ClearCache()
    {
        lock (Gate)
        {
            Cache.Clear();
        }
    }

    /// <summary>
    /// 找当前主题的主题变体：<c>btnicon/Dark/xxx.svg</c> / <c>btnicon/Light/xxx.svg</c>。
    /// </summary>
    /// <remarks>
    /// 小米电脑管家的图标只有少数在根目录有通用版本，其余只存在于 Light / Dark 两套目录里
    /// （例如 <c>Notebook</c>、<c>XiaoaiApp</c>），所以浅色主题也必须先查 <c>Light/</c>。
    /// </remarks>
    private static bool TryVariant(string normalized, out string path)
    {
        path = string.Empty;
        var slash = normalized.IndexOf('/');
        if (slash <= 0)
        {
            return false;
        }

        var folder = ThemeService.IsDark ? "Dark" : "Light";
        var candidate = string.Concat(
            normalized[..slash], "/", folder, "/", normalized[(slash + 1)..]);
        var full = Path.Combine(Root, candidate.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(full))
        {
            return false;
        }

        path = full;
        return true;
    }
}
