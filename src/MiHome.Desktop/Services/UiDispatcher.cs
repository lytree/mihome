using AwAUI.Threading;

namespace MiHome.Desktop.Services;

/// <summary>
/// UI 线程调度：AwAUI 的 <see cref="IDispatcher"/> 包装。
/// </summary>
/// <remarks>
/// 保留原 <c>TryEnqueue</c> / <c>HasThreadAccess</c> 两个入口，服务层不必为换界面栈改调用点；
/// 已经在 UI 线程上时直接执行（与 WinUI 语义一致：<c>TryEnqueue</c> 只是「尽快在 UI 线程跑」）。
/// </remarks>
public sealed class UiDispatcher
{
    private readonly IDispatcher _dispatcher;

    public UiDispatcher(IDispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>当前线程是不是 UI 线程。</summary>
    public bool HasThreadAccess => _dispatcher.CheckAccess();

    /// <summary>AwAUI 的平台调度器。</summary>
    public IDispatcher Dispatcher => _dispatcher;

    /// <summary>把动作排到 UI 线程；已经在 UI 线程上就直接执行。</summary>
    public bool TryEnqueue(Action action)
    {
        if (action is null)
        {
            return false;
        }

        if (_dispatcher.CheckAccess())
        {
            action();
            return true;
        }

        _dispatcher.Post(action);
        return true;
    }

    /// <summary>把动作排到 UI 线程（即使已在 UI 线程也排队，供需要「下一轮」的场合使用）。</summary>
    public bool Post(Action action)
    {
        if (action is null)
        {
            return false;
        }

        _dispatcher.Post(action);
        return true;
    }

    /// <summary>创建绑定本调度器的定时器（对应 WinUI 的 <c>DispatcherQueueTimer</c>）。</summary>
    public UiTimer CreateTimer() => new(this);
}

/// <summary>
/// AwAUI 界面定时器：补上 WinUI <c>DispatcherQueueTimer</c> 的
/// <c>IsRepeating</c> / <c>IsRunning</c> 语义，回调始终切回 UI 线程执行。
/// </summary>
public sealed class UiTimer
{
    private readonly UiDispatcher _dispatcher;
    private readonly object _gate = new();
    private Timer? _timer;
    private TimeSpan _interval = TimeSpan.FromMilliseconds(100);
    private bool _isRunning;

    public UiTimer() : this(App.Current?.Ui ?? throw new InvalidOperationException("UI 调度器尚未创建"))
    {
    }

    public UiTimer(UiDispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>触发间隔。</summary>
    public TimeSpan Interval
    {
        get
        {
            lock (_gate)
            {
                return _interval;
            }
        }
        set
        {
            lock (_gate)
            {
                _interval = value;
                if (_isRunning)
                {
                    _timer?.Change(value, Timeout.InfiniteTimeSpan);
                }
            }
        }
    }

    /// <summary>是否重复触发（false 时第一轮之后自动停）。</summary>
    public bool IsRepeating { get; set; } = true;

    /// <summary>是否在跑。</summary>
    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _isRunning;
            }
        }
    }

    /// <summary>到点触发。</summary>
    public event EventHandler? Tick;

    /// <summary>开始计时。</summary>
    public void Start()
    {
        lock (_gate)
        {
            _timer ??= new Timer(OnElapsed);
            _isRunning = true;
            _timer.Change(_interval, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>停止计时。</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _isRunning = false;
            _timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnElapsed(object? state)
    {
        if (!_dispatcher.TryEnqueue(Fire))
        {
            return;
        }
    }

    private void Fire()
    {
        if (!IsRunning)
        {
            return;
        }

        Tick?.Invoke(this, EventArgs.Empty);

        lock (_gate)
        {
            if (!_isRunning)
            {
                return;
            }

            if (!IsRepeating)
            {
                _isRunning = false;
                return;
            }

            _timer?.Change(_interval, Timeout.InfiniteTimeSpan);
        }
    }
}
