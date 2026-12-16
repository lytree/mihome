// 构建期工具：把 src/MiHome.Desktop/Assets/icons 下的 SVG 图标批量转成 WPF DrawingGroup，
// 产出 src/MiHome.Desktop/Themes/Icons.generated.xaml（DrawingImage 资源字典）。
// 运行时 SvgIcon 只查这份目录，不再引用 SharpVectors / 不再解析 SVG 文件。
// 图标更新（小米电脑管家升级换了图标）后重跑一次：dotnet run --project tools/SvgIconGen
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Markup;
using System.Windows.Media;
using SharpVectors.Converters;
using SharpVectors.Renderers.Wpf;

internal static partial class Program
{
    [STAThread]
    private static int Main()
    {
        var root = FindRepoRoot();
        var iconsDir = Path.Combine(root, "src", "MiHome.Desktop", "Assets", "icons");
        var outFile = Path.Combine(root, "src", "MiHome.Desktop", "Themes", "Icons.generated.xaml");
        if (!Directory.Exists(iconsDir))
        {
            Console.Error.WriteLine($"图标目录不存在：{iconsDir}");
            return 1;
        }

        var files = Directory.EnumerateFiles(iconsDir, "*.svg", SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var settings = new WpfDrawingSettings();
        var builder = new StringBuilder();
        // 内嵌位图（少数图标在 SVG 里嵌 base64 PNG）落在独立目录，每次生成前清空防残留
        var bitmapDir = Path.Combine(root, "src", "MiHome.Desktop", "Assets", "genicons");
        if (Directory.Exists(bitmapDir))
        {
            Directory.Delete(bitmapDir, true);
        }
        builder.AppendLine("<!-- 由 tools/SvgIconGen 生成，请勿手工编辑：源是 Assets/icons 下的 SVG。 -->");
        builder.AppendLine("<ResourceDictionary");
        builder.AppendLine("    xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"");
        builder.AppendLine("    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">");

        var ok = 0;
        var skipped = new List<string>();
        foreach (var file in files)
        {
            var key = Path.GetRelativePath(iconsDir, file)
                .Replace('\\', '/')[..^".svg".Length];
            try
            {
                // 与 SvgViewbox 同一条转换管线（FileSvgReader），保证图标渲染输出一致。
                DrawingGroup drawing;
                using (var reader = new FileSvgReader(settings))
                {
                    drawing = reader.Read(file);
                }

                if (drawing is null)
                {
                    skipped.Add(key);
                    continue;
                }

                // XamlWriter.Save 保留每个子路径的 Geometry / 画刷 / 画笔（即 SvgViewbox
                // 运行时同一套渲染输出）。但输出里会带 SharpVectors 的附加属性
                // SvgLink.Key（运行时已无 SharpVectors 程序集，MC3072 解析会失败），
                // 连同其命名空间声明一起剥掉——它只是渲染时的图层标记，不影响视觉。
                var body = XamlWriter.Save(drawing);
                body = NamespaceRegex().Replace(body, string.Empty);
                body = SvgLinkRegex().Replace(body, string.Empty);
                body = ReplaceEmbeddedBitmaps(body, key, bitmapDir);
                builder.AppendLine($"  <DrawingImage x:Key=\"{key}\">");
                builder.AppendLine("    <DrawingImage.Drawing>");
                builder.AppendLine($"      {body}");
                builder.AppendLine("    </DrawingImage.Drawing>");
                builder.AppendLine("  </DrawingImage>");
                ok++;
            }
            catch (Exception ex)
            {
                skipped.Add($"{key}（{ex.GetType().Name}: {ex.Message}）");
            }
        }

        builder.AppendLine("</ResourceDictionary>");
        Directory.CreateDirectory(Path.GetDirectoryName(outFile)!);
        File.WriteAllText(outFile, builder.ToString(), new UTF8Encoding(false));

        Console.WriteLine($"已生成：{outFile}");
        Console.WriteLine($"图标 {ok}/{files.Count}，输出 {builder.Length / 1024.0:F0} KB");
        foreach (var item in skipped)
        {
            Console.WriteLine($"  跳过：{item}");
        }

        return skipped.Count == 0 ? 0 : 0; // 跳过的图标运行时表现为缺图，不阻断生成
    }

    /// <summary>剥掉 XamlWriter 输出里的 SharpVectors 命名空间声明。</summary>
    [GeneratedRegex(@"\s+xmlns:[a-zA-Z0-9]+=""http://sharpvectors\.codeplex\.com/runtime/""")]
    private static partial Regex NamespaceRegex();
    /// <summary>剥掉 SharpVectors 附加属性（SvgLink.Key / SvgObject.Id / SvgObject.UniqueId，
    /// 前缀随序列化顺序变化，不能写死）；都只是渲染期的标记，不影响视觉。</summary>
    [GeneratedRegex(@"\s+[a-zA-Z0-9]+:(?:SvgLink|SvgObject)\.[A-Za-z]+=""[^""]*""")]
    private static partial Regex SvgLinkRegex();

    /// <summary>SVG 里的内嵌 base64 位图被序列化成 SharpVectors 专有类型
    /// EmbeddedBitmapSource（运行时没有该程序集，解析会失败）：解码成 PNG 落到
    /// Assets/genicons/，换成标准 BitmapImage 引用；DecodePixelWidth 限制解码尺寸，
    /// 避免 2000×2000 的源图按原尺寸占住内存。</summary>
    [GeneratedRegex(@"<[a-zA-Z0-9]+:EmbeddedBitmapSource\s+Data=""([^""]+)""[^>]*/>")]
    private static partial Regex EmbeddedBitmapRegex();

    private static string ReplaceEmbeddedBitmaps(string body, string key, string bitmapDir)
    {
        var index = 0;
        return EmbeddedBitmapRegex().Replace(body, match =>
        {
            var png = Convert.FromBase64String(match.Groups[1].Value);
            // 文件名用内容哈希：同一个图标 Light / Dark 变体内嵌同一张位图时只落一份盘
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(png));
            var name = $"{hash[..16].ToLowerInvariant()}.png";
            Directory.CreateDirectory(bitmapDir);
            var path = Path.Combine(bitmapDir, name);
            if (!File.Exists(path))
            {
                File.WriteAllBytes(path, png);
            }

            return $"<BitmapImage DecodePixelWidth=\"128\" "
                + $"UriSource=\"pack://application:,,,/Assets/genicons/{name}\" />";
        });
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MiHome.sln")))
        {
            dir = dir.Parent!;
        }

        if (dir is null)
        {
            throw new InvalidOperationException("没找到仓库根（MiHome.sln）");
        }

        return dir.FullName;
    }
}
