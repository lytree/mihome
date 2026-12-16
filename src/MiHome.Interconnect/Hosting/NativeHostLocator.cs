using Microsoft.Win32;

namespace MiHome.Interconnect.Hosting;

/// <summary>原生宿主（<c>MiPcContinuity.exe</c>）位置与命中来源。</summary>
public sealed record NativeHostLocation(string Path, string Source)
{
    /// <summary>所在版本目录（形如 <c>2.0.5.610</c>）；路径里读不出时为 null。</summary>
    public string? VersionDirectory
    {
        get
        {
            var directory = System.IO.Path.GetDirectoryName(Path);
            while (!string.IsNullOrEmpty(directory))
            {
                if (System.Version.TryParse(System.IO.Path.GetFileName(directory), out _))
                {
                    return System.IO.Path.GetFileName(directory);
                }

                directory = System.IO.Path.GetDirectoryName(directory);
            }

            return null;
        }
    }
}

/// <summary>
/// 定位小米互联服务（HyperConnect）的原生宿主 <c>MiPcContinuity.exe</c>：
/// 显式配置 → 注册表 App Paths → 标准安装目录扫描（取版本号最大的一个）。
/// <para>
/// 只认系统安装版（随包原生运行时 2026-11-12 已移除）：本机实测
/// <c>C:\Program Files\MI\HyperConnect\2.0.5.610\resources\native-interconnect\win32\MiPcContinuity.exe</c>。
/// </para>
/// <para>
/// 全部基于 BCL，保持跨平台可构建（非 Windows 只做路径存在性判断）。
/// </para>
/// </summary>
public static class NativeHostLocator
{
    public const string ExeName = "MiPcContinuity.exe";

    /// <summary>HC 安装根：<c>&lt;root&gt;\HyperConnect\&lt;版本&gt;\resources\native-interconnect\win32\</c>。</summary>
    private const string ProductDirectoryName = "HyperConnect";

    private static readonly string[] RelativeCandidates =
    [
        Path.Combine("resources", "native-interconnect", "win32", ExeName),
        Path.Combine("native-interconnect", "win32", ExeName),
        Path.Combine("resources", "native-interconnect", ExeName),
        ExeName,
    ];

    /// <summary>定位宿主；<paramref name="configuredPath"/> 可以是 exe 路径，也可以是版本目录。</summary>
    public static NativeHostLocation? Locate(string? configuredPath = null, IEnumerable<string>? extraRoots = null)
    {
        var configured = FromConfiguredPath(configuredPath);
        if (configured is not null)
        {
            return configured;
        }

        var registry = FromAppPaths();
        if (registry is not null)
        {
            return registry;
        }

        foreach (var (root, source) in StandardRoots(extraRoots))
        {
            var found = LocateUnderRoot(root, source);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// 在一个根目录下找：先看直接子路径（根目录本身就是版本目录），
    /// 再看 <c>&lt;root&gt;\HyperConnect\&lt;版本&gt;</c>，最后按版本号排序扫子目录。测试可直接调。
    /// </summary>
    public static NativeHostLocation? LocateUnderRoot(string root, string source)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            return null;
        }

        var direct = FindInDirectory(root);
        if (direct is not null)
        {
            return new NativeHostLocation(direct, source);
        }

        // 标准布局：<root>\HyperConnect\<版本>\resources\...
        var product = Path.Combine(root, ProductDirectoryName);
        if (Directory.Exists(product))
        {
            var nested = LocateVersionDirectories(product, source);
            if (nested is not null)
            {
                return nested;
            }
        }

        return LocateVersionDirectories(root, source);
    }

