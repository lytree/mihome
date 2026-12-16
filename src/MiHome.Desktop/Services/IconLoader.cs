using System.Windows;
using System.Windows.Media;

namespace MiHome.Desktop.Services;

/// <summary>
/// 控制中心 SVG 图标的解析：<c>btnicon/midrop_normal</c> 这类相对名 → 程序集内的
/// <c>Themes/Icons.generated.xaml</c>（DrawingImage 资源，由 <c>tools/SvgIconGen</c> 构建期生成）。
/// </summary>
/// <remarks>
/// 运行时不再读 SVG 文件 / 不再引用 SharpVectors：构建期已把每个图标转成保留
/// 画刷 / 画笔的 DrawingGroup。图标目录更新（小米电脑管家升级换了图标）后重跑
/// <c>dotnet run --project tools/SvgIconGen</c> 重新生成。
/// 其中 <c>btnicon</c> 有 <c>Light</c> / <c>Dark</c> 两套：深色那套把描边改成白色，
/// 深色主题下必须换用，否则图标在黑底上完全看不见。
/// </remarks>
public static class IconLoader
{
    private static ResourceDictionary? _catalog;

    /// <summary>编译进程序集的图标目录（懒加载：第一次用图标才解析 BAML）。</summary>
    private static ResourceDictionary Catalog => _catalog ??= new()
    {
        Source = new Uri("pack://application:,,,/Themes/Icons.generated.xaml"),
    };

    /// <summary>按当前主题解析图标；目录里没有对应条目时返回 <c>null</c>。</summary>
    public static DrawingImage? Resolve(string? icon)
    {
        if (string.IsNullOrWhiteSpace(icon))
        {
            return null;
        }

        var normalized = Normalize(icon);
        if (TryVariant(normalized, out var variantKey)
            && Catalog.Contains(variantKey))
        {
            return (DrawingImage)Catalog[variantKey];
        }

        return Catalog.Contains(normalized) ? (DrawingImage)Catalog[normalized] : null;
    }

    private static string Normalize(string icon)
    {
        var normalized = icon.Replace('\\', '/').Trim();
        if (normalized.StartsWith("icons/", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized["icons/".Length..];
        }

        if (normalized.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^".svg".Length];
        }

        return normalized;
    }

    /// <summary>
    /// 找当前主题的主题变体键：<c>btnicon/Dark/xxx</c> / <c>btnicon/Light/xxx</c>。
    /// </summary>
    /// <remarks>
    /// 小米电脑管家的图标只有少数在根目录有通用版本，其余只存在于 Light / Dark 两套目录里
    /// （例如 <c>Notebook</c>、<c>XiaoaiApp</c>），所以浅色主题也必须先查 <c>Light/</c>。
    /// </remarks>
    private static bool TryVariant(string normalized, out string key)
    {
        key = string.Empty;
        var slash = normalized.IndexOf('/');
        if (slash <= 0)
        {
            return false;
        }

        var folder = ThemeService.IsDark ? "Dark" : "Light";
        key = string.Concat(normalized[..slash], "/", folder, "/", normalized[(slash + 1)..]);
        return true;
    }
}
