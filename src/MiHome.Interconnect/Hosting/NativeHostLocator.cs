using System.Runtime.InteropServices;
using System.Text;

namespace MiHome.Interconnect.Hosting;

/// <summary>定位到的原生宿主。</summary>
/// <param name="Path">MiPcContinuity.exe 的完整路径。</param>
/// <param name="Source">命中来源，便于设置页排障（configured / registry:app-paths / registry:install-path / scan）。</param>
public sealed record NativeHostLocation(string Path, string Source)
{
    /// <summary>同目录下的投屏渲染进程（MiScreenShare.exe）。</summary>
    public string? MirrorExecutablePath
        => Path.EndsWith(NativeHostLocator.MirrorFileName, StringComparison.OrdinalIgnoreCase)
            ? null
            : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path) ?? ".", NativeHostLocator.MirrorFileName);
}

/// <summary>探测器输入（全部可注入，便于单测；默认实现只在 Windows 上读注册表）。</summary>
public sealed class NativeHostLocateOptions
{
    /// <summary>用户显式配置的路径（可以是 exe，也可以是安装目录 / native-interconnect 目录）。</summary>
    public string? ConfiguredPath { get; init; }

    /// <summary>读取 HKLM 下某个子键的默认值（REG_SZ/REG_EXPAND_SZ）。返回 null 表示不存在。</summary>
    public Func<string, string?>? ReadRegistryDefault { get; init; }

    public Func<string, bool>? FileExists { get; init; }

    /// <summary>列出某目录下的子目录；用于扫描 HyperConnect 的多版本安装目录。</summary>
    public Func<string, IEnumerable<string>>? EnumerateDirectories { get; init; }

    /// <summary>扫描根（每个根下面按 "HyperConnect\&lt;版本&gt;\resources\native-interconnect\win32" 探测）。</summary>
    public IReadOnlyList<string>? ProbeRoots { get; init; }
}

/// <summary>
/// 原生宿主定位（移植自 windows/registryLauncher.ts 的三级回落）：
/// 显式设置 → App Paths 注册表 → 小米电脑管家 InstallPath 的同级 MI 目录 → 标准安装目录扫描。
/// </summary>
public static class NativeHostLocator
{
    /// <summary>App Paths 注册表键（默认值即 exe 全路径）。</summary>
    public const string AppPathsKey = @"Software\Microsoft\Windows\CurrentVersion\App Paths\MiPcContinuity.exe";

    /// <summary>小米电脑管家安装登记键（默认值是 InstallPath）。</summary>
    public const string XiaomiPcManagerKey = @"SOFTWARE\Timi Personal Computing\Update\Clients\XiaomiPCManager";

    public const string HostFileName = "MiPcContinuity.exe";

    public const string MirrorFileName = "MiScreenShare.exe";

    /// <summary>相对 HyperConnect 版本目录的宿主路径（实测 win32 下没有 runtime 子目录）。</summary>
    public const string RelativeHostPath = @"resources\native-interconnect\win32\MiPcContinuity.exe";

    private const uint KeyRead = 0x20019;
    private const uint RegSz = 1;
    private const uint RegExpandSz = 2;
    private static readonly nint Hklm = unchecked((nint)0x80000002u);

    /// <summary>按优先级查找原生宿主；找不到返回 null。</summary>
    public static NativeHostLocation? Locate(NativeHostLocateOptions? options = null)
    {
        options ??= new NativeHostLocateOptions();
        var exists = options.FileExists ?? File.Exists;
        var readRegistry = options.ReadRegistryDefault ?? ReadRegistryDefaultValue;
        var enumerate = options.EnumerateDirectories ?? EnumerateSubDirectories;

        // 1) 显式配置优先（支持直接给 exe、给安装目录、给 native-interconnect 目录）
        if (!string.IsNullOrWhiteSpace(options.ConfiguredPath))
        {
            var configured = ResolveConfigured(options.ConfiguredPath!, exists, enumerate);
            if (configured is not null)
            {
                return new NativeHostLocation(configured, "configured");
            }
        }

        // 2) App Paths
        var appPath = readRegistry(AppPathsKey);
        if (!string.IsNullOrWhiteSpace(appPath) && exists(appPath!))
        {
            return new NativeHostLocation(appPath!, "registry:app-paths");
        }

        // 3) 小米电脑管家的 InstallPath：在同级 / 上级 MI 目录里找 HyperConnect
        var installPath = readRegistry(XiaomiPcManagerKey);
        if (!string.IsNullOrWhiteSpace(installPath))
        {
            var located = ScanAncestors(installPath!, exists, enumerate);
            if (located is not null)
            {
                return located with { Source = "registry:install-path" };
            }
        }

        // 4) 标准安装目录扫描
        foreach (var root in options.ProbeRoots ?? DefaultProbeRoots())
        {
            var located = ScanRoot(root, exists, enumerate);
            if (located is not null)
            {
                return located with { Source = "scan" };
            }
        }

        return null;
    }

