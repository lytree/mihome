using System.Diagnostics;

namespace MiHome.Interconnect.Hosting;

/// <summary>
/// 原生宿主 <c>MiPcContinuity.exe</c> 是**全局单实例**：只要系统里已有一条在跑，
/// 新拉起的那个会立刻以 exit 0 静默退出（2.0.3.566 实测，换管道名也一样）。
/// 于是现象变成「进程拉起成功 → 握手超时」，看起来像管道坏了，实际是实例被占。
/// <para>
/// 官方 HyperConnect 客户端（<c>hyperConnect.exe</c>，含 Electron 主进程与子进程）运行时必然自带一条宿主，
/// 并且它自己就是同名管道的 JSON-RPC 服务端，所以两者不可能并存。拉起前把冲突讲清楚，不再空等。
/// </para>
/// <para>
/// 判定只看进程名，**不看路径**：本端的宿主本来就在
/// <c>C:\Program Files\MI\HyperConnect\&lt;版本&gt;\resources\native-interconnect\win32\</c>，
/// 按「路径含 <c>\HyperConnect\</c>」判定会把所有宿主都当成官方客户端的。
/// </para>
/// </summary>
public static class NativeHostGuard
{
    public const string HostProcessName = "MiPcContinuity";

    /// <summary>官方桌面客户端进程名（大小写不敏感）。</summary>
    public const string OfficialClientProcessName = "hyperConnect";

    /// <summary>一条正在运行的宿主进程。</summary>
    public sealed record RunningHost(int ProcessId, string? ExecutablePath);

    /// <summary>当前系统里正在运行的宿主进程（不含 <paramref name="excludeProcessId"/>）。</summary>
    public static IReadOnlyList<RunningHost> RunningHosts(int? excludeProcessId = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        var result = new List<RunningHost>();
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(HostProcessName);
        }
        catch
        {
            return result;
        }

        foreach (var process in processes)
        {
            using (process)
            {
                if (process.Id == excludeProcessId)
                {
                    continue;
                }

                result.Add(new RunningHost(process.Id, TryGetPath(process)));
            }
        }

        return result;
    }

    /// <summary>官方 HyperConnect 桌面客户端是否在运行（它会自带一条宿主）。</summary>
    public static bool IsOfficialClientRunning()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            foreach (var process in Process.GetProcessesByName(OfficialClientProcessName))
            {
                using (process)
                {
                    return true;
                }
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    /// <summary>
    /// 判断冲突原因；<c>null</c> 表示当前没有进程占用宿主槽位。纯函数，测试可直接喂快照。
    /// </summary>
    public static string? DescribeConflict(
        string hostPath,
        IReadOnlyList<RunningHost> running,
        bool officialClientRunning)
    {
        if (running.Count == 0 && !officialClientRunning)
        {
            return null;
        }

        if (officialClientRunning)
        {
            // 客户端刚起来、宿主还没拉起时也要拦住：谁先占住单实例，另一个就废了。
            var sample = running.FirstOrDefault();
            var pidText = sample is null ? string.Empty : $"（pid={sample.ProcessId}）";
            return "小米互联服务（HyperConnect 客户端）正在运行，它独占原生宿主 MiPcContinuity.exe" +
                   $"{pidText} 和互联管道；原生宿主是全局单实例，两者无法并存。" +
                   "请退出官方客户端（托盘图标 → 退出）后再连接。";
        }

        var hosts = string.Join("、", running.Select(h => $"pid={h.ProcessId}"));
        return $"检测到其它 MiPcContinuity.exe 正在运行（{hosts}）：原生宿主是全局单实例，" +
               $"结束该进程或重启 MiPcContinuityService 后重试（目标宿主：{hostPath}）。";
    }

    /// <summary>两个路径是否指向同一个可执行文件（路径不可读时按不同处理）。</summary>
    public static bool IsSameExecutable(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        return string.Equals(NormalizePath(left), NormalizePath(right), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 按 Windows 语义归一化路径：原生宿主报的永远是 <c>F:\...</c> 形式，
    /// 不能交给 <see cref="Path.GetFullPath(string)"/>（在 Linux 上会把盘符路径当相对路径）。
    /// </summary>
    private static string NormalizePath(string path)
    {
        var segments = new List<string>();
        foreach (var segment in path.Trim().Trim('"').Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == ".." && segments.Count > 0 && segments[^1] != "..")
            {
                segments.RemoveAt(segments.Count - 1);
                continue;
            }

            segments.Add(segment);
        }

        return string.Join('/', segments);
    }

    private static string? TryGetPath(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }
}
