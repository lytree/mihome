using System.Runtime.InteropServices;

namespace MiHome.Desktop.Services;

/// <summary>
/// 跨设备剪贴板开关的全局快捷键（Win32 <c>RegisterHotKey</code> + 消息窗口，不引第三方库）。
/// <para>
/// 复用应用现有的 Win32 消息方式（托盘也是隐藏窗口 + 自定义 WndProc）：这里单独建一个
/// 消息专用窗口，避免和主窗口的 <c>WindowChrome</c> 子类过程抢 <c>WM_HOTKEY</c>。
/// </para>
/// <para>
/// 快捷键字符串沿用设置里的写法（如 <c>Alt+V</c> / <c>Ctrl+Shift+V</c>），至少一个修饰键。
/// 系统同一组合只能注册一次，注册失败时把错误码写进 <see cref="StatusText"/>，界面直接展示。
/// </para>
/// </summary>
public sealed class ClipboardHotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    /// <summary>热键 id（"MH"），只在自家消息窗口内唯一。</summary>
    private const int HotkeyId = 0x4D48;

    private const string ClassName = "MiHomeClipboardHotkeyWindow";

    private static ClipboardHotkeyService? _current;
    private static WndProc? _wndProcDelegate;

    private IntPtr _window;
    private uint _classAtom;
    private bool _registered;
    private Action? _onPressed;

    /// <summary>最近一次注册结果的可读说明。</summary>
    public string StatusText { get; private set; } = "未注册全局快捷键";

    /// <summary>当前是否已注册成功。</summary>
    public bool IsRegistered => _registered;

    /// <summary>注册（或重新注册）快捷键；失败不抛异常，返回 <c>false</c> 并给出原因。</summary>
    public bool Apply(string? shortcut, Action onPressed)
    {
        _onPressed = onPressed;
        Unregister();

        if (string.IsNullOrWhiteSpace(shortcut))
        {
            StatusText = "未设置剪贴板快捷键";
            return false;
        }

        if (!TryParse(shortcut, out var modifiers, out var virtualKey, out var error))
        {
            StatusText = $"快捷键 {shortcut} 未注册：{error}";
            return false;
        }

        if (!EnsureWindow())
        {
            StatusText = "快捷键不可用：无法创建热键消息窗口";
            return false;
        }

        if (!RegisterHotKey(_window, HotkeyId, modifiers | ModNoRepeat, virtualKey))
        {
            var code = Marshal.GetLastWin32Error();
            StatusText = $"快捷键 {shortcut} 未注册：可能已被其他程序占用（错误码 {code}）";
            AppLog.Warn($"注册剪贴板全局快捷键失败：{shortcut}，错误码 {code}");
            return false;
        }

        _registered = true;
        StatusText = $"全局快捷键 {shortcut} 已注册";
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Unregister();

        if (_window != IntPtr.Zero)
        {
            DestroyWindow(_window);
            _window = IntPtr.Zero;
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

    private void Unregister()
    {
        if (_registered && _window != IntPtr.Zero)
        {
            UnregisterHotKey(_window, HotkeyId);
        }

        _registered = false;
    }

    private bool EnsureWindow()
    {
        if (_window != IntPtr.Zero)
        {
            return true;
        }

        try
        {
            _current = this;
            _wndProcDelegate = OnWndProc;
            var instance = GetModuleHandleW(null);

            if (_classAtom == 0)
            {
                var windowClass = new WndClassEx
                {
                    cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
                    lpfnWndProc = _wndProcDelegate,
                    hInstance = instance,
                    lpszClassName = ClassName,
                };
                _classAtom = RegisterClassExW(ref windowClass);
                if (_classAtom == 0)
                {
                    return false;
                }
            }

            // HWND_MESSAGE（-3）：消息专用窗口，不显示、不进任务栏，只收 WM_HOTKEY
            _window = CreateWindowExW(
                0, ClassName, "MiHomeClipboardHotkey", 0,
                0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, instance, IntPtr.Zero);
            return _window != IntPtr.Zero;
        }
        catch (Exception ex)
        {
            AppLog.Error("创建剪贴板热键消息窗口失败", ex);
            return false;
        }
    }

    private static IntPtr OnWndProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == WmHotkey && (int)wParam.ToInt64() == HotkeyId)
        {
            try
            {
                _current?._onPressed?.Invoke();
            }
            catch (Exception ex)
            {
                AppLog.Error("剪贴板快捷键动作失败", ex);
            }

            return IntPtr.Zero;
        }

        return DefWindowProcW(hWnd, message, wParam, lParam);
    }

    /// <summary>解析 <c>Ctrl+Alt+V</c> 这类写法；至少一个修饰键，主键只支持 A-Z / 0-9 / F1-F24。</summary>
    private static bool TryParse(string shortcut, out uint modifiers, out uint virtualKey, out string error)
    {
        modifiers = 0;
        virtualKey = 0;
        error = string.Empty;

        var parts = shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            error = "至少需要一个修饰键（Ctrl / Alt / Shift / Win）加一个主键";
            return false;
        }

        for (var index = 0; index < parts.Length - 1; index++)
        {
            switch (parts[index].ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= ModControl;
                    break;
                case "ALT":
                    modifiers |= ModAlt;
                    break;
                case "SHIFT":
                    modifiers |= ModShift;
                    break;
                case "WIN":
                case "WINDOWS":
                    modifiers |= ModWin;
                    break;
                default:
                    error = $"未知修饰键 {parts[index]}";
                    return false;
            }
        }

        var key = parts[^1].ToUpperInvariant();
        if (key.Length == 1 && key[0] is >= 'A' and <= 'Z')
        {
            virtualKey = (uint)('A' + key[0] - 'A');
            return true;
        }

        if (key.Length == 1 && key[0] is >= '0' and <= '9')
        {
            virtualKey = (uint)('0' + key[0] - '0');
            return true;
        }

        if (key.Length is 2 or 3 && key[0] == 'F'
            && int.TryParse(key[1..], out var number)
            && number is >= 1 and <= 24)
        {
            virtualKey = (uint)(0x70 + number - 1);
            return true;
        }

        error = "主键只支持 A-Z、0-9、F1-F24";
        return false;
    }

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

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WndClassEx windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool UnregisterClassW(string className, IntPtr instance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);
}