    /// <summary>把用户配置的路径归一化成宿主 exe（支持目录形式）。</summary>
    public static string? ResolveConfigured(
        string configuredPath,
        Func<string, bool>? fileExists = null,
        Func<string, IEnumerable<string>>? enumerateDirectories = null)
    {
        var exists = fileExists ?? File.Exists;
        var enumerate = enumerateDirectories ?? EnumerateSubDirectories;

        if (exists(configuredPath))
        {
            return configuredPath;
        }

        var candidate = Path.Combine(configuredPath, RelativeHostPath);
        if (exists(candidate))
        {
            return candidate;
        }

        // 目录只给到 native-interconnect 层时补齐 win32 子目录
        candidate = Path.Combine(configuredPath, "win32", HostFileName);
        if (exists(candidate))
        {
            return candidate;
        }

        // 版本目录扫描
        foreach (var child in enumerate(configuredPath))
        {
            candidate = Path.Combine(child, RelativeHostPath);
            if (exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>默认探测根（按顺序）。</summary>
    public static IReadOnlyList<string> DefaultProbeRoots()
    {
        var roots = new List<string>();
        AddRoot(roots, Environment.GetEnvironmentVariable("ProgramFiles"));
        AddRoot(roots, Environment.GetEnvironmentVariable("ProgramFiles(x86)"));
        AddRoot(roots, Environment.GetEnvironmentVariable("ProgramW6432"));
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            AddRoot(roots, Path.Combine(localAppData, "MI"));
            AddRoot(roots, Path.Combine(localAppData, "Programs", "MI"));
        }

        return roots;
    }

    private static void AddRoot(ICollection<string> roots, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var mi = Path.Combine(path, "MI");
        if (!roots.Contains(mi, StringComparer.OrdinalIgnoreCase))
        {
            roots.Add(mi);
        }
    }

    private static NativeHostLocation? ScanAncestors(
        string startDirectory,
        Func<string, bool> exists,
        Func<string, IEnumerable<string>> enumerate)
    {
        var directory = startDirectory;
        for (var depth = 0; depth < 3 && !string.IsNullOrEmpty(directory); depth++)
        {
            var located = ScanRoot(directory, exists, enumerate);
            if (located is not null)
            {
                return located;
            }

            directory = Path.GetDirectoryName(directory.TrimEnd(Path.DirectorySeparatorChar)) ?? string.Empty;
        }

        return null;
    }

    /// <summary>在一个根目录下扫描 HyperConnect\&lt;版本&gt;\...，多版本取最高版本。</summary>
    private static NativeHostLocation? ScanRoot(
        string root,
        Func<string, bool> exists,
        Func<string, IEnumerable<string>> enumerate)
    {
        var hyperConnect = Path.Combine(root, "HyperConnect");
        var versions = enumerate(hyperConnect)
            .Where(directory => !string.IsNullOrWhiteSpace(directory))
            .Select(directory => (Directory: directory, Version: ParseVersion(directory)))
            .OrderByDescending(item => item.Version)
            .ThenBy(item => item.Directory, StringComparer.OrdinalIgnoreCase);

        foreach (var (directory, _) in versions)
        {
            var candidate = Path.Combine(directory, RelativeHostPath);
            if (exists(candidate))
            {
                return new NativeHostLocation(candidate, "scan:" + directory);
            }
        }

        return null;
    }

    private static Version ParseVersion(string path)
    {
        var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
        return Version.TryParse(name, out var version) ? version : new Version(0, 0);
    }

    private static IEnumerable<string> EnumerateSubDirectories(string path)
    {
        try
        {
            return Directory.Exists(path) ? Directory.EnumerateDirectories(path).ToArray() : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>读取 HKLM 子键默认值（非 Windows 或键不存在时返回 null）。</summary>
    private static string? ReadRegistryDefaultValue(string subKey)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        if (RegOpenKeyExW(Hklm, subKey, 0, KeyRead, out var key) != 0)
        {
            return null;
        }

        try
        {
            var buffer = new byte[1024];
            uint size = (uint)buffer.Length;
            if (RegQueryValueExW(key, null, 0, out var type, buffer, ref size) != 0 || size == 0)
            {
                return null;
            }

            if (type is not (RegSz or RegExpandSz))
            {
                return null;
            }

            var text = Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0').Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        finally
        {
            _ = RegCloseKey(key);
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegOpenKeyExW", SetLastError = true)]
    private static extern int RegOpenKeyExW(nint hKey, string subKey, uint options, uint samDesired, out nint result);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegQueryValueExW", SetLastError = true)]
    private static extern int RegQueryValueExW(nint hKey, string? valueName, nint reserved, out uint type, byte[] data, ref uint dataSize);

    [DllImport("advapi32.dll", EntryPoint = "RegCloseKey", SetLastError = true)]
    private static extern int RegCloseKey(nint hKey);
}
