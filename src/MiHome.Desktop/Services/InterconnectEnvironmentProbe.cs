using System.Diagnostics;
using System.Runtime.InteropServices;
using MiHome.Interconnect.Xpm;

namespace MiHome.Desktop.Services;

/// <summary>单个 Windows 服务的安装 / 运行状态。</summary>
public sealed record InterconnectServiceState(string Name, bool Installed, bool Running);

/// <summary>可独立卸载的小米组件（只认官方安装目录里的卸载程序）。</summary>
public sealed record InterconnectProductInfo(
    string DisplayName,
    string Version,
    string InstallDirectory,
    string UninstallerPath);

/// <summary>互联运行环境的一次快照：小米电脑管家、宿主进程、服务与可清理组件。</summary>
public sealed record InterconnectEnvironment(
    string? XpmVersion,
    string? HostPath,
    int? HostProcessId,
    IReadOnlyList<InterconnectServiceState> CoreServices,
    InterconnectServiceState MiService,
    InterconnectServiceState MainService,
    InterconnectProductInfo? HyperConnect,
    InterconnectProductInfo? AiService)
{
    /// <summary>6 个互联核心服务里正在运行的个数。</summary>
    public int RunningCoreServiceCount => CoreServices.Count(service => service.Running);

    /// <summary>6 个互联核心服务是否全部在运行。</summary>
    public bool AllCoreServicesRunning => CoreServices.All(service => service.Running);
}

/// <summary>
/// 互联运行环境探针：只做只读检测，不修改任何系统状态。
/// <para>
/// 服务状态直接查 SCM（advapi32），不引入 <c>System.ServiceProcess</c> 依赖；
/// 组件只按安装目录 + 官方 <c>Uninstall.exe</c> 识别，不读卸载注册表。
/// </para>
/// </summary>
public static class InterconnectEnvironmentProbe
{
    /// <summary>小米互传 / 妙享桌面 / 设备互联 / 剪贴板依赖的 6 个常驻服务。</summary>
    public static readonly string[] CoreServiceNames =
    [
        "micont_service",
        "MAFSvr",
        "DistributedService",
        "handoff_service",
        "dist_service",
        "MiPlayCastService",
    ];

    private const string XiaomiRoot = @"C:\Program Files\MI";
    private const string HyperConnectRoot = XiaomiRoot + @"\HyperConnect";
    private const string AiServiceRoot = XiaomiRoot + @"\AIService";

    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const int ScStatusProcessInfo = 0;
    private const uint ServiceRunning = 4;

    public static InterconnectEnvironment Probe()
    {
        var location = XpmHostLocator.Locate();
        var version = location is null ? null : TryReadXpmVersion(location.Path);
        var hostProcessId = location is null ? null : FindProcessId("MiSmartShareHost");

        var services = CoreServiceNames.Select(ProbeService).ToArray();
        return new InterconnectEnvironment(
            version,
            location?.Path,
            hostProcessId,
            services,
            ProbeService("MiService"),
            ProbeService("XiaomiService"),
            FindProduct(HyperConnectRoot, "小米互联服务"),
            FindProduct(AiServiceRoot, "AIService"));
    }

    /// <summary>
    /// 启动组件自带的官方卸载程序（会触发 UAC）。只允许用于独立产品，
    /// 不碰小米电脑管家本体。
    /// </summary>
    public static Process LaunchOfficialUninstaller(InterconnectProductInfo product)
    {
        if (!File.Exists(product.UninstallerPath))
        {
            throw new FileNotFoundException("未找到官方卸载程序", product.UninstallerPath);
        }

        var startInfo = new ProcessStartInfo(product.UninstallerPath)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = product.InstallDirectory,
        };

        return Process.Start(startInfo)
            ?? throw new InvalidOperationException("无法启动官方卸载程序");
    }

    private static string? TryReadXpmVersion(string hostPath)
    {
        // <root>\XiaomiPCManager\<version>\MiSmartShare\MiSmartShareHost.exe
        var versionDirectory = Directory.GetParent(Path.GetDirectoryName(hostPath) ?? string.Empty)?.Name;
        return Version.TryParse(versionDirectory, out _) ? versionDirectory : null;
    }

    private static int? FindProcessId(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        try
        {
            return processes.Length == 0 ? null : processes[0].Id;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    private static InterconnectProductInfo? FindProduct(string root, string displayName)
    {
        if (!Directory.Exists(root))
        {
            return null;
        }

        return Directory.EnumerateDirectories(root)
            .Select(dir => new { Dir = dir, Version = Version.TryParse(Path.GetFileName(dir), out var v) ? v : null })
            .Where(item => item.Version is not null)
            .OrderByDescending(item => item.Version)
            .Select(item => new
            {
                item.Dir,
                Version = Path.GetFileName(item.Dir),
                Uninstaller = Path.Combine(item.Dir, "Uninstall.exe"),
            })
            .Where(item => File.Exists(item.Uninstaller))
            .Select(item => new InterconnectProductInfo(displayName, item.Version, item.Dir, item.Uninstaller))
            .FirstOrDefault();
    }

    private static InterconnectServiceState ProbeService(string name)
    {
        var installed = TryQueryService(name, out var running);
        return new InterconnectServiceState(name, installed, installed && running);
    }

    /// <summary>查询服务是否存在 / 是否运行；查不到服务按“未安装”处理。</summary>
    private static bool TryQueryService(string name, out bool running)
    {
        running = false;
        IntPtr manager = IntPtr.Zero;
        IntPtr service = IntPtr.Zero;
        try
        {
            manager = OpenSCManagerW(null, null, ScManagerConnect);
            if (manager == IntPtr.Zero)
            {
                return false;
            }

            service = OpenServiceW(manager, name, ServiceQueryStatus);
            if (service == IntPtr.Zero)
            {
                return false;
            }

            var status = default(ServiceStatusProcess);
            if (!QueryServiceStatusEx(
                    service,
                    ScStatusProcessInfo,
                    ref status,
                    Marshal.SizeOf<ServiceStatusProcess>(),
                    out _))
            {
                // 服务存在但状态读不到：仍算已安装，运行状态按未知（false）处理。
                return true;
            }

            running = status.CurrentState == ServiceRunning;
            return true;
        }
        finally
        {
            if (service != IntPtr.Zero)
            {
                CloseServiceHandle(service);
            }

            if (manager != IntPtr.Zero)
            {
                CloseServiceHandle(manager);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusProcess
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
        public uint ProcessId;
        public uint ServiceFlags;
    }

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManagerW(string? machineName, string? databaseName, uint access);

    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenServiceW(IntPtr manager, string serviceName, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatusEx(
        IntPtr service,
        int infoLevel,
        ref ServiceStatusProcess buffer,
        int bufferSize,
        out int bytesNeeded);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);
}
