using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MiHome.Desktop.Services;

/// <summary>托盘右键菜单的一项（官方 <c>TrayPopupWindow.MenuItem</c> 的等价物）。</summary>
public sealed record TrayMenuEntry
{
    /// <summary>菜单文案。</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>点击后执行的动作。</summary>
    public Action? Invoke { get; init; }

    /// <summary>是否是分隔线。</summary>
    public bool IsSeparator { get; init; }

    /// <summary>分隔线。</summary>
    public static TrayMenuEntry Separator => new() { IsSeparator = true };

    /// <summary>可点的动作项。</summary>
    public static TrayMenuEntry Action(string text, Action invoke)
        => new() { Text = text, Invoke = invoke };
}

/// <summary>
/// 系统托盘图标：<c>Shell_NotifyIcon</c> + 一个专用 STA 线程上的隐藏消息窗口。
/// </summary>
/// <remarks>
/// 三个有意为之的决定：
/// <list type="number">
/// <item>
/// <b>跑在自己的线程上</b>：托盘回调靠 <c>WM_*</c> 消息驱动，把消息窗口挂在 XAML 线程上等于把命脉交给
/// 框架的消息循环（有没有派发、有没有被 modal 挡住都不由自己控制）。独立线程自带 <c>GetMessage</c> 循环，
/// 拖动窗口、开对话框、UI 卡住都不会让托盘失灵。
/// </item>
/// <item>
/// <b>窗口过程用函数指针而不是装箱委托</b>：<c>RegisterClassExW</c> 会把指针存进类注册表并在之后回调，
/// 传 <see cref="Delegate"/> 字段时由封送层临时生成 thunk，离开调用就有悬空风险；这里显式
/// <see cref="Marshal.GetFunctionPointerForDelegate{TDelegate}"/> 并长期持有委托。
/// </item>
/// <item>
/// <b>用固定 GUID 当图标身份</b>：<c>guidItem</c> 让资源管理器记住这个图标的显示位置 /「固定到托盘」选择，
/// 换了进程也不会被当成一个全新的、默认折叠进溢出区的新图标。
/// </item>
/// </list>
/// 菜单项构建与动作执行都回投到 UI 线程：菜单项读的是界面状态（窗口是否可见等），
/// WinRT 对象有线程亲和性，在托盘线程上直接读会抛 <c>RPC_E_WRONG_THREAD</c>。
/// </remarks>
public sealed class TrayIconService : IDisposable
{
    /// <summary>固定图标身份，见类型注释第三条。</summary>
    private static readonly Guid IconGuid = new("3f9d0c1a-6b2e-4a76-9a35-2c1d8e5b47f0");

    private const int WmApp = 0x8000;
    private const int WmTrayCallback = WmApp + 1;
    private const int WmShowBalloon = WmApp + 2;
    private const int WmClose = 0x0010;

    private const uint NinSelect = 0x0400;
    private const uint NinKeySelect = 0x0401;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmLButtonDblClk = 0x0203;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmContextMenu = 0x007B;

    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;
    private const uint NimSetVersion = 4;

    private const uint NotifyIconVersion4 = 4;

    private const uint NifMessage = 0x1;
    private const uint NifIcon = 0x2;
    private const uint NifTip = 0x4;
    private const uint NifInfo = 0x10;
    private const uint NifShowTip = 0x80;

    private const uint NiifInfo = 0x1;
    private const uint NiifError = 0x3;

    private const int IdiApplication = 32512;

    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x00000010;

    /// <summary>SM_CXSMICON：托盘图标按它取尺寸，高 DPI 下才不会糊。</summary>
    private const int SmCxSmIcon = 49;

    /// <summary>VK_LBUTTON：鼠标左键虚拟键码。</summary>
    private const int VkLButton = 0x01;

    /// <summary>等托盘线程把图标挂上（或明确失败）的上限。</summary>
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(5);

