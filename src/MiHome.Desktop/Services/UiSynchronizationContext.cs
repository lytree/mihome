namespace MiHome.Desktop.Services;

/// <summary>
/// 把 <c>await</c> 的续体切回 AwAUI UI 线程的 <see cref="SynchronizationContext"/>。
/// </summary>
/// <remarks>
/// 服务层与 ViewModel 原先依赖 WPF 的 DispatcherSynchronizationContext；AwAUI 的消息循环不安装
/// 同步上下文，这里在启动时补一个，保证 <c>ConfigureAwait(true)</c> 与 UI 事件里的异步续体仍在 UI 线程。
/// </remarks>
public sealed class UiSynchronizationContext : SynchronizationContext
{
    private readonly UiDispatcher _dispatcher;

    public UiSynchronizationContext(UiDispatcher dispatcher) => _dispatcher = dispatcher;

    public override void Post(SendOrPostCallback d, object? state)
        => _dispatcher.TryEnqueue(() => d(state));

    public override void Send(SendOrPostCallback d, object? state)
    {
        if (_dispatcher.HasThreadAccess)
        {
            d(state);
            return;
        }

        using var done = new ManualResetEventSlim(false);
        Exception? error = null;
        _dispatcher.TryEnqueue(() =>
        {
            try
            {
                d(state);
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                done.Set();
            }
        });
        done.Wait();
        if (error is not null)
        {
            throw new AggregateException(error);
        }
    }

    public override SynchronizationContext CreateCopy() => new UiSynchronizationContext(_dispatcher);
}
