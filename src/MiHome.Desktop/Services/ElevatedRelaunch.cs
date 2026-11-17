using System.ComponentModel;
using System.Diagnostics;

namespace MiHome.Desktop.Services;

/// <summary>
/// 「以管理员权限运行」的重启通道：把整个程序换成一份带管理员令牌的实例，
/// 之后防火墙、SYSTEM 服务的操作都不再逐项弹 UAC。
/// <para>
/// **为什么不是 app.manifest 里写 requireAdministrator**：那样每次启动都被系统强制提权，
/// 换来的代价是「从资源管理器拖文件进窗口」一定会被 UIPI 拦掉（小米互传的拖拽发送直接不可用），
/// 而且 HKCU 自启动项在登录时弹不出 UAC、等于失效。这里改成**用户可选**的一次性重启，
/// 需要提权的人打开开关，只需要普通权限的人保持默认。
/// </para>
/// <para>
/// **为什么要等前一份退出**：单实例锁（mutex + 剪贴板热键 + 宿主管道）在旧进程手里，
/// 新实例先起来只会被判定成「已有实例」直接让路。所以父进程拉起提权子进程后立刻退出，
/// 子进程带 <c>--wait-pid &lt;父 PID&gt;</c> 等到父进程结束再继续启动流程。
/// </para>
/// </summary>
public static class ElevatedRelaunch
{
    /// <summary>提权重启实例的识别开关（同时带着上一份进程的 PID）。</summary>
    public const string Switch = "--elevated-restart";

    private const string WaitOption = "--wait-pid";

    /// <summary>父进程正常退出应该在几秒内完成（退出前要停服务、释放热键、落盘设置）。</summary>
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(20);

    /// <summary>当前进程是否就是由父进程拉起的提权重启实例。</summary>
    public static bool IsRestartInstance(IReadOnlyList<string> arguments)
        => IndexOf(arguments, Switch) >= 0;

    /// <summary>
    /// 拉起一份带管理员权限的自身实例（<c>runas</c>，会弹一次 UAC）。
    /// 成功返回 <c>true</c>，调用方应当立刻退出自己；用户取消或失败返回 <c>false</c>，按原权限继续跑。
    /// </summary>
    public static bool TryStart(out string? error)
    {
        error = null;
        var executable = Environment.ProcessPath;
        if (string.IsNullOrEmpty(executable) || !File.Exists(executable))
        {
            error = "无法定位 MiHome 可执行文件";
            return false;
        }

        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = AppContext.BaseDirectory,
            Arguments = $"{Switch} {WaitOption} {Environment.ProcessId}",
        };

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                error = "提权进程没有启动";
                return false;
            }

            AppLog.Write($"已拉起管理员权限实例（PID {process.Id}，等待本进程 {Environment.ProcessId} 退出）");
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            error = "已取消管理员授权";
            AppLog.Write("以管理员权限重启被取消：用户拒绝了 UAC 授权");
            return false;
        }
        catch (Exception ex)
        {
            error = $"提权重启失败：{ex.Message}";
            AppLog.Error("拉起管理员权限实例失败", ex);
            return false;
        }
    }

    /// <summary>
    /// 提权重启实例在启动最前面调用：等上一份进程退出（单实例锁、热键、宿主管道都在它手里），
    /// 等不到也继续 —— 顶多是后面抢锁失败让路，不会卡死在启动阶段。
    /// </summary>
    public static void WaitForPredecessor(IReadOnlyList<string> arguments)
    {
        if (!IsRestartInstance(arguments))
        {
            return;
        }

        var pidText = OptionValue(arguments, WaitOption);
        if (!int.TryParse(pidText, out var pid) || pid <= 0 || pid == Environment.ProcessId)
        {
            return;
        }

        try
        {
            using var predecessor = Process.GetProcessById(pid);
            AppLog.Write($"提权重启：等待上一份进程 {pid} 退出");
            if (!predecessor.WaitForExit(WaitTimeout))
            {
                AppLog.Warn($"提权重启：上一份进程 {pid} 在 {WaitTimeout.TotalSeconds:0} 秒内没有退出，继续启动");
            }
        }
        catch (ArgumentException)
        {
            // 进程已经退出了：直接开始初始化
        }
        catch (Exception ex) when (ex is InvalidOperationException or SystemException)
        {
            AppLog.Warn($"提权重启：等待上一份进程失败（{ex.GetType().Name}: {ex.Message}）");
        }
    }

    private static string? OptionValue(IReadOnlyList<string> arguments, string option)
    {
        var index = IndexOf(arguments, option);
        return index < 0 || index + 1 >= arguments.Count ? null : arguments[index + 1];
    }

    private static int IndexOf(IReadOnlyList<string> arguments, string option)
    {
        for (var i = 0; i < arguments.Count; i++)
        {
            if (string.Equals(arguments[i], option, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }
}