    /// <summary>等 UI 线程算完菜单项的上限：超时也要出菜单，不能让右键点了没反应。</summary>
    private static readonly TimeSpan MenuBuildTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// 退出时等托盘线程收尾的上限。**故意很短**：退出是用户可见的操作，
    /// 不能让 UI 线程陪着托盘线程一起卡（上一版给了 2 秒，用户看到窗口 2 秒不动会再点一次退出）。
    /// 图标本身在 <see cref="Dispose"/> 里已经先摘掉了，线程慢一点不影响观感。
    /// </summary>
    private static readonly TimeSpan TeardownWait = TimeSpan.FromMilliseconds(300);

    private readonly Func<IReadOnlyList<TrayMenuEntry>> _menuBuilder;
    private readonly Action _openControlCenter;
    private readonly Action _openMain;
    private readonly Action<IReadOnlyList<TrayMenuEntry>, int, int> _showMenu;
    private readonly DispatcherQueue? _uiQueue;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);

    /// <summary>双击判定间隔（系统设置，默认 500 毫秒）：单击动作就等这么久再执行。</summary>
    private readonly int _doubleClickDelay = (int)GetDoubleClickTime();

    /// <summary>
    /// 单击延时器：托盘左键单击与双击共用同一颗键，系统只在第二次按下时才发 <c>WM_LBUTTONDBLCLK</c>，
    /// 想同时支持两者就只能推迟一个双击间隔再执行单击动作。
    /// </summary>
    private readonly Timer _singleClickTimer;

    /// <summary>1 = 有一个还没到点的单击（双击进来时清掉）。</summary>
    private int _singleClickPending;

    /// <summary>双击之后的一小段时间里不再认单击（见 <see cref="OpenMainFromDoubleClick"/>）。</summary>
    private long _suppressSingleClickUntil;

    /// <summary>托盘线程把窗口 / 图标 / 窗口类都收干净后置位（线程本体的退出可能还要一会儿）。</summary>
    private readonly ManualResetEventSlim _teardown = new(false);
    private readonly WndProc _wndProc;
    private readonly ConcurrentQueue<BalloonRequest> _balloons = new();

    private string _className = string.Empty;
    private IntPtr _window;
    private IntPtr _icon;
    private bool _ownsIcon;

    /// <summary>图标是否已挂到通知区域（0 = 未挂）。托盘线程写，UI 线程退出时也会摘。</summary>
    private int _added;

    private volatile bool _available;
    private uint _taskbarCreatedMessage;
    private volatile bool _disposed;

    /// <summary>创建托盘图标；失败时 <see cref="IsAvailable"/> 为 <c>false</c>，不影响主窗口。</summary>
    /// <param name="menuBuilder">右键菜单项提供者（弹出前调用，可读实时状态）。</param>
    /// <param name="openControlCenter">左键单击（键盘选中）的动作：弹出 / 收起控制中心浮层。</param>
    /// <param name="openMain">左键双击的动作：打开主界面。</param>
    /// <param name="showMenu">右键菜单的显示动作（UI 线程执行，参数是菜单项与屏幕光标坐标）。</param>
    /// <param name="uiDispatcher">主窗口的 UI 线程队列：菜单项计算与动作执行都在它上面跑。</param>
    public TrayIconService(
        Func<IReadOnlyList<TrayMenuEntry>> menuBuilder,
        Action openControlCenter,
        Action openMain,
        Action<IReadOnlyList<TrayMenuEntry>, int, int> showMenu,
        DispatcherQueue? uiDispatcher = null)
    {
        _menuBuilder = menuBuilder;
        _openControlCenter = openControlCenter;
        _openMain = openMain;
        _showMenu = showMenu;
        _uiQueue = uiDispatcher;
        _wndProc = OnWndProc;
        _singleClickTimer = new Timer(_ => OnSingleClickElapsed(), null, Timeout.Infinite, Timeout.Infinite);

        _thread = new Thread(Run)
        {
            Name = "MiHome tray",
            IsBackground = true,
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();

        if (!_ready.Wait(StartupTimeout))
        {
            AppLog.Error("托盘初始化超时", new TimeoutException($"{StartupTimeout.TotalSeconds:0} 秒内没有挂上托盘图标"));
        }
    }

    /// <summary>托盘是否可用（图标确实挂到了系统通知区域）。</summary>
    public bool IsAvailable => _available;

    /// <summary>
    /// 托盘气泡提示（NIIF_INFO / NIIF_ERROR）：系统通知被管理员权限或通知设置拦住时的兜底提醒。
    /// </summary>
    /// <returns>Shell 是否受理。</returns>
    public bool ShowBalloon(string title, string body, bool isError = false)
    {
        if (!_available || _window == IntPtr.Zero)
        {
            return false;
        }

        _balloons.Enqueue(new BalloonRequest(title, body, isError));
        return PostMessageW(_window, WmShowBalloon, IntPtr.Zero, IntPtr.Zero);
    }

    /// <inheritdoc />
    /// <remarks>
    /// **不在 UI 线程上长时间等待**：先直接摘掉图标（<c>NIM_DELETE</c> 只按 hWnd + uID 定位，
    /// 任何线程都能调），再给托盘线程一个很短的收尾窗口。上一版在这里 <c>Join(2s)</c>，
    /// 退出时窗口会僵住 2 秒、图标也还在——用户以为「点了没反应」，于是再点一次退出。
    /// </remarks>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        // 先摘图标：托盘线程可能正卡在菜单 / 构建菜单上，等它自己收尾的话图标会一直留着
        RemoveIconDirect();
        _available = false;

        // 待执行的单击作废：退出过程中不该再弹控制中心
        Interlocked.Exchange(ref _singleClickPending, 0);
        try
        {
            _singleClickTimer.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // 已经清过了
        }

        var window = _window;
        if (window != IntPtr.Zero)
        {
            PostMessageW(window, WmClose, IntPtr.Zero, IntPtr.Zero);
        }

        var stopwatch = Stopwatch.StartNew();
        if (_thread.IsAlive && !_teardown.Wait(TeardownWait))
        {
            // 线程还卡着（最常见是菜单正开着）：它是后台线程，进程退出时会被一起收走，
            // 这里只记一笔，绝不阻塞 UI。此时不能 Dispose 等待锁，否则它稍后 SignalReady
            // 会撞上已释放对象，后台线程抛异常直接带走整个进程。
            AppLog.Warn($"托盘线程未在 {TeardownWait.TotalMilliseconds:0} 毫秒内完成收尾（已先摘图标，不阻塞退出）");
            return;
        }

        AppLog.Write($"托盘线程已收尾（{stopwatch.ElapsedMilliseconds} ms）");
        _teardown.Dispose();
        _ready.Dispose();
    }

    /// <summary>放开构造方的等待；线程可能晚于 Dispose 走到这里，所以吞掉「已释放」。</summary>
    private void SignalReady()
    {
        try
        {
            _ready.Set();
        }
        catch (ObjectDisposedException)
        {
            // 已经在退出了，没人还在等
        }
    }

    /// <summary>托盘线程主体：注册窗口类 → 建隐藏消息窗口 → 挂图标 → 自带消息循环。</summary>
    private void Run()
    {
        try
        {
            // 类名每个实例唯一：同进程内重复 RegisterClassExW 同名类会失败，而失败原因很难在日志里看出来
            _className = "MiHomeDesktopTray." + Guid.NewGuid().ToString("N");
            var instance = GetModuleHandleW(null);
            _taskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");

            var windowClass = new WndClassEx
            {
                cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
                style = 0,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = instance,
                lpszClassName = _className,
            };

            if (RegisterClassExW(ref windowClass) == 0)
            {
                Fail("注册托盘窗口类失败", Marshal.GetLastWin32Error());
                return;
            }

            // 隐藏的顶层窗口：不显示、不占任务栏；但必须是顶层（不是 message-only），否则收不到
            // TaskbarCreated 广播 —— 资源管理器重启后图标就再也回不来了
            _window = CreateWindowExW(
                0,
                _className,
                "MiHomeTray",
                0,
                0, 0, 0, 0,
                IntPtr.Zero,
                IntPtr.Zero,
                instance,
                IntPtr.Zero);

            if (_window == IntPtr.Zero)
            {
                Fail("创建托盘消息窗口失败", Marshal.GetLastWin32Error());
                return;
            }

            LoadIcon();
            if (!AddIcon())
            {
                return;
            }

            _available = true;
            SignalReady();
            AppLog.Write("系统托盘图标已就绪");

            while (GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
            {
                DispatchMessageW(ref message);
            }

            // 收尾必须在窗口所属线程上做：DestroyWindow 认线程（图标本体已经在 Dispose 里先摘过了）
            AppLog.Write("托盘消息循环结束，开始收尾");
            RemoveIcon();
            if (_window != IntPtr.Zero)
            {
                DestroyWindow(_window);
                _window = IntPtr.Zero;
            }

            AppLog.Write("托盘线程收尾完成");
        }
        catch (Exception ex)
        {
            AppLog.Error("托盘线程异常", ex);
        }
        finally
        {
            // 这几步的耗时决定 Dispose 要不要等：STA 线程退出时 COM 卸载、类注销都可能慢一拍，
            // 记一行时间点，排「托盘线程未在 300 毫秒内退出」时有据可查。
            var stopwatch = Stopwatch.StartNew();
            ReleaseIcon();

            if (_className.Length > 0)
            {
                UnregisterClassW(_className, GetModuleHandleW(null));
                _className = string.Empty;
            }

            // 初始化就失败时也要放开等锁，否则构造方要白等满 5 秒
            SignalReady();
            AppLog.Write($"托盘线程资源已释放（{stopwatch.ElapsedMilliseconds} ms）");

            // 收尾完成的信号要在 finally 里发：Dispose 等的是「窗口 / 图标已清干净」，
            // 不是线程本体退出（STA 线程退出时运行时还会做些自己的清理，几百毫秒起步）。
            _teardown.Set();
        }
    }

    private void Fail(string context, int error)
    {
        AppLog.Error(context, new InvalidOperationException($"Win32 错误码 {error}"));
    }

    /// <summary>优先加载随程序分发的图标；缺失时退回系统默认应用图标（有图标总比没有强）。</summary>
    private void LoadIcon()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "mihome.ico");
        if (File.Exists(path))
        {
            var size = GetSystemMetrics(SmCxSmIcon);
            var handle = LoadImageW(IntPtr.Zero, path, ImageIcon, size, size, LrLoadFromFile);
            if (handle != IntPtr.Zero)
            {
                _icon = handle;
                _ownsIcon = true;
                return;
            }

            AppLog.Warn($"托盘图标文件加载失败（{path}，错误码 {Marshal.GetLastWin32Error()}），改用系统默认图标");
        }
        else
        {
            AppLog.Warn($"托盘图标文件缺失（{path}），改用系统默认图标");
        }

        _icon = LoadIconW(IntPtr.Zero, new IntPtr(IdiApplication));
    }

    private bool AddIcon()
    {
        var data = CreateData();
        data.uFlags = NifMessage | NifIcon | NifTip | NifShowTip;
        data.uCallbackMessage = WmTrayCallback;
        data.hIcon = _icon;
        data.szTip = "小米互联";

        if (!Shell_NotifyIconW(NimAdd, ref data))
        {
            Fail("Shell_NotifyIcon 添加图标失败", Marshal.GetLastWin32Error());
            return false;
        }

        _added = 1;

        // 版本 4：气泡走系统 toast、右键统一成 WM_CONTEXTMENU，且需要显式开 NIF_SHOWTIP 才显示提示
        data.uVersion = NotifyIconVersion4;
        if (!Shell_NotifyIconW(NimSetVersion, ref data))
        {
            AppLog.Warn($"托盘图标未切到 NOTIFYICON_VERSION_4（错误码 {Marshal.GetLastWin32Error()}），退化为经典回调");
        }

        LogIconRect();
        return true;
    }

    /// <summary>
    /// 记一行图标在通知区域的位置：Shell 受理 NIM_ADD 不等于图标真的画出来了，
    /// 这个坐标是「图标已登记到资源管理器」的直接证据，排「托盘看不见」时先看它。
    /// </summary>
    private void LogIconRect()
    {
        var identifier = CreateIdentifier();

        var result = Shell_NotifyIconGetRect(ref identifier, out var rect);
        if (result == 0)
        {
            AppLog.Write($"托盘图标位置：({rect.Left},{rect.Top}) {rect.Right - rect.Left}×{rect.Bottom - rect.Top}");
        }
        else
        {
            AppLog.Warn($"托盘图标已登记但取不到位置（hr=0x{result:X8}）：多出现在图标被折叠进溢出的情况");
        }
    }

    private void RemoveIcon()
    {
        RemoveIconDirect();
    }

    /// <summary>
    /// 直接摘掉图标。<c>NIM_DELETE</c> 只按 <c>hWnd + uID</c> 定位，不需要在窗口所属线程上调用，
    /// 所以退出时由 UI 线程先摘一次——托盘线程若正卡在菜单上，图标就不会一直留在通知区域。
    /// </summary>
    private void RemoveIconDirect()
    {
        // 谁先摘到算谁的：退出时 UI 线程与托盘线程可能同时收尾，重复 NIM_DELETE 会打无谓的失败日志
        if (Interlocked.Exchange(ref _added, 0) == 0)
        {
            return;
        }

        _available = false;

        var data = CreateData();
        if (!Shell_NotifyIconW(NimDelete, ref data))
        {
            AppLog.Warn($"托盘图标摘除失败（错误码 {Marshal.GetLastWin32Error()}）");
        }
    }

    private void ReleaseIcon()
    {
        if (!_ownsIcon)
        {
            _icon = IntPtr.Zero;
            return;
        }

        if (_icon != IntPtr.Zero)
        {
            DestroyIcon(_icon);
        }

        _icon = IntPtr.Zero;
        _ownsIcon = false;
    }

    /// <summary>Explorer 重启后图标会被清掉：收到广播就重新挂一次。</summary>
    private void AddIconSafe()
    {
        try
        {
            Interlocked.Exchange(ref _added, 0);
            _available = AddIcon();
        }
        catch (Exception ex)
        {
            AppLog.Error("托盘图标恢复失败", ex);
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
        guidItem = IconGuid,
    };

    private NotifyIconIdentifier CreateIdentifier() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NotifyIconIdentifier>(),
        hWnd = _window,
        uID = 1,
        guidItem = IconGuid,
    };

    private IntPtr OnWndProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == WmTrayCallback)
        {
            // 版本 4 下 lParam 低字是事件、高字是图标 id；版本 0 下 lParam 本身就是鼠标消息。
            // 两边的事件值不重叠，所以同一套 switch 两种语义都能吃。
            var notification = (uint)(lParam.ToInt64() & 0xFFFF);
            switch (notification)
            {
                // 单击：推迟一个双击间隔再弹控制中心——双击的第一下也是单击，
                // 立刻响应会让浮层闪一下、再被主界面盖住
                case NinSelect:
                case WmLButtonUp:
                    ScheduleControlCenter();
                    return IntPtr.Zero;

                // 键盘选中（焦点在图标上按 Enter / 空格）没有双击语义，直接响应
                case NinKeySelect:
                    InvokeOnUi(_openControlCenter);
                    return IntPtr.Zero;

                // 双击：撤掉还没到点的单击，打开主界面
                case WmLButtonDblClk:
                    OpenMainFromDoubleClick();
                    return IntPtr.Zero;

                case WmContextMenu:
                case WmRButtonUp:
                    ShowMenu();
                    return IntPtr.Zero;

                default:
                    return IntPtr.Zero;
            }
        }

        if (message == WmShowBalloon)
        {
            ShowPendingBalloon();
            return IntPtr.Zero;
        }

        if (_taskbarCreatedMessage != 0 && message == _taskbarCreatedMessage)
        {
            AddIconSafe();
            return IntPtr.Zero;
        }

        if (message == WmClose)
        {
            PostQuitMessage(0);
            return IntPtr.Zero;
        }

        return DefWindowProcW(hWnd, message, wParam, lParam);
    }

    private void ShowPendingBalloon()
    {
        if (!_balloons.TryDequeue(out var request))
        {
            return;
        }

        try
        {
            var data = CreateData();
            data.uFlags = NifInfo;
            data.szInfoTitle = Clip(request.Title, 63);
            data.szInfo = Clip(request.Body, 255);
            data.dwInfoFlags = request.IsError ? NiifError : NiifInfo;
            Shell_NotifyIconW(NimModify, ref data);
        }
        catch (Exception ex)
        {
            AppLog.Error("托盘气泡提示失败", ex);
        }
    }

    /// <summary>
    /// 单击：挂一个延时器，到点才把控制中心的动作投到 UI 线程。
    /// 期间来了双击由 <see cref="OpenMainFromDoubleClick"/> 取消。
    /// </summary>
    private void ScheduleControlCenter()
    {
        if (_disposed)
        {
            return;
        }

        // 双击的最后还会跟一个 WM_LBUTTONUP（→ NIN_SELECT）：把它当单击，
        // 会让控制中心在主界面之后又冒出来
        if (Environment.TickCount64 < Volatile.Read(ref _suppressSingleClickUntil))
        {
            return;
        }

        Interlocked.Exchange(ref _singleClickPending, 1);
        try
        {
            _singleClickTimer.Change(_doubleClickDelay, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // 正在退出，没人需要这个动作了
        }
    }

    private void OnSingleClickElapsed()
    {
        if (_disposed || Interlocked.Exchange(ref _singleClickPending, 0) == 0)
        {
            return;
        }

        InvokeOnUi(_openControlCenter);
    }

    /// <summary>双击：取消待执行的单击、吞掉紧随其后的那一下抬起，然后打开主界面。</summary>
    private void OpenMainFromDoubleClick()
    {
        Interlocked.Exchange(ref _singleClickPending, 0);
        Volatile.Write(ref _suppressSingleClickUntil, Environment.TickCount64 + _doubleClickDelay);
        InvokeOnUi(_openMain);
    }

    /// <summary>
    /// 光标是否正落在托盘图标上。
    /// </summary>
    /// <remarks>
    /// 控制中心浮层靠它区分「点窗口外收起」和「点托盘」：点托盘那一下同样会让浮层失活，
    /// 若按「点窗口外」先隐藏，延迟到点的单击动作就会看到「已隐藏」，把浮层又弹回来（等于点不掉）。
    /// 任何线程都能调（<c>Shell_NotifyIconGetRect</c> 只读 Shell 状态）。
    /// </remarks>
    public bool IsCursorOverIcon()
    {
        if (!_available || _window == IntPtr.Zero)
        {
            return false;
        }

        var identifier = CreateIdentifier();
        if (Shell_NotifyIconGetRect(ref identifier, out var rect) != 0)
        {
            return false;
        }

        if (!GetCursorPos(out var cursor))
        {
            return false;
        }

        return cursor.X >= rect.Left && cursor.X < rect.Right
            && cursor.Y >= rect.Top && cursor.Y < rect.Bottom;
    }

    /// <summary>
    /// 这一次失活是不是「在托盘图标上按下左键」造成的。
    /// </summary>
    /// <remarks>
    /// 窗口失活发生在按下的那一刻，比 <c>WM_LBUTTONUP</c>（我们真正收到单击的地方）早，
    /// 所以只能按「光标在图标上 + 左键还按着」判断。右键不在此列：右键时浮层该照常收起，
    /// 让位给右键菜单。
    /// </remarks>
    public bool IsTrayLeftClickInProgress()
        => (GetAsyncKeyState(VkLButton) & 0x8000) != 0 && IsCursorOverIcon();

    /// <summary>
    /// 右键菜单：菜单项在 UI 线程现算（读的是窗口可见性等界面状态），
    /// 再带着屏幕光标坐标回投到 UI 线程，由 WPF 的自绘菜单 <c>TrayMenuWindow</c> 弹出。
    /// </summary>
    private void ShowMenu()
    {
        // 退出过程中不再弹菜单
        if (_disposed)
        {
            return;
        }

        var entries = BuildMenuEntries();
        GetCursorPos(out var cursor);
        InvokeOnUi(() => _showMenu(entries, cursor.X, cursor.Y));
    }

    /// <summary>
    /// 菜单项要在 UI 线程上算（读的是窗口可见性等界面状态），托盘线程同步等结果；
    /// 超时或失败时返回空列表，右键仍然弹得出菜单框架，不会点了没反应。
    /// </summary>
    private IReadOnlyList<TrayMenuEntry> BuildMenuEntries()
    {
        if (_uiQueue is null)
        {
            return _menuBuilder();
        }

        IReadOnlyList<TrayMenuEntry>? entries = null;
        Exception? failure = null;
        using var done = new ManualResetEventSlim(false);

        var queued = _uiQueue.TryEnqueue(() =>
        {
            try
            {
                entries = _menuBuilder();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                done.Set();
            }
        });

        if (!queued)
        {
            AppLog.Warn("托盘菜单构建无法投递到 UI 线程");
            return Array.Empty<TrayMenuEntry>();
        }

        if (!done.Wait(MenuBuildTimeout))
        {
            AppLog.Warn("托盘菜单构建超时");
            return Array.Empty<TrayMenuEntry>();
        }

        if (failure is not null)
        {
            AppLog.Error("托盘菜单构建失败", failure);
            return Array.Empty<TrayMenuEntry>();
        }

        return entries ?? Array.Empty<TrayMenuEntry>();
    }

    /// <summary>把动作回投到 UI 线程（窗口 / AppWindow 都有线程亲和性，托盘线程不能直接动）。</summary>
    private void InvokeOnUi(Action action)
    {
        if (_disposed)
        {
            return;
        }

        if (_uiQueue is null)
        {
            InvokeSafely(action);
            return;
        }

        if (!_uiQueue.TryEnqueue(() => InvokeSafely(action)))
        {
            AppLog.Warn("托盘动作无法投递到 UI 线程");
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

    /// <summary>气泡文本有长度上限（64 / 256 个字符，含终止符），超长会被截断成半个字。</summary>
    private static string Clip(string text, int max)
        => text.Length <= max ? text : text[..max];

    private sealed record BalloonRequest(string Title, string Body, bool IsError);

    private delegate IntPtr WndProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconIdentifier
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr hWnd;
        public uint Message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint Time;
        public Point Pt;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier identifier, out Rect rect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WndClassEx windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool UnregisterClassW(string className, IntPtr instance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImageW(IntPtr instance, string name, uint type, int cx, int cy, uint load);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadIconW(IntPtr instance, IntPtr iconName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    /// <summary>系统设置里的双击间隔（毫秒）。</summary>
    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    /// <summary>异步键状态：最高位 = 此刻正按着。</summary>
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetMessageW(out Msg message, IntPtr hWnd, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref Msg message);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string message);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);
}
