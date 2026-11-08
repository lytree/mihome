using Microsoft.Win32;

namespace MiHome.Interconnect.Hosting;

/// <summary>原生宿主位置与来源。</summary>
public sealed record NativeHostLocation(string Path, string Source)
{
    /// <summary>同目录的投屏窗口进程（HC 用 <c>MiScreenShare.exe</c> 渲染共享画面）。</summary>
    public string? MirrorExecutablePath
    {
        get
        {
            var directory = System.IO.Path.GetDirectoryName(Path);
            if (directory is null)
            {
                return null;
            }

            var mirror = System.IO.Path.Combine(directory, MirrorProcess.Name + ".exe");
            return File.Exists(mirror) ? mirror : null;
        }
    }
}

/// <summary>
/// 定位 HC 原生宿主 <c>MiPcContinuity.exe</c>：显式配置 → 随包目录 → 注册表 App Paths → 标准安装目录扫描。
/// 全部基于 BCL，保持跨平台可构建（非 Windows 只做路径存在性判断）。
/// </summary>
public static class NativeHostLocator
{
    public const string ExeName = "MiPcContinuity.exe";

    /// <summary>随包布局：产物目录下的 <c>native-interconnect/win32/</c>（由 Desktop csproj 复制）。</summary>
    private static readonly string BundledRelativePath =
        Path.Combine("native-interconnect", "win32", ExeName);

    /// <summary>仓库布局：<c>&lt;repo&gt;/runtime/native-interconnect/win32/</c>（开发期向上找）。</summary>
    private static readonly string RepoBundledRelativePath =
        Path.Combine("runtime", "native-interconnect", "win32", ExeName);

    private static readonly string RelativeWindowHost =
        Path.Combine("resources", "native-interconnect", "win32", ExeName);

    private static readonly string[] RelativeCandidates =
    [
        RelativeWindowHost,
        Path.Combine("native-interconnect", "win32", ExeName),
        Path.Combine("resources", "native-interconnect", ExeName),
        ExeName,
    ];

    public static NativeHostLocation? Locate(string? configuredPath = null, IEnumerable<string>? extraRoots = null)
    {
        var configured = FromConfiguredPath(configuredPath);
        if (configured is not null)
        {
            return configured;
        }

        var bundled = FromBundledDirectory();
        if (bundled is not null)
        {
            return bundled;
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

    /// <summary>在一个根目录下找（先版本目录、再直接子路径）；测试可直接调。</summary>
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

        // HC 的标准布局是 <root>\HyperConnect\<版本>\resources\...
        var hyperConnect = Path.Combine(root, "HyperConnect");
        if (Directory.Exists(hyperConnect))
        {
            var nested = LocateVersionDirectories(hyperConnect, source);
            if (nested is not null)
            {
                return nested;
            }
        }

        return LocateVersionDirectories(root, source);
    }

    private static NativeHostLocation? LocateVersionDirectories(string root, string source)
    {
        var candidates = Directory
            .EnumerateDirectories(root)
            .Select(path => (Path: path, Version: ExtractVersion(Path.GetFileName(path))))
            .OrderByDescending(item => item.Version ?? new Version(0, 0))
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
            var exe = FindInDirectory(path);
            return exe is null ? null : new NativeHostLocation(exe, "配置");
        }

        return null;
    }

    /// <summary>
    /// 随包宿主：先看产物目录下的 <c>native-interconnect\win32\</c>，再从产物目录往上找
    /// <c>&lt;repo&gt;/runtime/native-interconnect/win32</c>（开发期直接 dotnet run 时命中）。
    /// </summary>
    public static NativeHostLocation? FromBundledDirectory(string? baseDirectory = null)
    {
        var root = baseDirectory ?? AppContext.BaseDirectory;
        if (!string.IsNullOrWhiteSpace(root))
        {
            var direct = System.IO.Path.Combine(root, BundledRelativePath);
            if (System.IO.File.Exists(direct))
            {
                return new NativeHostLocation(direct, "随包");
            }
        }

        var directory = new DirectoryInfo(root ?? string.Empty);
        for (var depth = 0; depth < 8 && directory is not null; depth++, directory = directory.Parent)
        {
            var candidate = System.IO.Path.Combine(directory.FullName, RepoBundledRelativePath);
            if (System.IO.File.Exists(candidate))
            {
                return new NativeHostLocation(candidate, "随包（仓库 runtime/）");
            }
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
