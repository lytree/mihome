using System.Diagnostics;
using System.Runtime.InteropServices;
using MiHome.Interconnect.Hosting;
using MiHome.Interconnect.Xpm;

namespace MiHome.Desktop.Services;

/// <summary>单个 Windows 服务的安装 / 运行状态。</summary>
public sealed record InterconnectServiceState(string Name, bool Installed, bool Running);

/// <summary>单个服务的启动 / 停止结果；<paramref name="AccessDenied"/> 为真时说明只是权限不够。</summary>
public sealed record ServiceOperationResult(string Name, bool Success, bool AccessDenied, string? Message)
{
    public static ServiceOperationResult Ok(string name) => new(name, true, false, null);

    public static ServiceOperationResult Denied(string name, string action)
        => new(name, false, true, $"{name}：需要管理员权限才能{action}");

    public static ServiceOperationResult Failed(string name, string message) => new(name, false, false, message);
}

/// <summary>可独立卸载的小米组件（只认官方安装目录里的卸载程序）。</summary>
public sealed record InterconnectProductInfo(
    string DisplayName,
    string Version,
    string InstallDirectory,
    string UninstallerPath);

/// <summary>互联运行环境的一次快照：后端、宿主进程、服务与可清理组件。</summary>
public sealed record InterconnectEnvironment(
    InterconnectBackend Backend,
    string? HostVersion,
    string? HostPath,
    int? HostProcessId,
    IReadOnlyList<InterconnectServiceState> CoreServices,
    InterconnectServiceState MiService,
    InterconnectServiceState MainService,
    InterconnectProductInfo? HyperConnect,
    InterconnectProductInfo? AiService)
{
    /// <summary>后端的产品名（小米电脑管家 / 小米互联服务）；未检测到时给通用措辞。</summary>
    public string ProductName => Backend switch
    {
        InterconnectBackend.Xpm => "小米电脑管家",
        InterconnectBackend.HyperConnect => "小米互联服务",
        _ => "互联服务",
    };

    /// <summary>宿主可执行文件名（<c>MiSmartShareHost.exe</c> / <c>MiPcContinuity.exe</c>）；未安装时为 null。</summary>
    public string? HostExecutableName =>
        string.IsNullOrEmpty(HostPath) ? null : Path.GetFileName(HostPath);

    /// <summary>宿主进程名（去掉扩展名）；未安装时按当前后端的默认宿主给。</summary>
    public string HostProcessName => Path.GetFileNameWithoutExtension(HostExecutableName ?? string.Empty)
        is { Length: > 0 } name
        ? name
        : Backend == InterconnectBackend.Xpm
            ? "MiSmartShareHost"
            : NativeHostGuard.HostProcessName;

    /// <summary>核心服务里正在运行的个数。</summary>
    public int RunningCoreServiceCount => CoreServices.Count(service => service.Running);

    /// <summary>核心服务是否全部已安装且在运行。</summary>
    public bool AllCoreServicesRunning => CoreServices.All(service => service.Installed && service.Running);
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
    /// <summary>小米电脑管家（XPM）后端下，互传 / 妙享桌面 / 设备互联 / 剪贴板依赖的 6 个常驻服务。</summary>
    public static readonly string[] XpmCoreServiceNames =
    [
        "micont_service",
        "MAFSvr",
        "DistributedService",
        "handoff_service",
        "dist_service",
        "MiPlayCastService",
    ];

    /// <summary>
    /// 小米互联服务（HyperConnect）后端下真正存在的常驻服务：它只带一套原生互联栈，
    /// 上面那 5 个管家专属服务在这套安装里根本不存在，照着列只会显示一片「未安装」。
    /// </summary>
    public static readonly string[] HyperConnectCoreServiceNames =
    [
        "micont_service",
    ];

    private const string XiaomiRoot = @"C:\Program Files\MI";
    private const string HyperConnectRoot = XiaomiRoot + @"\HyperConnect";
    private const string AiServiceRoot = XiaomiRoot + @"\AIService";

    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceStart = 0x0010;
    private const uint ServiceStop = 0x0020;
    private const uint ServiceControlStop = 0x00000001;
    private const int ScStatusProcessInfo = 0;
    private const uint ServiceRunning = 4;
    private const int ErrorAccessDenied = 5;
    private const int ErrorServiceNotActive = 1062;

    public static InterconnectEnvironment Probe()
    {
        var (backend, hostPath, hostProcessName) = ResolveHost();
        var version = hostPath is null ? null : TryReadHostVersion(hostPath);
        var hostProcessId = hostPath is null ? null : FindProcessId(hostProcessName);

        var coreNames = backend == InterconnectBackend.HyperConnect
            ? HyperConnectCoreServiceNames
            : XpmCoreServiceNames;

        var services = coreNames.Select(ProbeService).ToArray();
        return new InterconnectEnvironment(
            backend,
            version,
            hostPath,
            hostProcessId,
            services,
            ProbeService("MiService"),
            ProbeService(backend == InterconnectBackend.HyperConnect ? "MiPcContinuityService" : "XiaomiService"),
            FindProduct(HyperConnectRoot, "小米互联服务"),
            FindProduct(AiServiceRoot, "AIService"));
    }

    /// <summary>
    /// 先按小米电脑管家定位宿主，找不到再认小米互联服务；两者互斥（同一台机器只该装一套）。
    /// </summary>
    private static (InterconnectBackend Backend, string? Path, string ProcessName) ResolveHost()
    {
        var xpm = XpmHostLocator.Locate();
        if (xpm is not null)
        {
            return (InterconnectBackend.Xpm, xpm.Path, "MiSmartShareHost");
        }

        var native = NativeHostLocator.Locate();
        return native is null
            ? (InterconnectBackend.None, null, NativeHostGuard.HostProcessName)
            : (InterconnectBackend.HyperConnect, native.Path, NativeHostGuard.HostProcessName);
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

    /// <summary>
    /// 从宿主路径里读版本：管家的布局是 <c>&lt;root&gt;\XiaomiPCManager\&lt;版本&gt;\MiSmartShare\MiSmartShareHost.exe</c>，
    /// 互联服务是 <c>&lt;root&gt;\HyperConnect\&lt;版本&gt;\resources\native-interconnect\win32\MiPcContinuity.exe</c>，
    /// 层级不同，统一向上找第一个形如版本号的目录名。
    /// </summary>
    private static string? TryReadHostVersion(string hostPath)
    {
        var directory = Path.GetDirectoryName(hostPath);
        while (!string.IsNullOrEmpty(directory))
        {
            var name = Path.GetFileName(directory);
            if (Version.TryParse(name, out _))
            {
                return name;
            }

            directory = Path.GetDirectoryName(directory);
        }

        return null;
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

    /// <summary>
    /// 启动 / 停止一个服务（运行状态管理，不动服务注册）。
    /// 成功返回 <see cref="ServiceOperationResult.Success"/>；失败返回可读原因，
    /// 其中「拒绝访问」会被单独标成 <see cref="ServiceOperationResult.AccessDenied"/>，
    /// 供界面走提权重试（见 <see cref="ElevatedServiceRunner"/>）。
    /// 这些服务都是 SYSTEM 身份，非管理员会拿到「拒绝访问」。
    /// </summary>
    public static ServiceOperationResult SetServiceRunning(string name, bool start)
    {
        var action = start ? "启动" : "停止";
        IntPtr manager = IntPtr.Zero;
        IntPtr service = IntPtr.Zero;
        try
        {
            manager = OpenSCManagerW(null, null, ScManagerConnect);
            if (manager == IntPtr.Zero)
            {
                return ServiceOperationResult.Failed(
                    name, $"无法打开服务管理器（错误 {Marshal.GetLastWin32Error()}）");
            }

            service = OpenServiceW(manager, name, start ? ServiceStart : ServiceStop | ServiceQueryStatus);
            if (service == IntPtr.Zero)
            {
                var code = Marshal.GetLastWin32Error();
                return code == ErrorAccessDenied
                    ? ServiceOperationResult.Denied(name, action)
                    : ServiceOperationResult.Failed(name, $"{name}：无法打开服务（错误 {code}）");
            }

            if (start)
            {
                if (StartServiceW(service, 0, null))
                {
                    return ServiceOperationResult.Ok(name);
                }

                var code = Marshal.GetLastWin32Error();
                return code switch
                {
                    ErrorAccessDenied => ServiceOperationResult.Denied(name, action),
                    ErrorServiceNotActive => ServiceOperationResult.Ok(name),
                    _ => ServiceOperationResult.Failed(name, $"{name}：启动失败（错误 {code}）"),
                };
            }

            var status = default(ServiceStatusProcess);
            if (!QueryServiceStatusEx(
                    service, ScStatusProcessInfo, ref status, Marshal.SizeOf<ServiceStatusProcess>(), out _)
                || status.CurrentState != ServiceRunning)
            {
                // 查不到状态或本来就没在跑：不需要再发控制码（会返回 1062 未激活）。
                return ServiceOperationResult.Ok(name);
            }

            if (ControlService(service, ServiceControlStop, ref status))
            {
                return ServiceOperationResult.Ok(name);
            }

            var stopCode = Marshal.GetLastWin32Error();
            return stopCode switch
            {
                ErrorAccessDenied => ServiceOperationResult.Denied(name, action),
                ErrorServiceNotActive => ServiceOperationResult.Ok(name),
                _ => ServiceOperationResult.Failed(name, $"{name}：停止失败（错误 {stopCode}）"),
            };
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

    [DllImport("advapi32.dll", EntryPoint = "StartServiceW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool StartServiceW(IntPtr service, int argumentCount, string[]? arguments);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool ControlService(IntPtr service, uint control, ref ServiceStatusProcess status);
}
