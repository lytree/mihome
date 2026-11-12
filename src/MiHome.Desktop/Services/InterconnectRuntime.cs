using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace MiHome.Desktop.Services;

/// <summary>互联运行时（<c>XiaoMi Continuity Service</c>）的状态判定。</summary>
public enum InterconnectRuntimeVerdict
{
    /// <summary>无法判定（非 Windows / 读服务状态失败）。</summary>
    Unknown,

    /// <summary>系统里没有这个服务（HyperConnect 组件缺失 / 被卸载）。</summary>
    Missing,

    /// <summary>服务存在但没在跑——设备发现与扫码都不可用，这是「一台设备都没有」最常见的原因。</summary>
    Stopped,

    /// <summary>正在启动 / 正在停止，等它稳定。</summary>
    Pending,

    /// <summary>服务在跑。</summary>
    Ready,
}

/// <summary>互联运行时的状态与可直接展示的说明。</summary>
public sealed record InterconnectRuntimeStatus(InterconnectRuntimeVerdict Verdict, string Detail, uint ProcessId = 0)
{
    public static InterconnectRuntimeStatus Unknown(string detail) => new(InterconnectRuntimeVerdict.Unknown, detail);

    public bool IsReady => Verdict == InterconnectRuntimeVerdict.Ready;

    /// <summary>能否用「启动运行时」按钮修好（只有「存在但没在跑」可以）。</summary>
    public bool CanStart => Verdict == InterconnectRuntimeVerdict.Stopped;
}

/// <summary>
/// 互联运行时 <c>XiaoMi Continuity Service</c>（服务名 <c>micont_service</c>）的探测与一键启动。
/// </summary>
/// <remarks>
/// <para>
/// 为什么需要它：设备发现与账号设备列表都在 <c>micont_rtm.dll</c> 里，由这个 Windows 服务承载。
/// 服务没起来时，原生宿主日志是 <c>[desktop_manager][OnMiContServiceStateChanged] running:0</c> →
/// <c>[LyraWrapper] InitBinder ... condition is not met, cannot call initialization</c>，
/// 之后 <c>interconnect.listDevices</c> 永远是 <c>count=0</c>，界面上就是「暂无互联设备」，
/// 扫码添加也拿不到二维码（QR 会话同样走 Lyra）。
/// </para>
/// <para>
/// 本机实测（2026-11-12）：服务在 11-10 22:45 无声退出（恢复策略只有「延迟 5 秒重启一次」，
/// 进程按 0 退出不触发），此后每次启动都是 0 台；服务进程是 Auto 启动，但机器没重启就一直空着。
/// </para>
/// <para>探测走 SCM 只读查询（不需要管理员）；启动走 <c>sc.exe start</c> 提权（需要 UAC）。</para>
/// </remarks>
public static partial class InterconnectRuntime
{
    /// <summary>Windows 服务名。</summary>
    public const string ServiceName = "micont_service";

    /// <summary>服务显示名（排障时和「服务」管理器里看到的保持一致）。</summary>
    public const string DisplayName = "XiaoMi Continuity Service";

    /// <summary>给用户复制的等价命令（管理员 CMD / PowerShell 均可执行）。</summary>
    public static string ManualCommand => $"sc start {ServiceName}";

    /// <summary>
    /// 从注册表读服务的可执行路径与启动类型（只读，不需要管理员）。
    /// </summary>
    /// <remarks>
    /// SCM 的 <c>QueryServiceConfig</c> 要再声明一套结构体与缓冲区解析，而这两项在
    /// <c>HKLM\SYSTEM\CurrentControlSet\Services\&lt;name&gt;</c> 下就是明文字段，排障只需要看值。
    /// </remarks>
    public static (string ImagePath, string StartMode) DescribeConfiguration()
    {
        if (!OperatingSystem.IsWindows())
        {
            return (string.Empty, "未知");
        }

        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                $@"SYSTEM\CurrentControlSet\Services\{ServiceName}");
            if (key is null)
            {
                return (string.Empty, "未安装");
            }

            var image = key.GetValue("ImagePath") as string ?? string.Empty;
            var mode = key.GetValue("Start") switch
            {
                0 => "引导启动",
                1 => "系统启动",
                2 => "自动",
                3 => "手动",
                4 => "已禁用",
                _ => "未知",
            };