    /// <summary>在一个具体目录下按 HC 已知相对路径找 exe。</summary>
    public static string? FindInDirectory(string directory)
    {
        foreach (var relative in RelativeCandidates)
        {
            var path = Path.Combine(directory, relative);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private static NativeHostLocation? LocateVersionDirectories(string root, string source)
    {
        var candidates = Directory
            .EnumerateDirectories(root)
            .Select(path => (Path: path, Version: ExtractVersion(Path.GetFileName(path))))
            .Where(item => item.Version is not null)
            .OrderByDescending(item => item.Version)
            .ThenByDescending(item => item.Path, StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in candidates)
        {
            var exe = FindInDirectory(candidate.Path);
            if (exe is not null)
            {
                return new NativeHostLocation(exe, source);
            }
        }

        return null;
    }

    private static NativeHostLocation? FromConfiguredPath(string? configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            return null;
        }

        var path = configuredPath.Trim().Trim('"');
        if (File.Exists(path))
        {
            return string.Equals(Path.GetFileName(path), ExeName, StringComparison.OrdinalIgnoreCase)
                ? new NativeHostLocation(path, "配置")
                : null;
        }

        if (Directory.Exists(path))
        {
            var exe = FindInDirectory(path) ?? LocateUnderRoot(path, "配置")?.Path;
            return exe is null ? null : new NativeHostLocation(exe, "配置");
        }

        return null;
    }

    private static NativeHostLocation? FromAppPaths()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            var keys = new[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + ExeName,
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\" + ExeName,
            };

            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                foreach (var subKey in keys)
                {
                    using var key = hive.OpenSubKey(subKey);
                    var value = key?.GetValue(null) as string;
                    if (!string.IsNullOrWhiteSpace(value) && File.Exists(value))
                    {
                        return new NativeHostLocation(value, "注册表 App Paths");
                    }
                }
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static IEnumerable<(string Root, string Source)> StandardRoots(IEnumerable<string>? extraRoots)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in BuildStandardRoots())
        {
            if (!string.IsNullOrWhiteSpace(item.Root) && seen.Add(item.Root))
            {
                yield return item;
            }
        }

        if (extraRoots is null)
        {
            yield break;
        }

        foreach (var root in extraRoots)
        {
            if (!string.IsNullOrWhiteSpace(root) && seen.Add(root))
            {
                yield return (root, "扫描目录");
            }
        }
    }

    private static IEnumerable<(string Root, string Source)> BuildStandardRoots()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var commonAppData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        yield return (Path.Combine(programFiles, "MI"), "Program Files\\MI");
        var programW6432 = Environment.GetEnvironmentVariable("ProgramW6432");
        if (!string.IsNullOrWhiteSpace(programW6432))
        {
            yield return (Path.Combine(programW6432, "MI"), "%ProgramW6432%\\MI");
        }
        yield return (Path.Combine(programFilesX86, "MI"), "Program Files (x86)\\MI");
        yield return (Path.Combine(localAppData, "MI"), "LocalAppData\\MI");
        yield return (Path.Combine(localAppData, "Programs", "MI"), "LocalAppData\\Programs\\MI");
        yield return (Path.Combine(commonAppData, "MI"), "ProgramData\\MI");
    }

    /// <summary>把 <c>2.0.5.610</c> 这类目录名解析成可排序的版本；解析不出返回 null。</summary>
    private static Version? ExtractVersion(string text)
    {
        var digits = new List<int>();
        var current = 0;
        var hasDigits = false;

        foreach (var ch in text)
        {
            if (char.IsDigit(ch))
            {
                current = current * 10 + (ch - '0');
                hasDigits = true;
            }
            else if (hasDigits)
            {
                digits.Add(current);
                current = 0;
                hasDigits = false;
            }
        }

        if (hasDigits)
        {
            digits.Add(current);
        }

        if (digits.Count == 0)
        {
            return null;
        }

        while (digits.Count < 4)
        {
            digits.Add(0);
        }

        return new Version(
            Math.Min(digits[0], 65534),
            Math.Min(digits[1], 65534),
            Math.Min(digits[2], 65534),
            Math.Min(digits[3], 65534));
    }
}
