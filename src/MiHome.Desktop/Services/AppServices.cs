
namespace MiHome.Desktop.Services;

/// <summary>
/// 设备互联域的组合根：会话、系统通知与 UI 线程调度。
/// </summary>
/// <remarks>
/// 桌面端只有一个组合根：互联走这里（<see cref="InterconnectSession"/>，Thrift 管道）。
/// 本类的实例由 <c>App.OnStartup</c> 通过
/// <see cref="Initialize"/> 注入，不在静态构造期自建设置，避免「静态初始化早于 App 就绪」的时序问题。
/// </remarks>
public static class AppServices
{
    private static SettingsService? _settings;
    private static NotificationService? _notifications;
    private static NotificationCenter? _notificationCenter;
    private static InterconnectSession? _interconnect;
    private static ClipboardSyncService? _clipboard;
    private static ClipboardHotkeyService? _clipboardHotkeys;
    private static FileTransferInbox? _transferInbox;
    private static TransferSettingsService? _transferSettings;

    /// <summary>互联设置门面。</summary>
    public static SettingsService Settings => _settings
        ?? throw new InvalidOperationException("AppServices 尚未初始化（应由 App.OnLaunched 调用 Initialize）");

    /// <summary>系统通知。</summary>
    public static NotificationService Notifications => _notifications
        ?? throw new InvalidOperationException("AppServices 尚未初始化");

    /// <summary>应用内通知中心（导航角标与「通知」页共用）。</summary>
    public static NotificationCenter NotificationCenter => _notificationCenter
        ?? throw new InvalidOperationException("AppServices 尚未初始化");

    /// <summary>互联会话（小米电脑管家后端；找不到宿主时保持未连接）。</summary>
    public static InterconnectSession Interconnect => _interconnect
        ?? throw new InvalidOperationException("AppServices 尚未初始化");

    /// <summary>跨设备剪贴板开关（控制 + 回读；内容同步由原生负责）。</summary>
    public static ClipboardSyncService Clipboard => _clipboard
        ?? throw new InvalidOperationException("AppServices 尚未初始化");

    /// <summary>剪贴板开关的全局快捷键（Win32 RegisterHotKey）。</summary>
    public static ClipboardHotkeyService ClipboardHotkeys => _clipboardHotkeys
        ?? throw new InvalidOperationException("AppServices 尚未初始化");

    /// <summary>
    /// 文件接收收件箱（应用级常驻）：`transferArrived` 与接收确认不再依赖概览页是否打开。
    /// </summary>
    public static FileTransferInbox TransferInbox => _transferInbox
        ?? throw new InvalidOperationException("AppServices 尚未初始化");

    /// <summary>小米互传的设置项（接收范围、接收目录），设置页与互传页共用。</summary>
    public static TransferSettingsService Transfers => _transferSettings
        ?? throw new InvalidOperationException("AppServices 尚未初始化");

    /// <summary>UI 线程调度器（在 App.OnLaunched 绑定）。</summary>
    public static DispatcherQueue? Dispatcher { get; private set; }

    /// <summary>注入应用设置、通知中心与 UI 调度器；必须在任何互联页面创建之前调用一次。</summary>
    public static void Initialize(
        AppSettings appSettings,
        DispatcherQueue dispatcher,
        NotificationCenter notificationCenter,
        AwAUI.Platform.NotificationService? platformNotifications = null)
    {
        if (_settings is not null)
        {
            return;
        }

        Dispatcher = dispatcher;
        _notificationCenter = notificationCenter;
        _settings = new SettingsService(appSettings);
        _notifications = new NotificationService(_settings, notificationCenter, platformNotifications);
        _interconnect = new InterconnectSession();
        _clipboard = new ClipboardSyncService(_interconnect, _settings);
        _clipboardHotkeys = new ClipboardHotkeyService();
        _transferInbox = new FileTransferInbox(_interconnect, _notifications, dispatcher);
        _transferSettings = new TransferSettingsService(_interconnect, _settings);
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

    /// <summary>初始化通知并连接互联会话（宿主不可用时保持未连接）。</summary>
    public static async Task StartAsync()
    {
        Notifications.Initialize();

        // 唯一后端是小米电脑管家；失败只记录原因，不影响界面启动。
        await Interconnect.InitializeAsync().ConfigureAwait(false);
    }

    /// <summary>回收互联侧资源（会话、通知注册）。</summary>
    /// <remarks>
    /// 只释放、不置空：退出过程中 <c>Exit()</c> 销毁 XAML，页面还会走一次 <c>Unloaded</c>，
    /// 它们的 <c>Detach()</c> 要反订阅这里的服务。字段置空会让页面拿到
    /// 「AppServices 尚未初始化」的异常，而这条异常正好落在退出路径上。
    /// </remarks>
    public static async Task ShutdownAsync()
    {
        _transferInbox?.Dispose();
        await Interconnect.DisposeAsync().ConfigureAwait(false);
        _clipboardHotkeys?.Dispose();
        Notifications.Dispose();
    }
}
