using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace MiHome.Desktop.Services;

/// <summary>
/// 自绘窗口外框（标题栏 + 边框）。做法是把窗口的非客户区整个吃掉，再按自己的规则回答命中测试：
///
/// <list type="bullet">
/// <item><c>WM_NCCALCSIZE</c>：客户区 = 整个窗口，系统标题栏与那圈 1px 边框不再绘制；</item>
/// <item><see cref="InputNonClientPointerSource"/>：把标题栏和四边声明成非客户区。
///   WinUI 3 的 XAML 内容是独立的子窗口（内容岛），鼠标事件会先命中它，
///   父窗口的 <c>WM_NCHITTEST</c> 根本收不到 —— 必须用这套 API 才能让系统重新接管
///   拖动、双击最大化、贴边吸附、右键系统菜单与四边改大小；</item>
/// <item><c>WM_NCHITTEST</c>：内容岛没覆盖到的区域（例如窗口边角）的兜底命中测试；</item>
/// <item><c>WM_GETMINMAXINFO</c>：最大化贴合显示器工作区，并给一个最小尺寸；</item>
/// <item>DWM 只保留圆角与阴影，边框色关掉，避免和 XAML 自绘的 1px 描边叠成双线。</item>
/// </list>
///
/// 外观部分（标题栏、三枚按钮、外框描边）在 XAML 里画，本类只管窗口行为。
/// </summary>
internal sealed class WindowChrome
{
    private const uint WmNcCalcSize = 0x0083;
    private const uint WmNcHitTest = 0x0084;
    private const uint WmGetMinMaxInfo = 0x0024;

    private const nint HtClient = 1;
    private const nint HtCaption = 2;
    private const nint HtLeft = 10;
    private const nint HtRight = 11;
    private const nint HtTop = 12;
    private const nint HtTopLeft = 13;
    private const nint HtTopRight = 14;
    private const nint HtBottom = 15;
    private const nint HtBottomLeft = 16;
    private const nint HtBottomRight = 17;

    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmWindowCornerRound = 2;

    /// <summary>DWMWA_COLOR_NONE：让 DWM 不画边框色（阴影与圆角仍保留）。</summary>
    private const int DwmColorNone = unchecked((int)0xFFFF_FFFE);

    private const uint MonitorDefaultToNearest = 2;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    private const nuint SubclassId = 0x4D48;
    private const int DefaultCaptionHeight = 36;
    private const double ResizeBorder = 8;
    private const double MinWidth = 760;
    private const double MinHeight = 520;

    private readonly nint _hwnd;
    private readonly FrameworkElement _caption;
    private readonly FrameworkElement _buttonZone;
    private readonly SubclassProc _proc;
    private readonly nuint _subclassId;
    private readonly InputNonClientPointerSource? _inputSource;

    private WindowChrome(nint hwnd, FrameworkElement caption, FrameworkElement buttonZone, InputNonClientPointerSource? inputSource)
    {
        _hwnd = hwnd;
        _caption = caption;
        _buttonZone = buttonZone;
        _inputSource = inputSource;
        _proc = OnMessage;
        _subclassId = SubclassId;
    }

    /// <summary>给窗口装上自绘外框；返回的实例需要在窗口关闭时释放。</summary>
    /// <param name="window">目标窗口。</param>
    /// <param name="caption">标题栏元素，它的高度决定拖动区。</param>
    /// <param name="buttonZone">标题栏按钮容器，这块区域留给 XAML 点按钮，不当拖动区。</param>
    public static WindowChrome? Attach(Window window, FrameworkElement caption, FrameworkElement buttonZone)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        if (hwnd == 0)
        {
            return null;
        }

        InputNonClientPointerSource? inputSource = null;
        try
        {
            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            inputSource = InputNonClientPointerSource.GetForWindowId(windowId);
        }
        catch (Exception ex)
        {
            // 少了它拖动与拖边都不会生效，但系统标题栏仍能去掉，界面不至于崩
            AppLog.Error("自绘窗口外框：非客户区输入源获取失败", ex);
        }

        var chrome = new WindowChrome(hwnd, caption, buttonZone, inputSource);
        if (!SetWindowSubclass(hwnd, chrome._proc, chrome._subclassId, 0))
        {
            AppLog.Write("自绘窗口外框：子类化失败，退回系统标题栏");
            return null;
        }

        chrome.ApplyDwmFrame();
        chrome.UpdateRegions();

