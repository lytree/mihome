using System.Text.Json.Nodes;
using Microsoft.UI.Dispatching;

namespace MiHome.Desktop.Services;

/// <summary>
/// 设备互联域的组合根：会话、电脑管家后端、系统通知与 UI 线程调度。
/// </summary>
/// <remarks>
/// 合并后应用有两个组合根，边界固定：设备控制域走 <c>App.Current</c>（Hub / 定时 / 托盘 / 挂件），
/// 互联域走这里。本类的实例由 <c>App.OnLaunched</c> 通过 <see cref="Initialize"/> 注入，
/// 不再在静态构造期自建设置，避免「静态初始化早于 App 就绪」的时序问题。
/// </remarks>
public static class AppServices
{
    private static SettingsService? _settings;
    private static NotificationService? _notifications;
    private static InterconnectSession? _session;
    private static SmartShareSession? _smartShare;

    /// <summary>互联设置门面。</summary>
    public static SettingsService Settings => _settings
        ?? throw new InvalidOperationException("AppServices 尚未初始化（应由 App.OnLaunched 调用 Initialize）");

    /// <summary>系统通知。</summary>
    public static NotificationService Notifications => _notifications
        ?? throw new InvalidOperationException("AppServices 尚未初始化");

    /// <summary>HyperConnect（JSON-RPC 管道）互联会话。</summary>
    public static InterconnectSession Session => _session
        ?? throw new InvalidOperationException("AppServices 尚未初始化");

    /// <summary>电脑管家（Thrift / SmartShare）互联会话。</summary>
    public static SmartShareSession SmartShare => _smartShare
        ?? throw new InvalidOperationException("AppServices 尚未初始化");

    /// <summary>UI 线程调度器（在 App.OnLaunched 绑定）。</summary>
    public static DispatcherQueue? Dispatcher { get; private set; }

    /// <summary>注入应用设置与 UI 调度器；必须在任何互联页面创建之前调用一次。</summary>
    public static void Initialize(AppSettings appSettings, DispatcherQueue dispatcher)
    {
        if (_settings is not null)
        {
            return;
        }

        Dispatcher = dispatcher;
        _settings = new SettingsService(appSettings);
        _notifications = new NotificationService(_settings);
        _session = new InterconnectSession(_settings);
        _smartShare = new SmartShareSession(_settings);
    }

    /// <summary>把回调切到 UI 线程。</summary>
    public static void Post(Action action)
    {
        var dispatcher = Dispatcher;
        if (dispatcher is null || dispatcher.HasThreadAccess)
        {
            action();
            return;
        }

        dispatcher.TryEnqueue(() => action());
    }

    /// <summary>初始化通知并连接互联会话（原生宿主不可用时按设置回退 Mock）。</summary>
    public static async Task StartAsync()
    {
        Notifications.Initialize();
        Session.EventReceived += OnSessionEvent;
        await Session.InitializeAsync().ConfigureAwait(false);
    }

    /// <summary>回收互联侧资源（会话、电脑管家后端、通知注册）。</summary>
    public static async Task ShutdownAsync()
    {
        Session.EventReceived -= OnSessionEvent;
        await SmartShare.DisposeAsync().ConfigureAwait(false);
        await Session.DisposeAsync().ConfigureAwait(false);
        Notifications.Dispose();
    }

    /// <summary>会话事件统一切到 UI 线程：通知走 WinRT，避免在 RPC 读线程上直接弹。</summary>
    private static void OnSessionEvent(string topic, JsonNode? payload)
        => Post(() => Notifications.HandleInterconnectEvent(topic, payload));
}
