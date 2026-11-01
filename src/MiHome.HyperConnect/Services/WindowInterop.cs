using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using MiHome.Interconnect.Hosting;

namespace MiHome.HyperConnect.Services;

/// <summary>嵌入前的窗口原始状态（用于还原成顶层窗口）。</summary>
public sealed record WindowSnapshot(
    nint Handle,
    nint Parent,
    nint Style,
    int X,
    int Y,
    int Width,
    int Height,
    bool Visible);

/// <summary>
/// Win32 窗口工具：枚举目标进程窗口、找到 WinUI3 的 XAML 内容岛子窗口、
/// 用 SetParent/SetWindowLongPtr/SetWindowPos 把原生投屏窗口嵌入到页面区域。
/// </summary>
internal static class WindowInterop
{
    private const int GwlStyle = -16;

    private const nint WsChild = unchecked((nint)0x4000_0000L);
    // 0x8000_0000 超出 int 范围，nint 常量不允许，故用静态只读字段
    private static readonly nint WsPopup = unchecked((nint)0x8000_0000L);
    private const nint WsVisible = unchecked((nint)0x1000_0000L);
    private const nint WsCaption = unchecked((nint)0x00C0_0000L);
    private const nint WsThickFrame = unchecked((nint)0x0004_0000L);
    private const nint WsSysMenu = unchecked((nint)0x0008_0000L);
    private const nint WsMinimizeBox = unchecked((nint)0x0002_0000L);
    private const nint WsMaximizeBox = unchecked((nint)0x0001_0000L);
    private const nint WsClipSiblings = unchecked((nint)0x0400_0000L);
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpNoOwnerZOrder = 0x0200;

    private const int SwShowNormal = 1;
    private const int SwShow = 5;

    internal readonly record struct Rect(int Left, int Top, int Right, int Bottom)
    {
        public int Width => Math.Max(0, Right - Left);

        public int Height => Math.Max(0, Bottom - Top);
    }

    internal readonly record struct Point(int X, int Y);

    internal readonly record struct Size(int Width, int Height);

    private delegate bool EnumWindowsProc(nint handle, nint param);

    /// <summary>枚举指定进程名的可见窗口（数据交给 <see cref="MirrorWindowSelector"/> 选择）。</summary>
    public static IReadOnlyList<MirrorWindowInfo> EnumerateProcessWindows(
        string processName = MirrorWindowSelector.DefaultProcessName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        var pids = new HashSet<uint>();
        foreach (var process in Process.GetProcessesByName(processName))
        {
            using (process)
            {
                pids.Add((uint)process.Id);
            }
        }

        if (pids.Count == 0)
        {
            return [];
        }

        var windows = new List<MirrorWindowInfo>();
        EnumWindowsProc callback = (handle, _) =>
        {
            GetWindowThreadProcessId(handle, out var pid);
            if (!pids.Contains(pid))
            {
                return true;
            }

            var bounds = GetWindowBounds(handle);
            windows.Add(new MirrorWindowInfo(
                handle,
                processName,
                GetTitle(handle),
                GetClassName(handle),
                IsWindowVisible(handle),
                bounds.Left,
                bounds.Top,
                bounds.Width,
                bounds.Height));
            return true;
        };

        EnumWindows(callback, 0);
        GC.KeepAlive(callback);
        return windows;
    }

    public static bool IsWindow(nint handle) => handle != 0 && IsWindowNative(handle);

    public static nint GetParentWindow(nint handle) => GetParent(handle);

    /// <summary>
    /// 找到 WinUI3 顶层窗口里的 XAML 内容岛子窗口（DesktopChildSiteBridge）。
    /// 找到就返回它，否则退回到顶层窗口。
    /// </summary>
    public static nint FindContentHost(nint topLevelWindow)
    {
        if (topLevelWindow == 0)
        {
            return 0;
        }

        nint best = 0;
        long bestArea = -1;
        EnumWindowsProc callback = (handle, _) =>
        {
            var className = GetClassName(handle);
            var bounds = GetWindowBounds(handle);
            var area = (long)bounds.Width * bounds.Height;

            if (className.Contains("DesktopChildSiteBridge", StringComparison.OrdinalIgnoreCase)
                || className.Contains("ContentIsland", StringComparison.OrdinalIgnoreCase))
            {
                if (best == 0 || area > bestArea)
                {
                    best = handle;
                    bestArea = area;
                }
            }

            return true;
        };

        EnumChildWindows(topLevelWindow, callback, 0);
        GC.KeepAlive(callback);
        return best != 0 ? best : topLevelWindow;
    }