            return (image.Trim().Trim('"'), mode);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return (string.Empty, "未知");
        }
    }

    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const int ScStatusProcessInfo = 0;
    private const int ErrorServiceDoesNotExist = 1060;

    private const uint StateStopped = 1;
    private const uint StateStartPending = 2;
    private const uint StateStopPending = 3;
    private const uint StateRunning = 4;
    private const uint StateContinuePending = 5;
    private const uint StatePausePending = 6;
    private const uint StatePaused = 7;

    /// <summary>读服务当前状态；任何异常都收敛成 <see cref="InterconnectRuntimeVerdict.Unknown"/>。</summary>
    public static InterconnectRuntimeStatus Check()
    {
        if (!OperatingSystem.IsWindows())
        {
            return InterconnectRuntimeStatus.Unknown("非 Windows 平台");
        }

        try
        {
            return CheckCore();
        }
        catch (Exception ex)
        {
            return InterconnectRuntimeStatus.Unknown($"读取 {DisplayName} 状态失败：{ex.Message}");
        }
    }

    [SupportedOSPlatform("windows")]
    private static InterconnectRuntimeStatus CheckCore()
    {
        var manager = OpenSCManager(null, null, ScManagerConnect);
        if (manager == IntPtr.Zero)
        {
            return InterconnectRuntimeStatus.Unknown($"打开服务管理器失败（Win32 {Marshal.GetLastWin32Error()}）");
        }

        try
        {
            var service = OpenService(manager, ServiceName, ServiceQueryStatus);
            if (service == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                return error == ErrorServiceDoesNotExist
                    ? new InterconnectRuntimeStatus(
                        InterconnectRuntimeVerdict.Missing,
                        $"系统里没有 {DisplayName}（HyperConnect 组件缺失或被卸载）")
                    : InterconnectRuntimeStatus.Unknown($"打开服务 {ServiceName} 失败（Win32 {error}）");
            }

            try
            {
                var status = new ServiceStatusProcess();
                if (!QueryServiceStatusEx(service, ScStatusProcessInfo, ref status, Marshal.SizeOf<ServiceStatusProcess>(), out _))
                {
                    return InterconnectRuntimeStatus.Unknown($"查询服务状态失败（Win32 {Marshal.GetLastWin32Error()}）");
                }

                return status.dwCurrentState switch
                {
                    StateRunning => new InterconnectRuntimeStatus(
                        InterconnectRuntimeVerdict.Ready,
                        $"{DisplayName} 正在运行",
                        status.dwProcessId),
                    StateStopped => new InterconnectRuntimeStatus(
                        InterconnectRuntimeVerdict.Stopped,
                        $"{DisplayName} 未启动：设备发现、设备历史与扫码添加都不可用"),
                    StateStartPending or StateContinuePending or StateStopPending or StatePausePending or StatePaused =>
                        new InterconnectRuntimeStatus(
                            InterconnectRuntimeVerdict.Pending,
                            $"{DisplayName} 正在切换状态，稍后刷新重试",
                            status.dwProcessId),
                    _ => InterconnectRuntimeStatus.Unknown($"未知服务状态 {status.dwCurrentState}"),
                };
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    /// <summary>
    /// 提权启动服务并等它进入运行状态。
    /// </summary>
    /// <param name="message">给界面显示的结果（含可直接执行的命令）。</param>
    /// <param name="userCanceled">用户点了 UAC 的「否」——调用方不该再自动弹一次。</param>
    public static bool TryStartElevated(out string message, out bool userCanceled)
    {
        message = string.Empty;
        userCanceled = false;

        if (!OperatingSystem.IsWindows())
        {
            message = "非 Windows 平台，无需启动";
            return false;
        }

        // 已经是管理员时直接跑，不弹 UAC（绿色包 / 提权启动的情况）。
        var alreadyElevated = NativeHostFirewall.IsElevated();

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "sc.exe"),
                Arguments = $"start {ServiceName}",
                // 与防火墙放行同一条路：UseShellExecute=true 才会走 ShellExecute，
                // Verb="runas" 才会被认；关掉会静默降权，sc 直接 exit 5 且一次 UAC 都不弹。
                UseShellExecute = true,
                Verb = alreadyElevated ? string.Empty : "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                message = $"启动 {DisplayName} 失败，请手动执行：{ManualCommand}";
                return false;
            }

            if (!process.WaitForExit(20_000))
            {
                message = $"启动命令超时未返回，请手动执行：{ManualCommand}";
                return false;
            }

            // 1056 = ERROR_SERVICE_ALREADY_RUNNING，说明本来就在跑，按成功处理。
            if (process.ExitCode is not (0 or 1056))
            {
                message = $"启动 {DisplayName} 失败（sc exit {process.ExitCode}），请手动执行：{ManualCommand}";
                return false;
            }

            // 服务进程起来 ≠ 运行时可用：Lyra 初始化还要几秒，这里等到 RUNNING 再放行。
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                var status = Check();
                if (status.IsReady)
                {
                    message = $"{DisplayName} 已启动";
                    return true;
                }

                Thread.Sleep(500);
            }

            message = $"{DisplayName} 启动命令已受理，但 15 秒内未进入运行状态：{Check().Detail}";
            return false;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // ERROR_CANCELLED：用户点了 UAC 的「否」。
            userCanceled = true;
            message = $"已取消提权；可手动执行：{ManualCommand}";
            return false;
        }
        catch (Exception ex)
        {
            message = $"启动 {DisplayName} 未完成：{ex.Message}。可手动执行：{ManualCommand}";
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusProcess
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
        public uint dwProcessId;
        public uint dwServiceFlags;
    }

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr scManager, string serviceName, uint desiredAccess);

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
