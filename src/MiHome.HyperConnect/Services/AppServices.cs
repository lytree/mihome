using System.Text.Json.Nodes;
using Microsoft.UI.Dispatching;

namespace MiHome.HyperConnect.Services;

/// <summary>组合根：进程内单例，页面与 ViewModel 都从这里取服务。</summary>
public static class AppServices
{
    public static SettingsService Settings { get; } = new();

    public static NotificationService Notifications { get; } = new(Settings);

    public static InterconnectSession Session { get; } = new(Settings);

    /// <summary>电脑管家（Thrift / SmartShare）互联会话。</summary>
    public static SmartShareSession SmartShare { get; } = new(Settings);

    /// <summary>UI 线程调度器（在 MainWindow 构造时绑定）。</summary>
    public static DispatcherQueue? Dispatcher { get; set; }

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

    public static async Task InitializeAsync()
    {
        Notifications.Initialize();
        Session.EventReceived += OnSessionEvent;
        await Session.InitializeAsync().ConfigureAwait(false);
    }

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
