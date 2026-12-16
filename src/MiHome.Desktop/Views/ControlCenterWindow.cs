using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.Views;

/// <summary>
/// 托盘控制中心浮层（328×568，贴托盘图标）。
/// </summary>
/// <remarks>
/// 点窗口外自动收起，但对话框 / 文件选择器抢走激活时由 <see cref="SuppressAutoHide"/> 压住；
/// 浮层只是隐藏不是关闭，隐藏时摘掉 <see cref="InterconnectHost"/> 的注册，
/// 否则它会一直压在栈顶，主窗口里的 Open 会全部转发进看不见的浮层。
/// </remarks>
public sealed class ControlCenterWindow
{
    private const int VkLeftButton = 0x01;
    private const float Width = 328f;
    private const float Height = 568f;

    private readonly Window _window;
    private readonly ControlCenterView _view;
    private bool _suppressHide;
    private IDisposable? _navigation;
    private UiTimer? _hideAfterDragTimer;

    /// <summary>当前控制中心实例（子页弹选择器 / 对话框时用于压住自动收起）。</summary>
    public static ControlCenterWindow? Current { get; private set; }

    public ControlCenterWindow()
    {
        _view = new ControlCenterView();
        _window = new Window(new WindowOptions
        {
            Title = "小米互联",
            Size = new Size(Width, Height),
            MinWidth = Width,
            MaxWidth = Width,
            MinHeight = Height,
            MaxHeight = Height,
            Resizable = false,
            ShowInTaskbar = false,
            Topmost = true,
            Decorations = WindowDecorations.None,
            StartupLocation = WindowStartupLocation.Manual,
            Backdrop = WindowBackdrop.Acrylic,
        })
        {
            Content = _view,
        };

        Current = this;
        _window.Deactivated += OnDeactivated;
        _window.Activated += _ => StopDragHideTimer();
        _window.Closed += _ =>
        {
            DetachHost();
            StopDragHideTimer();
            if (ReferenceEquals(Current, this))
            {
                Current = null;
            }
        };
    }

    /// <summary>浮层是否正在显示。</summary>
    public bool IsVisible => _window.IsVisible;

    /// <summary>贴托盘图标位置显示：按主屏工作区右下角留 12px 边距。</summary>
    public void ShowNearTray()
    {
        AttachHost();
        _suppressHide = false;

        var area = App.Current.Platform.Screens?.Primary.WorkingArea ?? new Rect(0, 0, 1920, 1080);
        _window.Position = new Point(area.Right - Width - 12, area.Bottom - Height - 12);
        _window.Topmost = true;
        _window.Show();
        _view.OnShown();
        _window.BringToFront();
    }

    /// <summary>收起浮层（不销毁），同时摘掉导航注册。</summary>
    public void Hide()
    {
        DetachHost();
        StopDragHideTimer();
        _window.Hide();
    }

    /// <summary>关闭浮层。</summary>
    public void Close()
    {
        DetachHost();
        StopDragHideTimer();
        _window.Close();
    }

    /// <summary>子页要弹对话框 / 系统选择器前调用，避免浮层被抢激活后自动收起。</summary>
    public void SuppressAutoHide() => _suppressHide = true;

    /// <summary>对话框结束后恢复自动收起。</summary>
    public void ResumeAutoHide() => _suppressHide = false;

    /// <summary>文件落到浮层里：停掉拖拽后的自动收起轮询并把激活收回来。</summary>
    public void NotifyFileDropped()
    {
        StopDragHideTimer();
        ForceForeground();
    }

    private void AttachHost()
    {
        if (_navigation is null)
        {
            _navigation = InterconnectHost.Attach(_view.OpenSub, _view.GoHome);
        }
    }

    private void DetachHost()
    {
        _navigation?.Dispose();
        _navigation = null;
    }

    private void OnDeactivated(Window window)
    {
        // 点窗口外收起，但对话框 / 文件选择器抢走激活时不能跟着消失
        if (_suppressHide)
        {
            return;
        }

        // 点托盘图标不算「点窗口外」：那一下要用来切换浮层显隐。
        if (App.Current.Tray?.IsTrayLeftClickInProgress() == true)
        {
            return;
        }

        // 从资源管理器拖文件过来时，拖拽源抢走激活（左键一直按着），
        // 等左键松开再看：拖进来落下时浮层被收回激活，就保持显示。
        if (IsLeftButtonDown())
        {
            StartDragHideTimer();
            return;
        }

        App.Current.Ui.Post(() =>
        {
            if (_suppressHide || _window.IsActive)
            {
                return;
            }

            Hide();
        });
    }

    /// <summary>拖拽期间按左键状态轮询：松开且浮层没被激活才收起。</summary>
    private void StartDragHideTimer()
    {
        if (_hideAfterDragTimer is null)
        {
            _hideAfterDragTimer = new UiTimer(App.Current.Ui)
            {
                Interval = TimeSpan.FromMilliseconds(120),
                IsRepeating = true,
            };
            _hideAfterDragTimer.Tick += OnDragHideTimerTick;
        }

        _hideAfterDragTimer.Start();
    }

    private void StopDragHideTimer() => _hideAfterDragTimer?.Stop();

    private void OnDragHideTimerTick(object? sender, EventArgs e)
    {
        if (_window.IsActive || _suppressHide)
        {
            StopDragHideTimer();
            return;
        }

        // 还按着左键说明拖拽没结束，继续等
        if (IsLeftButtonDown())
        {
            return;
        }

        StopDragHideTimer();
        Hide();
    }

    /// <summary>落下时前台多半还属于资源管理器，临时共享输入队列把浮层推上前台。</summary>
    private void ForceForeground()
    {
        var handle = _window.TryGetPlatformHandle()?.Handle ?? 0;
        if (handle == 0)
        {
            return;
        }

        var foreground = GetForegroundWindow();
        var foregroundThread = foreground == 0 ? 0 : GetWindowThreadProcessId(foreground, out _);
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

    private static bool IsLeftButtonDown() => (GetAsyncKeyState(VkLeftButton) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(nint handle, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, bool doAttach);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetForegroundWindow(nint handle);
}
