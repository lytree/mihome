using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MiHome.Desktop.Services;

/// <summary>
/// 桌面端单实例保护。
/// <para>
/// **为什么必须有**：原生宿主 <c>MiPcContinuity.exe</c> 是全局单实例，互联链路用的命名管道名
/// （<c>miclaw-interconnect-{hash}</c>）也是固定的一根。两个实例同时启动时，后启动的那个拿不到
/// 剪贴板热键（错误码 1409 = 已被注册）、撞上「原生宿主被占用」，而且管道已被前一个实例占着，
/// 它拉起的宿主永远握手不回来——表现出来就是「互联一直连不上」，只能把两个进程都杀掉重来。
/// </para>
/// </summary>
public static class SingleInstanceGuard
{
    private const string MutexName = @"Local\MiHome.Desktop.SingleInstance";
    private const string ProcessName = "mihome-desktop";
    private const int SwRestore = 9;

    private static Mutex? _mutex;

    /// <summary>
    /// 尝试取得单实例所有权。已有实例在跑时把它的窗口叫到前台并返回 <c>false</c>，
    /// 调用方应当立刻退出本次启动。
    /// </summary>
    public static bool TryAcquire()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (createdNew)
        {
            return true;
        }

        if (TryActivateExistingInstance())
        {
            _mutex.Dispose();
            _mutex = null;
            return false;
        }

        // 互斥体还在但已经没有活着的实例（上次异常退出的残留）：接过来继续用。
        try
        {
            _mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            // 上一个持有者没释放就退出了，这里已经接管，属于正常情况。
        }

        return true;
    }

    /// <summary>找到另一个实例并把它的主窗口叫到前台；确实存在时返回 <c>true</c>。</summary>
    private static bool TryActivateExistingInstance()
    {
        var current = Environment.ProcessId;
        var found = false;

        foreach (var process in Process.GetProcessesByName(ProcessName))
        {
            using (process)
            {
                if (process.Id == current)
                {
                    continue;
                }

                found = true;

                // 窗口被「关闭时最小化到托盘」(AppWindow.Hide) 收起来后，MainWindowHandle 会变成 0，
                // 只靠它就会「点了没反应」。这种情况按 PID 枚举顶层窗口，把隐藏的主窗口找回来。
                var handle = process.MainWindowHandle;
                if (handle == 0)
                {
                    handle = FindWindowForProcess(process.Id);
                }

                if (handle == 0)
                {
                    continue;
                }

                ShowWindow(handle, SwRestore);
                SetForegroundWindow(handle);
                break;
            }
        }

        return found;
    }

    /// <summary>按进程 ID 找出它的顶层主窗口（隐藏的也算），找不到返回 0。</summary>
    private static nint FindWindowForProcess(int processId)
    {
        var candidate = nint.Zero;

        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var owner);
            if (owner != processId)
            {
                return true;
            }

            // 只认有标题的窗口，跳过 WinRT 的消息窗口、输入法窗口之类的无名顶层窗口
            if (GetWindowTextLength(hwnd) <= 0)
            {
                return true;
            }

            if (IsWindowVisible(hwnd))
            {
                candidate = hwnd;
                return false;
            }

            if (candidate == nint.Zero)
            {
                candidate = hwnd;
            }

            return true;
        }, nint.Zero);

        return candidate;
    }

    private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out int processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);
}
