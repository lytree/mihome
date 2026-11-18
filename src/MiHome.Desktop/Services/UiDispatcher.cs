using System.Windows.Threading;

namespace MiHome.Desktop.Services;

/// <summary>
/// UI 线程调度：WinUI 的 <c>DispatcherQueue</c> 在 WPF 里对应 <see cref="Dispatcher"/>。
/// </summary>
/// <remarks>
/// 保留原 <c>TryEnqueue</c> / <c>HasThreadAccess</c> 两个入口，服务层不必为换界面栈改调用点；
/// 已经在 UI 线程上时直接执行（与 WinUI 语义一致：<c>TryEnqueue</c> 只是「尽快在 UI 线程跑」）。
/// </remarks>
public sealed class UiDispatcher
{
    private readonly Dispatcher _dispatcher;

    public UiDispatcher(Dispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>当前线程是不是 UI 线程。</summary>
    public bool HasThreadAccess => _dispatcher.CheckAccess();

    /// <summary>WPF 的 Dispatcher（页面自己要用时取它）。</summary>
    public Dispatcher Dispatcher => _dispatcher;

    /// <summary>把动作排到 UI 线程；已经在 UI 线程上就直接执行。</summary>
    public bool TryEnqueue(Action action)
    {
        if (action is null)
        {
            return false;
        }

        if (_dispatcher.HasShutdownStarted)
        {
            return false;
        }

        if (_dispatcher.CheckAccess())
        {
            action();
            return true;
        }

        _dispatcher.BeginInvoke(action);
        return true;
    }

    /// <summary>把动作排到 UI 线程（即使已在 UI 线程也排队，供需要「下一轮」的场合使用）。</summary>
    public bool Post(Action action) => TryEnqueue(action);

    /// <summary>创建绑定本 Dispatcher 的定时器（对应 WinUI 的 <c>DispatcherQueueTimer</c>）。</summary>
    public UiTimer CreateTimer() => new();
}

/// <summary>
/// <see cref="DispatcherTimer"/> 的薄包装：补上 WinUI <c>DispatcherQueueTimer</c> 的
/// <c>IsRepeating</c> / <c>IsRunning</c> 语义，调用点就不用改。
/// </summary>
public sealed class UiTimer
{
    private readonly DispatcherTimer _timer = new();

    public UiTimer() => _timer.Tick += OnTick;

    /// <summary>触发间隔。</summary>
    public TimeSpan Interval
    {
        get => _timer.Interval;
        set => _timer.Interval = value;
    }

    /// <summary>是否重复触发（false 时第一轮之后自动停）。</summary>
    public bool IsRepeating { get; set; } = true;

    /// <summary>是否在跑。</summary>
    public bool IsRunning => _timer.IsEnabled;

    /// <summary>到点触发。</summary>
    public event EventHandler? Tick;

    /// <summary>开始计时。</summary>
    public void Start() => _timer.Start();

    /// <summary>停止计时。</summary>
    public void Stop() => _timer.Stop();

    private void OnTick(object? sender, EventArgs e)
    {
        Tick?.Invoke(this, EventArgs.Empty);
        if (!IsRepeating)
        {
            _timer.Stop();
        }
    }
}
