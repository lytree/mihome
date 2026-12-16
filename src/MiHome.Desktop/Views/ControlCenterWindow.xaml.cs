using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>
/// 托盘控制中心：328×568 的亚克力浮层，托盘右键 / 标题栏按钮都能打开。
/// </summary>
/// <remarks>
/// 布局照小米电脑管家的控制中心：账号头 + 设备图标行 + 四项功能宫格，
/// 点任一功能在同一个窗口里切到子页（左上角出现返回按钮），点窗口外自动收起。
/// </remarks>
public sealed partial class ControlCenterWindow : Window
{
    private const int VkLeftButton = 0x01;

    private readonly Stack<string> _history = new();
    private bool _suppressHide;
    private IDisposable? _navigation;
    private InterconnectHomeView? _home;
    private TransfersView? _transfersView;
    private DispatcherTimer? _hideAfterDragTimer;

    /// <summary>创建控制中心浮层。</summary>
    public ControlCenterWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => ShowHome();
        Closed += (_, _) =>
        {
            _navigation?.Dispose();
            _navigation = null;
            StopDragHideTimer();
        };

        // 文件落下后把焦点收回浮层：拖拽期间本来就没激活，不收回会被判定成「点了窗口外」
        AddHandler(DragDrop.DropEvent, new DragEventHandler(OnWindowDrop), true);
        Activated += (_, _) => StopDragHideTimer();

