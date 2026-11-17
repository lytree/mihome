using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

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
    private const int WmNull = 0x0000;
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

    private const uint MfString = 0x0;
    private const uint MfGrayed = 0x1;
    private const uint MfChecked = 0x8;
    private const uint MfSeparator = 0x800;
    private const uint TpmRightButton = 0x0002;
    private const uint TpmReturnCmd = 0x0100;

    /// <summary>菜单项命令 ID 的起点（避开系统保留的 0）。</summary>
    private const int MenuIdBase = 100;

    private const int IdiApplication = 32512;

    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x00000010;

    /// <summary>SM_CXSMICON：托盘图标按它取尺寸，高 DPI 下才不会糊。</summary>
    private const int SmCxSmIcon = 49;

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
    private readonly Action _openMain;
    private readonly DispatcherQueue? _uiQueue;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);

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
    /// <param name="openMain">左键单击 / 双击的动作。</param>
    /// <param name="uiDispatcher">主窗口的 UI 线程队列：菜单项计算与动作执行都在它上面跑。</param>
    public TrayIconService(
        Func<IReadOnlyList<TrayMenuEntry>> menuBuilder,
        Action openMain,
        DispatcherQueue? uiDispatcher = null)
    {
        _menuBuilder = menuBuilder;
        _openMain = openMain;
        _uiQueue = uiDispatcher;
        _wndProc = OnWndProc;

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
        data.szTip = "米家桌面控制台";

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
        var identifier = new NotifyIconIdentifier
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconIdentifier>(),
            hWnd = _window,
            uID = 1,
            guidItem = IconGuid,
        };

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

    private IntPtr OnWndProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == WmTrayCallback)
        {
            // 版本 4 下 lParam 低字是事件、高字是图标 id；版本 0 下 lParam 本身就是鼠标消息。
            // 两边的事件值不重叠，所以同一套 switch 两种语义都能吃。
            var notification = (uint)(lParam.ToInt64() & 0xFFFF);
            switch (notification)
            {
                case NinSelect:
                case NinKeySelect:
                case WmLButtonUp:
                case WmLButtonDblClk:
                    InvokeOnUi(_openMain);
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
    /// 让托盘菜单的宿主窗口拿到前台。
    /// <para>
    /// **为什么需要**：<c>TrackPopupMenu</c> 的宿主窗口不是前台窗口时，菜单是「非激活」的——
    /// 第一次点击只把菜单关掉（返回 0），不会选中菜单项。用户看到的就是「退出要点两次」。
    /// </para>
    /// <para>
    /// 用户点托盘图标时前台属于资源管理器，我们没收到这次输入，单靠 <c>SetForegroundWindow</c>
    /// 常被前台锁拒绝；临时 <c>AttachThreadInput</c> 到自己与前台线程，借它的输入状态把窗口推上前台，
    /// 推完立即断开（共享输入队列不能常驻）。
    /// </para>
    /// </summary>
    private void ActivateOwnerWindow()
    {
        if (_window == IntPtr.Zero || GetForegroundWindow() == _window)
        {
            return;
        }

        var foreground = GetForegroundWindow();
        var foregroundThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, out _);
        var ownThread = GetCurrentThreadId();
        var attached = false;

        if (foregroundThread != 0 && foregroundThread != ownThread)
        {
            attached = AttachThreadInput(ownThread, foregroundThread, true);
        }

        var activated = SetForegroundWindow(_window);

        if (attached)
        {
            AttachThreadInput(ownThread, foregroundThread, false);
        }

        if (!activated || GetForegroundWindow() != _window)
        {
            AppLog.Warn("托盘菜单取不到前台：菜单可能处于非激活状态（第一次点击只会关掉菜单）");
        }
    }

    private void ShowMenu()
    {
        // 退出过程中不再弹菜单：托盘线程一进 TrackPopupMenu 就出不来，
        // 会让「点了退出但图标还在」的时间被拉长（上一版退出要等它 2 秒就是这个原因）。
        if (_disposed)
        {
            return;
        }

        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            AppLog.Warn("创建托盘菜单失败");
            return;
        }

        var actions = new Dictionary<int, Action>();
        var labels = new Dictionary<int, string>();
        try
        {
            var entries = BuildMenuEntries();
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
                labels[command] = entry.Text;

                if (entry.IsEnabled && entry.Invoke is not null)
                {
                    actions[command] = entry.Invoke;
                }
            }

            GetCursorPos(out var cursor);
            ActivateOwnerWindow();
            var chosen = TrackPopupMenu(
                menu,
                TpmRightButton | TpmReturnCmd,
                cursor.X,
                cursor.Y,
                0,
                _window,
                IntPtr.Zero);

            // 菜单收起后给窗口补一条消息：否则菜单会「粘」在屏幕上
            PostMessageW(_window, WmNull, IntPtr.Zero, IntPtr.Zero);

            if (chosen == 0 && actions.Count > 0)
            {
                // 有可点项却回 0：菜单开着但没选中任何一项（点空白处关掉也会走到这里）。
                // 若用户是「点了菜单项却没反应」，这条就是证据：菜单处于非激活状态时，
                // 第一次点击只做激活、不选中。只在排障时关心，所以记 Info。
                AppLog.Write("托盘菜单关闭但未选中任何项");
            }

            if (actions.TryGetValue(chosen, out var action))
            {
                AppLog.Write($"托盘菜单选择：{labels.GetValueOrDefault(chosen, chosen.ToString())}");
                InvokeOnUi(action);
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
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, bool doAttach);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(
        IntPtr menu, uint flags, int x, int y, int reserved, IntPtr hWnd, IntPtr rect);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);
}
