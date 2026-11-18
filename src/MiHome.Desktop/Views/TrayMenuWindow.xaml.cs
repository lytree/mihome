using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.Views;

/// <summary>
/// 托盘右键菜单：逐项复刻官方 <c>TrayPopupWindow</c>（透明窗 + 实心底色面板，无描边 / 投影；
/// 菜单项 140×32、圆角 4、12 号 MiSans；分隔线 1px，左右 8、上下 4）。
/// </summary>
/// <remarks>
/// 落位与官方 <c>TrayPopupWindowPlacement</c> / <c>TrayPopupWindowBoundsCalculator</c> 一致：
/// 按物理像素算，右溢出翻到光标左侧、上溢出翻到光标下方，再夹进光标所在显示器的边界。
/// 窗口先以透明态预置位，布局完成后再用原生 <c>SetWindowPos</c> 落位并淡入。
/// 点窗口外由 <see cref="OnDeactivated"/> 收起。
/// </remarks>
public sealed partial class TrayMenuWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x80;
    private const int WsExAppWindow = 0x40000;

    /// <summary>DWMWA_WINDOW_CORNER_PREFERENCE。</summary>
    private const int DwmWindowCornerPreference = 33;

    /// <summary>DWMWCP_ROUND。</summary>
    private const int DwmWindowCornerRound = 2;

    private const uint SwpNoSize = 1u;
    private const uint SwpNoZOrder = 4u;
    private const uint SwpNoActivate = 16u;
    private const uint SwpNoOwnerZOrder = 512u;

    private const uint MonitorDefaultToNearest = 2u;

    /// <summary>DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2。</summary>
    private static readonly IntPtr PerMonitorAwareV2 = new(-4);

    /// <summary>同时只留一个菜单：再点右键时先把上一个关掉。</summary>
    private static TrayMenuWindow? _open;

    private bool _closing;
    private bool _suppressDeactivated;

    /// <summary>按菜单项创建浮层（由 <see cref="ShowMenu"/> 负责显示与定位）。</summary>
    public TrayMenuWindow(IReadOnlyList<TrayMenuEntry> entries)
    {
        InitializeComponent();
        BuildMenuItems(entries);
        Closed += (_, _) =>
        {
            if (_open == this)
            {
                _open = null;
            }
        };
    }

    /// <summary>在屏幕坐标 <paramref name="x"/>/<paramref name="y"/>（物理像素，鼠标位置）弹出菜单。</summary>
    public static void ShowMenu(IReadOnlyList<TrayMenuEntry> entries, int x, int y)
    {
        _open?.CloseSafely();
        var window = new TrayMenuWindow(entries);
        _open = window;
        window.ShowAtPosition(x, y);
    }

    private void BuildMenuItems(IReadOnlyList<TrayMenuEntry> entries)
    {
        foreach (var entry in entries)
        {
            if (entry.IsSeparator)
            {
                var separator = new Border
                {
                    Height = 1,
                    Margin = new Thickness(8, 4, 8, 4),
                };
                separator.SetResourceReference(Border.BackgroundProperty, "TrayPopupSeparatorBrush");
                MenuItems.Children.Add(separator);
                continue;
            }

            if (string.IsNullOrWhiteSpace(entry.Text))
            {
                continue;
            }

            var button = new Button
            {
                Style = (Style)FindResource("TrayMenuItemStyle"),
                Content = entry.Text,
            };

            if (entry.Invoke is { } invoke)
            {
                // 与官方一致：先关菜单，关得掉才执行动作（避免已在关闭流程里重复触发）
                button.Click += (_, _) =>
                {
                    if (CloseSafely())
                    {
                        invoke();
                    }
                };
            }

            MenuItems.Children.Add(button);
        }
    }

    /// <summary>官方 ShowAtPosition：透明预置位 → 显示 → 布局后落位并淡入 → 渲染后再校一次位置。</summary>
    private void ShowAtPosition(int x, int y)
    {
        _suppressDeactivated = true;
        Opacity = 0;

        var previousContext = EnterPerMonitorV2();
        IntPtr handle;
        try
        {
            handle = new WindowInteropHelper(this).EnsureHandle();
            SetPhysicalPosition(handle, x, y);
            Show();
        }
        finally
        {
            RestoreDpiContext(previousContext);
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (_closing)
            {
                return;
            }

            UpdateLayout();
            if (!ApplyPlacement(handle, x, y))
            {
                _suppressDeactivated = false;
                CloseSafely();
                return;
            }

            if (_closing)
            {
                return;
            }

            Activate();
            if (!IsActive)
            {
                ForceForeground();
            }

            Opacity = 1;
            _suppressDeactivated = false;

            Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
            {
                if (!_closing)
                {
                    ApplyPlacement(handle, x, y);
                }
            }));
        }));
    }

    /// <inheritdoc />
    /// <remarks>
    /// 与官方 <c>OnSourceInitialized</c> 一致：工具窗口样式（不进 Alt+Tab）并请求 DWM 圆角。
    /// </remarks>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var handle = new WindowInteropHelper(this).Handle;
        var exStyle = GetWindowLongW(handle, GwlExStyle);
        exStyle |= WsExToolWindow;
        exStyle &= ~WsExAppWindow;
        SetWindowLongW(handle, GwlExStyle, exStyle);

        var preference = DwmWindowCornerRound;
        DwmSetWindowAttribute(handle, DwmWindowCornerPreference, ref preference, sizeof(int));
    }

    /// <summary>预置位：先把窗口挪到光标处（此时还是透明的），避免出现在屏幕左上角闪一下。</summary>
    private static bool SetPhysicalPosition(IntPtr handle, int x, int y)
    {
        var previousContext = EnterPerMonitorV2();
        try
        {
            return handle != IntPtr.Zero && SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, PlacementFlags);
        }
        finally
        {
            RestoreDpiContext(previousContext);
        }
    }

    /// <summary>按光标所在显示器计算最终落位并应用（官方 Apply 的逻辑）。</summary>
    private static bool ApplyPlacement(IntPtr handle, int pointerX, int pointerY)
    {
        var previousContext = EnterPerMonitorV2();
        try
        {
            if (handle == IntPtr.Zero)
            {
                return false;
            }

            var monitor = MonitorFromPoint(new NativePoint(pointerX, pointerY), MonitorDefaultToNearest);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfoW(monitor, ref info))
            {
                return false;
            }

            if (!GetWindowRect(handle, out var rect))
            {
                return false;
            }

            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;
            var bounds = CalculateBounds(info.Monitor, pointerX, pointerY, width, height);
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return false;
            }

            return SetWindowPos(handle, IntPtr.Zero, bounds.X, bounds.Y, 0, 0, PlacementFlags);
        }
        finally
        {
            RestoreDpiContext(previousContext);
        }
    }

    /// <summary>官方 <c>TrayPopupWindowBoundsCalculator.Calculate</c>：右翻 / 上翻，再夹进显示器。</summary>
    private static (int X, int Y, int Width, int Height) CalculateBounds(
        NativeRect monitor, int pointerX, int pointerY, int popupWidth, int popupHeight)
    {
        if (monitor.Right <= monitor.Left || monitor.Bottom <= monitor.Top || popupWidth <= 0 || popupHeight <= 0)
        {
            return default;
        }

        var monitorWidth = (long)monitor.Right - monitor.Left;
        var monitorHeight = (long)monitor.Bottom - monitor.Top;

        var x = (long)pointerX;
        if (x + popupWidth > monitor.Right)
        {
            x = (long)pointerX - popupWidth;
        }

        x = ClampToMonitor(x, popupWidth, monitor.Left, monitorWidth);

        var y = (long)pointerY - popupHeight;
        if (y < monitor.Top)
        {
            y = pointerY;
        }

        if (y + popupHeight > monitor.Bottom)
        {
            y = (long)monitor.Bottom - popupHeight;
        }

        y = ClampToMonitor(y, popupHeight, monitor.Top, monitorHeight);

        return (checked((int)x), checked((int)y), popupWidth, popupHeight);
    }

    private static long ClampToMonitor(long position, int popupLength, int monitorStart, long monitorLength)
    {
        if (popupLength >= monitorLength)
        {
            return monitorStart;
        }

        return Math.Clamp(position, monitorStart, monitorStart + monitorLength - popupLength);
    }

    /// <summary>落位用 <c>SetWindowPos</c> 不激活窗口，激活单独走 WPF 的 <see cref="Window.Activate"/>。</summary>
    private const uint PlacementFlags = SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpNoOwnerZOrder;

    /// <summary>
    /// 托盘右键时前台属于资源管理器，WPF 的 <see cref="Window.Activate"/> 可能被前台锁拒绝；
    /// 临时共享输入队列把菜单窗口推上前台再断开，否则点菜单外不会收起。
    /// </summary>
    private void ForceForeground()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var foreground = GetForegroundWindow();
        var foregroundThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, out _);
        var ownThread = GetCurrentThreadId();
        var attached = foregroundThread != 0 && foregroundThread != ownThread
            && AttachThreadInput(ownThread, foregroundThread, true);
        try
        {
            SetForegroundWindow(handle);
        }
        finally
        {
            if (attached)
            {
                AttachThreadInput(ownThread, foregroundThread, false);
            }
        }
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (!_closing && !_suppressDeactivated)
        {
            CloseSafely();
        }
    }

    /// <summary>关得掉返回 <c>true</c>；已经在关闭流程里返回 <c>false</c>。</summary>
    private bool CloseSafely()
    {
        if (_closing)
        {
            return false;
        }

        _closing = true;
        try
        {
            Close();
            return true;
        }
        catch (InvalidOperationException)
        {
            // 窗口已经在关闭流程里，忽略即可
            return false;
        }
    }

    private static IntPtr EnterPerMonitorV2() => SetThreadDpiAwarenessContext(PerMonitorAwareV2);

    private static void RestoreDpiContext(IntPtr previous)
    {
        if (previous != IntPtr.Zero)
        {
            SetThreadDpiAwarenessContext(previous);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;

        public NativePoint(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo monitorInfo);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr handle, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLongW(IntPtr handle, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLongW(IntPtr handle, int index, int value);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, bool doAttach);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr handle);
}