        // 浮层只是隐藏不是关闭：隐藏时必须把 InterconnectHost 注册摘掉，
        // 否则它会一直压在栈顶，主窗口里的 Open 全部被转发进看不见的浮层。
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is false)
            {
                _navigation?.Dispose();
                _navigation = null;
                StopDragHideTimer();
            }
        };
    }

    /// <summary>贴托盘图标弹出：主屏右下角、任务栏之上；已经显示时只切回前台。</summary>
    public void ShowNearTray()
    {
        AttachHost();

        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 12;
        Top = area.Bottom - Height - 12;

        // 主题可能在运行中切过，每次弹出按当前深浅色重刷一遍 DWM 底板
        WindowBackdrop.Apply(this, ThemeService.IsDark);

        Show();
        Activate();
        Focus();
    }

    /// <inheritdoc />
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowBackdrop.Apply(this, ThemeService.IsDark);
    }

    private void ShowHome()
    {
        _history.Clear();
        BackButton.Visibility = Visibility.Collapsed;
        TitleText.Text = "控制中心";
        AttachHost();
        _home = (InterconnectHomeView)InterconnectViews.CreateOverview();
        Host.Content = _home;
        BindTransfersPage(null);
    }

    private void AttachHost()
    {
        if (_navigation is null)
        {
            _navigation = InterconnectHost.Attach(OpenSub, GoHome);
        }
    }

    /// <summary>切到子页（互传 / 妙享桌面 / 设备互联 / 剪贴板 / 运行环境 / 设备详情）。</summary>
    private void OpenSub(string tag)
    {
        // 设备详情沿用首页的选中设备；首页 VM 在换页时会被摘掉订阅，这里给详情一份新 VM。
        var view = tag == "detail" && _home is not null
            ? InterconnectViews.CreateDetail(new ViewModels.DevicesViewModel(), _home.ViewModel.SelectedDevice)
            : InterconnectViews.CreateSub(tag);
        if (view is null)
        {
            return;
        }

        _history.Push(TitleText.Text);
        BackButton.Visibility = Visibility.Visible;
        TitleText.Text = tag switch
        {
            "transfers" => "小米互传",
            "screen" => "妙享桌面",
            "devices" => "设备互联",
            "clipboard" => "跨设备剪贴板",
            "environment" => "运行环境",
            "detail" => "设备详情",
            _ => "控制中心",
        };

        Host.Content = view;
        BindTransfersPage(view as TransfersView);
    }

    /// <summary>
    /// 互传设备页把「‹ 传输列表」并到顶栏：标题跟着设备页状态切换，返回也先回互传首页。
    /// </summary>
    private void BindTransfersPage(TransfersView? view)
    {
        if (_transfersView is { } previous)
        {
            previous.ViewModel.PropertyChanged -= OnTransfersViewModelChanged;
        }

        _transfersView = view;
        if (view is null)
        {
            return;
        }

        view.ViewModel.PropertyChanged += OnTransfersViewModelChanged;
        UpdateTransfersChrome();
    }

    private void OnTransfersViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TransfersViewModel.IsDevicePageOpen))
        {
            UpdateTransfersChrome();
        }
    }

    private void UpdateTransfersChrome()
    {
        if (_transfersView?.ViewModel is { } vm)
        {
            TitleText.Text = vm.IsDevicePageOpen ? "传输列表" : "小米互传";
        }
    }

    private void GoHome()
    {
        if (_history.Count == 0)
        {
            ShowHome();
            return;
        }

        var title = _history.Pop();
        TitleText.Text = title;
        BackButton.Visibility = _history.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _home = (InterconnectHomeView)InterconnectViews.CreateOverview();
        Host.Content = _home;
        BindTransfersPage(null);
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        // 设备传输页的返回先退回互传首页，再交给顶栏的常规返回
        if (_transfersView?.ViewModel is { IsDevicePageOpen: true } vm)
        {
            vm.CloseDevicePage();
            return;
        }

        GoHome();
    }

    private void OnOpenMainClick(object sender, RoutedEventArgs e)
    {
        Hide();
        App.Current.ShowMainWindow();
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        // 点窗口外收起，但对话框 / 文件选择器抢走激活时不能跟着消失
        if (_suppressHide)
        {
            return;
        }

        // 点托盘图标不算「点窗口外」：那一下要用来切换浮层显隐。
        // 若这里先隐藏，延迟一个双击间隔才到达的单击动作会看到「已隐藏」，于是又把浮层弹回来。
        if (App.Current.Tray?.IsTrayLeftClickInProgress() == true)
        {
            return;
        }

        // 从资源管理器拖文件过来时，拖拽源抢走激活（左键一直按着），
        // 这不代表用户点了窗口外；此时若收起，用户还没把文件拖到互传页目标就没了。
        // 改成等左键松开再看：拖进来落下时浮层被收回激活，就保持显示。
        if (IsLeftButtonDown())
        {
            StartDragHideTimer();
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (IsActive)
            {
                return;
            }

            Hide();
        }, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>拖拽期间按左键状态轮询：松开且浮层没被激活才收起。</summary>
    private void StartDragHideTimer()
    {
        if (_hideAfterDragTimer is null)
        {
            _hideAfterDragTimer = new DispatcherTimer(
                TimeSpan.FromMilliseconds(120), DispatcherPriority.Background, OnDragHideTimerTick, Dispatcher);
        }

        _hideAfterDragTimer.Start();
    }

    private void StopDragHideTimer() => _hideAfterDragTimer?.Stop();

    private void OnDragHideTimerTick(object? sender, EventArgs e)
    {
        if (IsActive || _suppressHide)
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

    /// <summary>文件落到浮层里：把激活收回来并停掉「拖拽后自动收起」的轮询。</summary>
    private void OnWindowDrop(object sender, DragEventArgs e)
    {
        StopDragHideTimer();
        ForceForeground();
    }

    /// <summary>
    /// 落下时前台多半还属于资源管理器，WPF 的 <see cref="Window.Activate"/> 可能被前台锁拒绝；
    /// 临时共享输入队列把浮层推上前台，否则下一轮失活判定会说它没激活过。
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

    private static bool IsLeftButtonDown() => (GetAsyncKeyState(VkLeftButton) & 0x8000) != 0;

    /// <summary>子页要弹对话框 / 系统选择器前调用，避免浮层被抢激活后自动收起。</summary>
    public void SuppressAutoHide() => _suppressHide = true;

    /// <summary>对话框结束后恢复自动收起。</summary>
    public void ResumeAutoHide() => _suppressHide = false;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, bool doAttach);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetForegroundWindow(IntPtr handle);
}
