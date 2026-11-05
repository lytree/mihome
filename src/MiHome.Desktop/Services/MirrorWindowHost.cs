using System.Diagnostics;
using MiHome.Interconnect.Hosting;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace MiHome.Desktop.Services;

/// <summary>投屏嵌入状态。</summary>
public enum MirrorHostState
{
    /// <summary>还没有投屏窗口（未打开或已关闭）。</summary>
    Idle,

    /// <summary>已打开投屏，但画面窗口还没出现。</summary>
    Waiting,

    /// <summary>画面已嵌入到本窗口的指定区域。</summary>
    Embedded,

    /// <summary>使用原生独立窗口显示（未嵌入）。</summary>
    Detached,

    /// <summary>嵌入失败（例如权限/样式受限）。</summary>
    Failed,
}

/// <summary>
/// 把原生投屏窗口（MiScreenShare.exe）嵌进 WinUI3 页面：
/// 妙享桌面的画面由原生进程渲染，libmirror 只有 C++ 导出，所以这里采用"宿主 HWND 嵌入"方案——
/// 轮询找到目标窗口 → 挂到 XAML 内容岛子窗口 → 按 XAML 区域换算物理像素定位；页面离开时还原成顶层窗口。
/// </summary>
public sealed class MirrorWindowHost : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    private readonly FrameworkElement _anchor;
    private readonly Func<nint> _ownerWindowProvider;
    private readonly DispatcherQueue? _dispatcher;

    private DispatcherQueueTimer? _timer;
    private nint _child;
    private nint _hostHandle;
    private bool _hostIsOwnerWindow;
    private WindowSnapshot? _snapshot;
    private bool _embedEnabled = true;
    private bool _started;
    private MirrorHostState _state = MirrorHostState.Idle;

    public MirrorWindowHost(FrameworkElement anchor, Func<nint> ownerWindowProvider)
    {
        _anchor = anchor;
        _ownerWindowProvider = ownerWindowProvider;
        _dispatcher = DispatcherQueue.GetForCurrentThread() ?? AppServices.Dispatcher;
    }

    public MirrorHostState State => _state;

    /// <summary>被嵌入的原生窗口句柄（0 表示未嵌入）。</summary>
    public nint ChildHandle => _child;

    public bool IsEmbedded => _child != 0;

    /// <summary>状态变化（在 UI 线程触发）。</summary>
    public event Action<MirrorHostState>? StateChanged;

    /// <summary>开始轮询原生投屏窗口。</summary>
    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        _anchor.SizeChanged += OnAnchorSizeChanged;

        if (_dispatcher is null)
        {
            return;
        }

        _timer = _dispatcher.CreateTimer();
        _timer.Interval = PollInterval;
        _timer.IsRepeating = true;
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Tick();
    }

    /// <summary>停止轮询并把窗口还原成独立窗口。</summary>
    public void Stop()
    {
        if (!_started)
        {
            Detach();
            return;
        }

        _started = false;
        _anchor.SizeChanged -= OnAnchorSizeChanged;

        if (_timer is not null)
        {
            _timer.Stop();
            _timer = null;
        }

        Detach();
        SetState(MirrorHostState.Idle);
    }

    /// <summary>切换"嵌入到本窗口 / 使用原生窗口"。</summary>
    public void SetEmbedding(bool enabled)
    {
        if (_embedEnabled == enabled)
        {
            return;
        }

        _embedEnabled = enabled;
        if (!enabled)
        {
            Detach();
        }

        Tick();
    }

    /// <summary>立即重排一次（窗口缩放后调用）。</summary>
    public void Refresh() => Tick();

    public void Dispose() => Stop();

    private void Tick()
    {
        try
        {
            if (!_started || !_anchor.IsLoaded)
            {
                return;
            }

            if (!_embedEnabled)
            {
                if (_child != 0)
                {
                    Detach();
                }

                SetState(FindWindow() is null ? MirrorHostState.Idle : MirrorHostState.Detached);
                return;
            }

            if (_child != 0)
            {
                if (WindowInterop.IsWindow(_child))
                {
                    Layout();
                    SetState(MirrorHostState.Embedded);
                    return;
                }

                // 原生进程退出 / 窗口被销毁
                _child = 0;
                _snapshot = null;
                _hostHandle = 0;
            }

            var window = FindWindow();
            if (window is null)
            {
                if (_state != MirrorHostState.Waiting)
                {
                    // 排障用：区分「原生没拉起 MiScreenShare」与「拉起了但没有可见窗口」
                    AppLog.Write($"未找到 {MirrorWindowSelector.DefaultProcessName} 投屏窗口" +
                        $"（进程 {MirrorProcessCount()} 个），继续等待");
                }

                SetState(MirrorHostState.Waiting);
                return;
            }

            var host = ResolveHostWindow();
            if (host == 0)
            {
                SetState(MirrorHostState.Failed);
                return;
            }

            _hostIsOwnerWindow = host == _ownerWindowProvider();
            var snapshot = WindowInterop.Attach(window.Handle, host);
            if (snapshot is null)
            {
                SetState(MirrorHostState.Failed);
                return;
            }

            _snapshot = snapshot;
            _child = window.Handle;
            _hostHandle = host;
            Layout();
            AppLog.Write($"已嵌入投屏窗口：handle=0x{window.Handle:X}，class={window.ClassName ?? "-"}，" +
                $"title={window.Title ?? "-"}，size={window.Width}x{window.Height}");
            SetState(MirrorHostState.Embedded);
        }
        catch (Exception)
        {
            // 轮询失败不打断 UI；下一次 tick 重试
            Detach();
            SetState(MirrorHostState.Failed);
        }
    }

    private MirrorWindowInfo? FindWindow()
    {
        var windows = WindowInterop.EnumerateProcessWindows();
        return MirrorWindowSelector.Select(windows);
    }

    private static int MirrorProcessCount()
    {
        try
        {
            return Process.GetProcessesByName(MirrorWindowSelector.DefaultProcessName).Length;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    private nint ResolveHostWindow()
    {
        var owner = _ownerWindowProvider();
        if (owner == 0)
        {
            return 0;
        }

        return WindowInterop.FindContentHost(owner);
    }

    private void Layout()
    {
        if (_child == 0 || !_anchor.IsLoaded)
        {
            return;
        }

        // 以 XAML 根为基准换算成宿主客户区的物理像素
        var transform = _anchor.TransformToVisual(null);
        var origin = transform.TransformPoint(new Windows.Foundation.Point(0, 0));
        var scale = _anchor.XamlRoot?.RasterizationScale ?? 1.0;
        WindowInterop.Point offset = _hostIsOwnerWindow
            ? WindowInterop.GetClientOffset(_hostHandle)
            : default;

        var x = (int)Math.Round(origin.X * scale) + offset.X;
        var y = (int)Math.Round(origin.Y * scale) + offset.Y;
        var width = (int)Math.Round(_anchor.ActualWidth * scale);
        var height = (int)Math.Round(_anchor.ActualHeight * scale);

        WindowInterop.Move(_child, x, y, width, height);
    }

    private void OnAnchorSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsEmbedded)
        {
            Layout();
        }
    }

    private void Detach()
    {
        var snapshot = _snapshot;
        _child = 0;
        _snapshot = null;
        _hostHandle = 0;
        _hostIsOwnerWindow = false;

        if (snapshot is null)
        {
            return;
        }

        try
        {
            WindowInterop.Detach(snapshot);
        }
        catch (Exception)
        {
            // 窗口可能已经关闭
        }
    }

    private void SetState(MirrorHostState state)
    {
        if (_state == state)
        {
            return;
        }

        _state = state;
        StateChanged?.Invoke(state);
    }
}
