using System.Runtime.InteropServices;

namespace MiHome.Desktop.Services;

/// <summary>托盘右键菜单的一项，由调用方在弹出前按当前状态现算。</summary>
public sealed record TrayMenuEntry
{
    /// <summary>菜单文案。</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>点击后执行的动作；为 <c>null</c> 时是纯展示项。</summary>
    public Action? Invoke { get; init; }

    /// <summary>是否是分隔线。</summary>
    public bool IsSeparator { get; init; }

    /// <summary>是否显示勾选标记（开关类菜单项用）。</summary>
    public bool IsChecked { get; init; }

    /// <summary>是否可点（<c>false</c> 时灰显）。</summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>分隔线。</summary>
    public static TrayMenuEntry Separator => new() { IsSeparator = true };

    /// <summary>可点的动作项。</summary>
    public static TrayMenuEntry Action(string text, Action invoke, bool isEnabled = true)
        => new() { Text = text, Invoke = invoke, IsEnabled = isEnabled };

    /// <summary>带勾选的开关项。</summary>
    public static TrayMenuEntry Toggle(string text, bool isChecked, Action invoke)
        => new() { Text = text, IsChecked = isChecked, Invoke = invoke };

    /// <summary>灰显的状态展示项（不响应点击）。</summary>
    public static TrayMenuEntry Status(string text)
        => new() { Text = text, IsEnabled = false };
}