        // 让上面改掉的非客户区立刻生效（不移动、不改大小、不抢焦点）
        SetWindowPos(
            hwnd,
            0,
            0,
            0,
            0,
            0,
            SwpNoZOrder | SwpNoActivate | SwpFrameChanged);

        AppLog.Write("自绘窗口外框已启用");
        return chrome;
    }

    /// <summary>解除子类化（窗口关闭前调用，避免回调打到已释放的元素上）。</summary>
    public void Detach()
    {
        if (_hwnd != 0)
        {
            RemoveWindowSubclass(_hwnd, _proc, _subclassId);
        }
    }

    /// <summary>
    /// 重新声明非客户区：标题栏（去掉右侧按钮）当拖动区，四边 8 DIP 当拖拽改大小区。
    /// 窗口尺寸、DPI、最大化状态变化后都要调一次。
    /// </summary>
    public void UpdateRegions()
    {
        if (_inputSource is null || !GetClientRect(_hwnd, out var client))
        {
            return;
        }

        var scale = GetScale(_hwnd);
        var width = client.Right;
        var height = client.Bottom;
        var grip = (int)Math.Round(ResizeBorder * scale);
        var captionHeight = (int)Math.Round(CaptionHeight * scale);
        var buttons = (int)Math.Round(ButtonZoneWidth * scale);

        ClearRegions();

        if (IsZoomed(_hwnd))
        {
            // 最大化后没有可拖的边，只剩标题栏
            SetRegion(NonClientRegionKind.Caption, 0, 0, width - buttons, captionHeight);
            return;
        }

        // 四边：上 / 下 / 左 / 右各一条，角上由上边或下边接管
        SetRegion(NonClientRegionKind.TopBorder, 0, 0, width, grip);
        SetRegion(NonClientRegionKind.BottomBorder, 0, height - grip, width, grip);
        SetRegion(NonClientRegionKind.LeftBorder, 0, grip, grip, Math.Max(0, height - (2 * grip)));
        SetRegion(NonClientRegionKind.RightBorder, width - grip, grip, grip, Math.Max(0, height - (2 * grip)));

        // 标题栏：上边留出拖改大小的条，右侧留出三枚按钮
        SetRegion(NonClientRegionKind.Caption, grip, grip, Math.Max(0, width - buttons - grip), Math.Max(0, captionHeight - grip));
    }

    private void SetRegion(NonClientRegionKind kind, int x, int y, int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        _inputSource!.SetRegionRects(kind, [new RectInt32(x, y, width, height)]);
    }

    private void ClearRegions()
    {
        foreach (var kind in new[]
                 {
                     NonClientRegionKind.Caption,
                     NonClientRegionKind.TopBorder,
                     NonClientRegionKind.BottomBorder,
                     NonClientRegionKind.LeftBorder,
                     NonClientRegionKind.RightBorder,
                 })
        {
            _inputSource!.ClearRegionRects(kind);
        }
    }

    private void ApplyDwmFrame()
    {
        var corner = DwmWindowCornerRound;
        _ = DwmSetWindowAttribute(_hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));

        var none = DwmColorNone;
        _ = DwmSetWindowAttribute(_hwnd, DwmwaBorderColor, ref none, sizeof(int));
    }

    private nint OnMessage(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            switch (msg)
            {
                case WmNcCalcSize:
                    return OnNcCalcSize(hwnd, wParam, lParam);

                case WmNcHitTest:
                    return OnNcHitTest(hwnd, lParam);

                case WmGetMinMaxInfo:
                    return OnGetMinMaxInfo(hwnd, lParam);
            }

            return DefSubclassProc(hwnd, msg, wParam, lParam);
        }
        catch (Exception ex)
        {
            // 命中测试每帧都在跑，异常必须吞掉，否则窗口直接消失
            AppLog.Error("自绘窗口外框消息处理失败", ex);
            return DefSubclassProc(hwnd, msg, wParam, lParam);
        }
    }

    private static nint OnNcCalcSize(nint hwnd, nint wParam, nint lParam)
    {
        // wParam == FALSE：只是问一下客户区位置，按「客户区 = 窗口矩形」回答即可
        if (wParam == 0)
        {
            return 0;
        }

        // 最大化时把客户区钉在显示器工作区里，否则带 WS_THICKFRAME 的窗口
        // 会比工作区大出一圈边框，内容被裁到屏幕外
        if (IsZoomed(hwnd))
        {
            var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            var info = MonitorInfo.Create();
            if (monitor != 0 && GetMonitorInfo(monitor, ref info))
            {
                var parameters = Marshal.PtrToStructure<NcCalcSizeParams>(lParam);
                parameters.Rect0 = info.Work;
                Marshal.StructureToPtr(parameters, lParam, false);
            }
        }

        return 0;
    }

    private nint OnNcHitTest(nint hwnd, nint lParam)
    {
        var point = new NativePoint
        {
            X = (short)(lParam & 0xFFFF),
            Y = (short)((lParam >> 16) & 0xFFFF),
        };

        // 多显示器负坐标下直接移位会出事，统一走 ScreenToClient 换算
        if (!ScreenToClient(hwnd, ref point) || !GetClientRect(hwnd, out var client))
        {
            return HtClient;
        }

        var scale = GetScale(hwnd);
        var grip = (int)Math.Round(ResizeBorder * scale);
        var width = client.Right;
        var height = client.Bottom;

        // 最大化时不该还能拖边改大小
        if (!IsZoomed(hwnd))
        {
            var left = point.X < grip;
            var right = point.X >= width - grip;
            var top = point.Y < grip;
            var bottom = point.Y >= height - grip;

            if (top && left)
            {
                return HtTopLeft;
            }

            if (top && right)
            {
                return HtTopRight;
            }

            if (bottom && left)
            {
                return HtBottomLeft;
            }

            if (bottom && right)
            {
                return HtBottomRight;
            }

            if (left)
            {
                return HtLeft;
            }

            if (right)
            {
                return HtRight;
            }

            if (top)
            {
                return HtTop;
            }

            if (bottom)
            {
                return HtBottom;
            }
        }

        // 标题栏（去掉右侧按钮区）：HTCAPTION 之后拖动 / 双击最大化 / 贴边吸附 / 右键系统菜单
        // 都由系统 caption 逻辑处理，XAML 收不到这块的鼠标事件
        var captionHeight = (int)Math.Round(CaptionHeight * scale);
        var buttonsWidth = (int)Math.Round(ButtonZoneWidth * scale);
        if (point.Y >= 0 && point.Y < captionHeight && point.X < width - buttonsWidth)
        {
            return HtCaption;
        }

        return HtClient;
    }

    private nint OnGetMinMaxInfo(nint hwnd, nint lParam)
    {
        var result = DefSubclassProc(hwnd, WmGetMinMaxInfo, 0, lParam);

        var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var monitorInfo = MonitorInfo.Create();
        if (monitor != 0 && GetMonitorInfo(monitor, ref monitorInfo))
        {
            // 最大化区域 = 工作区（不含任务栏），位置按显示器自身坐标换算
            info.MaxPosition = new NativePoint
            {
                X = monitorInfo.Work.Left - monitorInfo.Monitor.Left,
                Y = monitorInfo.Work.Top - monitorInfo.Monitor.Top,
            };
            info.MaxSize = new NativePoint
            {
                X = monitorInfo.Work.Right - monitorInfo.Work.Left,
                Y = monitorInfo.Work.Bottom - monitorInfo.Work.Top,
            };
        }

        var scale = GetScale(hwnd);
        info.MinTrackSize = new NativePoint
        {
            X = (int)Math.Round(MinWidth * scale),
            Y = (int)Math.Round(MinHeight * scale),
        };

        Marshal.StructureToPtr(info, lParam, false);
        return result;
    }

    private double CaptionHeight => _caption.ActualHeight > 0 ? _caption.ActualHeight : DefaultCaptionHeight;

    private double ButtonZoneWidth => _buttonZone.ActualWidth > 0 ? _buttonZone.ActualWidth : 138;

    private static double GetScale(nint hwnd)
    {
        var dpi = GetDpiForWindow(hwnd);
        return dpi == 0 ? 1 : dpi / 96.0;
    }

    private delegate nint SubclassProc(nint hwnd, uint msg, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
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
    private struct MinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NcCalcSizeParams
    {
        /// <summary>rgrc[0]：客户区（进入时是建议窗口矩形，返回时是新客户区）。</summary>
        public NativeRect Rect0;

        public NativeRect Rect1;
        public NativeRect Rect2;
        public nint LpWndPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;

        public static MonitorInfo Create() => new() { Size = Marshal.SizeOf<MonitorInfo>() };
    }

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProc callback, nuint id, nint data);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc callback, nuint id);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(nint hwnd, ref NativePoint point);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

}
