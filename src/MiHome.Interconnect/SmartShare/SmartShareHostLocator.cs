namespace MiHome.Interconnect.SmartShare;

/// <summary>定位到的 MiSmartShare 宿主。</summary>
/// <param name="Path"><c>MiSmartShareHost.exe</c> 的完整路径。</param>
/// <param name="Source">命中来源：bundled（随包）/ installed（已安装的小米电脑管家）。</param>
public sealed record SmartShareHostLocation(string Path, string Source)
{
    /// <summary>同目录的接续子服务（宿主会拉起它）。</summary>
    public string? HandoffExecutablePath => Sibling("MiSmartShareHandoff.exe");

    /// <summary>同目录的投屏渲染进程。</summary>
    public string? ScreenShareExecutablePath => Sibling("MiScreenShare.exe");

    /// <summary>同目录的设备侧辅助进程。</summary>
    public string? DeviceExecutablePath => Sibling("MiSmartShareDevice.exe");

    private string? Sibling(string fileName)
    {
        var directory = System.IO.Path.GetDirectoryName(Path);
        return string.IsNullOrEmpty(directory) ? null : System.IO.Path.Combine(directory, fileName);
    }
}

/// <summary>
/// MiSmartShare 宿主定位（互联能力跑在 <c>MiSmartShareHost.exe</c> 的 Thrift 管道上）。
/// <para>
/// 优先级：随包（发布产物里的 <c>smartshare/</c>）→ 已安装的小米电脑管家。
/// 随包目录由发布流水线按 <c>build/smartshare-assets.txt</c> 复制进产物，
/// 没装电脑管家时也能把互联能力跑起来。
/// </para>
/// </summary>
public static class SmartShareHostLocator
{
    /// <summary>互联宿主可执行文件名。</summary>
    public const string HostFileName = "MiSmartShareHost.exe";

    /// <summary>发布产物里随包目录名（相对程序目录）。</summary>
    public const string BundleDirectoryName = "smartshare";

    /// <summary>命中来源：随包。</summary>
    public const string BundledSource = "bundled";

    /// <summary>命中来源：已安装的小米电脑管家。</summary>
    public const string InstalledSource = "installed";

    /// <summary>电脑管家安装目录相对根（版本号目录的上级）。</summary>
    public const string InstalledRelativeDirectory = "XiaomiPCManager";

    /// <summary>电脑管家里 MiSmartShare 目录名。</summary>
    public const string InstalledShareDirectoryName = "MiSmartShare";

    /// <summary>
    /// 随包宿主：<c>&lt;程序目录&gt;/smartshare/MiSmartShareHost.exe</c>。
    /// </summary>
    public static string? LocateBundled(
        string? baseDirectory = null,
        Func<string, bool>? fileExists = null)
    {
        var exists = fileExists ?? File.Exists;
        var root = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory!;
        var candidate = Path.Combine(root, BundleDirectoryName, HostFileName);
        return exists(candidate) ? candidate : null;
    }

    /// <summary>
    /// 已安装的小米电脑管家：<c>&lt;ProgramFiles&gt;\MI\XiaomiPCManager\&lt;版本&gt;\MiSmartShare\MiSmartShareHost.exe</c>，
    /// 多版本取最高版本。
    /// </summary>
    public static string? LocateInstalled(
        Func<string, bool>? fileExists = null,
        Func<string, IEnumerable<string>>? enumerateDirectories = null,
        IReadOnlyList<string>? probeRoots = null)
    {
        var exists = fileExists ?? File.Exists;
        var enumerate = enumerateDirectories ?? EnumerateSubDirectories;

        foreach (var root in probeRoots ?? DefaultProbeRoots())
        {
            var managerRoot = Path.Combine(root, InstalledRelativeDirectory);
            var versions = enumerate(managerRoot)
                .Where(directory => !string.IsNullOrWhiteSpace(directory))
                .Select(directory => (Directory: directory, Version: ParseVersion(directory)))
                .OrderByDescending(item => item.Version)
                .ThenBy(item => item.Directory, StringComparer.OrdinalIgnoreCase);

            foreach (var (directory, _) in versions)
            {
                var candidate = Path.Combine(
                    directory,
                    InstalledShareDirectoryName,
                    HostFileName);

                if (exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    /// <summary>随包优先地定位宿主；都没有时返回 null。</summary>
    public static SmartShareHostLocation? Locate(
        string? baseDirectory = null,
        Func<string, bool>? fileExists = null,
        Func<string, IEnumerable<string>>? enumerateDirectories = null,
        IReadOnlyList<string>? probeRoots = null)
    {
        var exists = fileExists ?? File.Exists;

        var bundled = LocateBundled(baseDirectory, exists);
        if (bundled is not null)
        {
            return new SmartShareHostLocation(bundled, BundledSource);
        }

        var installed = LocateInstalled(exists, enumerateDirectories, probeRoots);
        return installed is null ? null : new SmartShareHostLocation(installed, InstalledSource);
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

    private static Version ParseVersion(string path)
    {
        var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
        return Version.TryParse(name, out var version) ? version : new Version(0, 0);
    }
}