    /// <summary>把子窗口改成嵌入样式并挂到宿主；返回原始状态（失败时返回 null）。</summary>
    public static WindowSnapshot? Attach(nint child, nint parent)
    {
        if (child == 0 || parent == 0)
        {
            return null;
        }

        var bounds = GetWindowBounds(child);
        var snapshot = new WindowSnapshot(
            child,
            GetParent(child),
            GetStyle(child),
            bounds.Left,
            bounds.Top,
            bounds.Width,
            bounds.Height,
            IsWindowVisible(child));

        var style = snapshot.Style;
        style = (style | WsChild | WsVisible | WsClipSiblings) & ~(WsPopup | WsCaption | WsThickFrame | WsSysMenu | WsMinimizeBox | WsMaximizeBox);
        SetStyle(child, style);
        SetParent(child, parent);
        ShowWindow(child, SwShow);
        return snapshot;
    }

    /// <summary>还原成顶层窗口（恢复父窗口、样式与原始位置）。</summary>
    public static void Detach(WindowSnapshot? snapshot)
    {
        if (snapshot is null || !IsWindow(snapshot.Handle))
        {
            return;
        }

        SetParent(snapshot.Handle, snapshot.Parent);
        SetStyle(snapshot.Handle, snapshot.Style);
        ShowWindow(snapshot.Handle, snapshot.Visible ? SwShowNormal : SwShow);
        SetWindowPos(
            snapshot.Handle,
            0,
            snapshot.X,
            snapshot.Y,
            Math.Max(1, snapshot.Width),
            Math.Max(1, snapshot.Height),
            SwpNoZOrder | SwpNoActivate | SwpShowWindow | SwpFrameChanged);
    }

    /// <summary>把嵌入窗口放到宿主客户区指定位置（物理像素）。</summary>
    public static void Move(nint child, int x, int y, int width, int height)
    {
        if (!IsWindow(child))
        {
            return;
        }

        // HWND_TOP：放在 XAML 内容岛之上，避免被 XAML 绘制盖住
        SetWindowPos(
            child,
            0,
            x,
            y,
            Math.Max(1, width),
            Math.Max(1, height),
            SwpNoActivate | SwpShowWindow | SwpNoOwnerZOrder | SwpFrameChanged);
    }

    public static void BringToFront(nint handle)
    {
        if (IsWindow(handle))
        {
            ShowWindow(handle, SwShow);
            SetForegroundWindow(handle);
        }
    }

    /// <summary>顶层窗口的客户区在窗口坐标里的偏移（只有退回顶层窗口宿主时才需要）。</summary>
    public static Point GetClientOffset(nint window)
    {
        if (!GetWindowBounds(window, out var windowRect) || !GetClientRect(window, out var client))
        {
            return new Point(0, 0);
        }

        var frameWidth = windowRect.Width - (int)client.Right;
        var frameHeight = windowRect.Height - (int)client.Bottom;
        var x = Math.Max(0, frameWidth / 2);
        var y = Math.Max(0, frameHeight - x);
        return new Point(x, y);
    }

    private static string GetTitle(nint handle)
    {
        var buffer = new StringBuilder(512);
        _ = GetWindowTextW(handle, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    private static string GetClassName(nint handle)
    {
        var buffer = new StringBuilder(256);
        _ = GetClassNameW(handle, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    private static nint GetStyle(nint handle) => GetWindowLongPtrW(handle, GwlStyle);

    private static void SetStyle(nint handle, nint style) => _ = SetWindowLongPtrW(handle, GwlStyle, style);

    private static Rect GetWindowBounds(nint handle)
        => GetWindowBounds(handle, out var rect) ? rect : new Rect(0, 0, 0, 0);

    private static bool GetWindowBounds(nint handle, out Rect rect)
    {
        if (GetWindowRect(handle, out var native))
        {
            rect = new Rect(native.Left, native.Top, native.Right, native.Bottom);
            return true;
        }

        rect = new Rect(0, 0, 0, 0);
        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint param);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EnumChildWindows(nint parent, EnumWindowsProc callback, nint param);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(nint handle, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint handle);

    [DllImport("user32.dll", EntryPoint = "IsWindow", SetLastError = true)]
    private static extern bool IsWindowNative(nint handle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(nint handle, out NativeRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetClientRect(nint handle, out NativeRect rect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetWindowTextW(nint handle, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetClassNameW(nint handle, StringBuilder name, int maxCount);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint GetParent(nint handle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetParent(nint child, nint newParent);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtrW(nint handle, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtrW(nint handle, int index, nint value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint handle, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ShowWindow(nint handle, int command);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetForegroundWindow(nint handle);
}