/// <summary>
/// 系统托盘图标：用 Win32 <c>Shell_NotifyIcon</c> 挂一个消息窗口，
/// 左键 / 双击都回主窗口，右键出菜单。WinUI 3 没有现成托盘控件，这里全是原生调用。
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private const int WmApp = 0x8000;
    private const int WmTrayCallback = WmApp + 1;
    private const int WmLButtonUp = 0x0202;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmNull = 0x0000;
    private const int WmDestroy = 0x0002;

    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;

    private const uint NifMessage = 0x1;
    private const uint NifIcon = 0x2;
    private const uint NifTip = 0x4;
    private const uint NifInfo = 0x10;

    private const uint NiifInfo = 0x1;
    private const uint NiifError = 0x3;

    private const uint MfString = 0x0;
    private const uint MfGrayed = 0x1;
    private const uint MfChecked = 0x8;
    private const uint MfSeparator = 0x800;
    private const uint TpmRightButton = 0x0002;
    private const uint TpmReturnCmd = 0x0100;

    /// <summary>菜单项命令 ID 的起点（避开系统保留的 0）。</summary>
    private const int MenuIdBase = 100;

    private const int IdiApplication = 32512;

    private static TrayIconService? _current;
    private static WndProc? _wndProcDelegate;
    private static uint _taskbarCreatedMessage;

    private readonly Func<IReadOnlyList<TrayMenuEntry>> _menuBuilder;
    private readonly Action _openMain;

    private IntPtr _window;
    private IntPtr _iconLarge;
    private IntPtr _iconSmall;
    private bool _ownsIcon;
    private uint _classAtom;
    private bool _added;

    /// <summary>创建托盘图标；失败时 <see cref="IsAvailable"/> 为 <c>false</c>，不影响主窗口。</summary>
    /// <param name="menuBuilder">右键菜单项提供者（弹出前调用，可读实时状态）。</param>
    /// <param name="openMain">左键单击 / 双击的动作。</param>
    public TrayIconService(Func<IReadOnlyList<TrayMenuEntry>> menuBuilder, Action openMain)
    {
        _menuBuilder = menuBuilder;
        _openMain = openMain;

        try
        {
            CreateWindow();
            LoadTrayIcon();
            AddIcon();
            IsAvailable = _added;
        }
        catch (Exception ex)
        {
            AppLog.Error("托盘初始化失败", ex);
            IsAvailable = false;
        }
    }

    /// <summary>托盘是否可用。</summary>
    public bool IsAvailable { get; }

    /// <summary>
    /// 托盘气泡提示（NIIF_INFO / NIIF_ERROR）：系统通知被管理员权限或通知设置拦住时的兜底提醒。
    /// </summary>
    /// <returns>Shell 是否受理。</returns>
    public bool ShowBalloon(string title, string body, bool isError = false)
    {
        if (!_added || _window == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var data = CreateData();
            data.uFlags = NifInfo;
            data.szInfoTitle = title;
            data.szInfo = body;
            data.dwInfoFlags = isError ? NiifError : NiifInfo;
            return Shell_NotifyIconW(NimModify, ref data);
        }
        catch (Exception ex)
        {
            AppLog.Error("托盘气泡提示失败", ex);
            return false;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_window != IntPtr.Zero)
        {
            if (_added)
            {
                var data = CreateData();
                Shell_NotifyIconW(NimDelete, ref data);
                _added = false;
            }

            DestroyWindow(_window);
            _window = IntPtr.Zero;
        }

        if (_ownsIcon)
        {
            if (_iconLarge != IntPtr.Zero)
            {
                DestroyIcon(_iconLarge);
            }

            if (_iconSmall != IntPtr.Zero && _iconSmall != _iconLarge)
            {
                DestroyIcon(_iconSmall);
            }

            _iconLarge = IntPtr.Zero;
            _iconSmall = IntPtr.Zero;
            _ownsIcon = false;
        }

        if (_classAtom != 0)
        {
            UnregisterClassW(ClassName, GetModuleHandleW(null));
            _classAtom = 0;
        }

        if (ReferenceEquals(_current, this))
        {
            _current = null;
        }
    }

    private void CreateWindow()
    {
        _current = this;
        _wndProcDelegate = OnWndProc;
        _taskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");

        var instance = GetModuleHandleW(null);
        var windowClass = new WndClassEx
        {
            cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
            style = 0,
            lpfnWndProc = _wndProcDelegate,
            hInstance = instance,
            lpszClassName = ClassName,
        };

        _classAtom = RegisterClassExW(ref windowClass);
        if (_classAtom == 0)
        {
            throw new InvalidOperationException("注册托盘窗口类失败");
        }

        // 隐藏的顶层窗口：不显示、不占任务栏，但能收到 TaskbarCreated 广播
        _window = CreateWindowExW(
            0,
            ClassName,
            "MiHomeTray",
            0,
            0, 0, 0, 0,
            IntPtr.Zero,
            IntPtr.Zero,
            instance,
            IntPtr.Zero);

        if (_window == IntPtr.Zero)
        {
            throw new InvalidOperationException("创建托盘消息窗口失败");
        }
    }

    /// <summary>优先加载随程序分发的自定义图标，缺失时退回系统默认应用图标。</summary>
    private void LoadTrayIcon()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "mihome.ico");
        if (File.Exists(path) && ExtractIconExW(path, 0, out var large, out var small, 1) > 0)
        {
            _iconLarge = large;
            _iconSmall = small;
            if (_iconSmall == IntPtr.Zero)
            {
                _iconSmall = _iconLarge;
            }

            if (_iconLarge == IntPtr.Zero)
            {
                _iconLarge = _iconSmall;
            }

            _ownsIcon = _iconLarge != IntPtr.Zero;
            if (TrayIconHandle != IntPtr.Zero)
            {
                return;
            }
        }

        _iconSmall = LoadIconW(IntPtr.Zero, new IntPtr(IdiApplication));
    }

    private IntPtr TrayIconHandle => _iconSmall != IntPtr.Zero ? _iconSmall : _iconLarge;

    private void AddIcon()
    {
        var data = CreateData();
        data.uFlags = NifMessage | NifIcon | NifTip;
        data.uCallbackMessage = WmTrayCallback;
        data.hIcon = TrayIconHandle;
        data.szTip = "米家桌面控制台";
        _added = Shell_NotifyIconW(NimAdd, ref data);
        if (!_added)
        {
            throw new InvalidOperationException("Shell_NotifyIcon 添加图标失败");
        }
    }

    private NotifyIconData CreateData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
        hWnd = _window,
        uID = 1,
        szTip = string.Empty,
        szInfo = string.Empty,
        szInfoTitle = string.Empty,
    };

    private IntPtr OnWndProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == WmTrayCallback)
        {
            switch ((uint)lParam)
            {
                case WmLButtonUp:
                    InvokeSafely(_openMain);
                    return IntPtr.Zero;
                case WmLButtonDblClk:
                    InvokeSafely(_openMain);
                    return IntPtr.Zero;
                case WmRButtonUp:
                    ShowMenu();
                    return IntPtr.Zero;
            }
        }
        else if (message == _taskbarCreatedMessage && _taskbarCreatedMessage != 0)
        {
            // Explorer 重启后图标会被清掉，收到广播就重新添加
            AddIconSafe();
            return IntPtr.Zero;
        }
        else if (message == WmDestroy)
        {
            _window = IntPtr.Zero;
            return IntPtr.Zero;
        }

        return DefWindowProcW(hWnd, message, wParam, lParam);
    }

    private void AddIconSafe()
    {
        try
        {
            _added = false;
            AddIcon();
        }
        catch (Exception ex)
        {
            AppLog.Error("托盘图标恢复失败", ex);
        }
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return;
        }

        var actions = new Dictionary<int, Action>();
        try
        {
            var entries = _menuBuilder();
            var id = MenuIdBase;

            foreach (var entry in entries)
            {
                if (entry.IsSeparator)
                {
                    AppendMenuW(menu, MfSeparator, 0, null);
                    continue;
                }

                if (string.IsNullOrEmpty(entry.Text))
                {
                    continue;
                }

                var flags = MfString;
                if (!entry.IsEnabled)
                {
                    flags |= MfGrayed;
                }

                if (entry.IsChecked)
                {
                    flags |= MfChecked;
                }

                var command = id++;
                AppendMenuW(menu, flags, command, entry.Text);

                if (entry.IsEnabled && entry.Invoke is not null)
                {
                    actions[command] = entry.Invoke;
                }
            }

            GetCursorPos(out var cursor);
            SetForegroundWindow(_window);
            var chosen = TrackPopupMenu(
                menu,
                TpmRightButton | TpmReturnCmd,
                cursor.X,
                cursor.Y,
                0,
                _window,
                IntPtr.Zero);
            PostMessageW(_window, WmNull, IntPtr.Zero, IntPtr.Zero);

            if (actions.TryGetValue(chosen, out var action))
            {
                InvokeSafely(action);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("托盘菜单处理失败", ex);
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private static void InvokeSafely(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            AppLog.Error("托盘菜单动作失败", ex);
        }
    }

    private const string ClassName = "MiHomeDesktopTrayWindow";

    private delegate IntPtr WndProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize;
        public uint style;
        [MarshalAs(UnmanagedType.FunctionPtr)] public WndProc lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WndClassEx windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool UnregisterClassW(string className, IntPtr instance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIconW(IntPtr instance, IntPtr iconName);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string file, int index, out IntPtr large, out IntPtr small, uint count);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string message);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr menu, uint flags, int id, string? text);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(
        IntPtr menu, uint flags, int x, int y, int reserved, IntPtr hWnd, IntPtr rect);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);
}
