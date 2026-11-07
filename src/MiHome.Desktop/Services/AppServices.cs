using Microsoft.UI.Dispatching;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Hosting;

namespace MiHome.Desktop.Services;

/// <summary>
/// 设备互联域的组合根：会话、账号统一门面、系统通知与 UI 线程调度。
/// </summary>
/// <remarks>
/// 合并后应用有两个组合根，边界固定：设备控制域走 <c>App.Current</c>（Hub / 定时 / 托盘 / 挂件），
/// 互联域走这里。互联只依赖 HyperConnect（<see cref="InterconnectSession"/>，JSON-RPC + 命名管道）。
/// 本类的实例由 <c>App.OnLaunched</c> 通过
/// <see cref="Initialize"/> 注入，不再在静态构造期自建设置，避免「静态初始化早于 App 就绪」的时序问题。
/// </remarks>
public static class AppServices
{
    private static SettingsService? _settings;
    private static NotificationService? _notifications;
    private static NotificationCenter? _notificationCenter;
    private static InterconnectSession? _interconnect;
    private static MiServiceAccountBridge? _accounts;
    private static ClipboardSyncService? _clipboard;
    private static ClipboardHotkeyService? _clipboardHotkeys;
    private static FileTransferInbox? _transferInbox;

    /// <summary>互联设置门面。</summary>
    public static SettingsService Settings => _settings
        ?? throw new InvalidOperationException("AppServices 尚未初始化（应由 App.OnLaunched 调用 Initialize）");

    /// <summary>系统通知。</summary>
    public static NotificationService Notifications => _notifications
        ?? throw new InvalidOperationException("AppServices 尚未初始化");

    /// <summary>应用内通知中心（导航角标与「通知」页共用）。</summary>
    public static NotificationCenter NotificationCenter => _notificationCenter
        ?? throw new InvalidOperationException("AppServices 尚未初始化");

    /// <summary>HyperConnect 互联会话（主口径：HC JSON-RPC；找不到原生宿主时保持未连接）。</summary>
    public static InterconnectSession Interconnect => _interconnect
        ?? throw new InvalidOperationException("AppServices 尚未初始化");

    /// <summary>
    /// 账号统一门面：米家账号与互联账号的登录态都汇到这里，再由它通知系统 MiService。
    /// 其它位置不要直接碰 <see cref="MiServicePipeClient"/>。
    /// </summary>
    public static MiServiceAccountBridge Accounts => _accounts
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

    /// <summary>UI 线程调度器（在 App.OnLaunched 绑定）。</summary>
    public static DispatcherQueue? Dispatcher { get; private set; }

    /// <summary>注入应用设置、通知中心与 UI 调度器；必须在任何互联页面创建之前调用一次。</summary>
    public static void Initialize(AppSettings appSettings, DispatcherQueue dispatcher, NotificationCenter notificationCenter)
    {
        if (_settings is not null)
        {
            return;
        }

        Dispatcher = dispatcher;
        _notificationCenter = notificationCenter;
        _settings = new SettingsService(appSettings);
        _notifications = new NotificationService(_settings, appSettings, notificationCenter);
        _interconnect = new InterconnectSession(_settings);
        _accounts = new MiServiceAccountBridge(new MiServicePipeClient());
        _clipboard = new ClipboardSyncService(_interconnect, _settings);
        _clipboardHotkeys = new ClipboardHotkeyService();
        _transferInbox = new FileTransferInbox(_interconnect, _notifications, dispatcher);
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

    /// <summary>初始化通知、启动账号通道并连接互联会话（宿主不可用时保持未连接）。</summary>
    public static async Task StartAsync()
    {
        Notifications.Initialize();
        Accounts.Pipe.ConnectionChanged += OnAccountChannelChanged;
        Accounts.ExternalNotificationReceived += OnExternalAccountNotification;
        Accounts.Start();
        AppLog.Write(Accounts.IsAvailable
            ? "MiService 账号通道已启动，等待连接（登录 / 登出会同步给系统账号服务）"
            : "MiService 账号通道：当前平台不支持，已跳过");

        // HC 是唯一主路径：先建立 HC 会话（失败只记录原因，不影响界面启动）。
        // 防火墙放行在会话内部、拉起 MiPcContinuity.exe 之前完成（见 InterconnectSession.InitializeCoreAsync）。
        await Interconnect.InitializeAsync().ConfigureAwait(false);

        // 账号态以 HC 为准，连上后立即对齐一次。
        await RefreshInterconnectAccountAsync().ConfigureAwait(false);
    }

    /// <summary>回收互联侧资源（会话、账号通道、通知注册）。</summary>
    public static async Task ShutdownAsync()
    {
        if (_accounts is not null)
        {
            _accounts.Pipe.ConnectionChanged -= OnAccountChannelChanged;
            _accounts.ExternalNotificationReceived -= OnExternalAccountNotification;
            await _accounts.DisposeAsync().ConfigureAwait(false);
            _accounts = null;
        }

        _transferInbox?.Dispose();
        _transferInbox = null;
        await Interconnect.DisposeAsync().ConfigureAwait(false);
        _clipboardHotkeys?.Dispose();
        _clipboardHotkeys = null;
        Notifications.Dispose();
    }

    /// <summary>账号通道连通性变化写日志（连不上只提示，不影响功能）。</summary>
    private static void OnAccountChannelChanged(bool connected)
    {
        if (connected)
        {
            AppLog.Write("MiService 账号通道已连接");
            return;
        }

        var reason = Accounts.Pipe.LastError;
        AppLog.Write(reason is { Length: > 0 }
            ? $"MiService 账号通道未连接（{reason}），5 秒后重试"
            : "MiService 账号通道未连接，5 秒后重试");
    }

    /// <summary>
    /// 外部（账号中心 / 商店等）触发的登录或登出广播：账号态以 MiService 为准，切换回 UI 线程对齐界面。
    /// 自己请求的回包已在门面里按回声窗口过滤，不会走到这里。
    /// </summary>
    private static void OnExternalAccountNotification(MiServiceNotification kind)
    {
        AppLog.Write($"收到 MiService 账号广播：{kind}");
        Post(() => App.Current.HandleMiServiceAccountBroadcast(kind));
    }

    /// <summary>
    /// 把互联账号态交给统一门面：只读 HC <c>getAccountStatus</c>；方法缺失或读取失败只写日志，
    /// 不臆测登录态。HC 返回 <c>loggedIn=false</c> 照实上报，它只代表账号态，不拿来解释「设备列表为空」。
    /// </summary>
    private static async Task RefreshInterconnectAccountAsync()
    {
        try
        {
            bool? loggedIn = null;

            if (Interconnect.IsConnected && Interconnect.Client is { } client)
            {
                try
                {
                    var status = await client.GetAccountStatusAsync().ConfigureAwait(false);
                    loggedIn = status.LoggedIn;
                    AppLog.Write($"HC 账号态：loggedIn={status.LoggedIn}，source={status.Source}");
                }
                catch (Exception ex) when (ex is InterconnectException { Code: InterconnectErrors.MethodNotFound })
                {
                    AppLog.Write("HC 未实现 getAccountStatus（-32601），账号态保持未知");
                }
                catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
                {
                    AppLog.Warn($"读取 HC 账号态失败：{ex.Message}");
                }
            }

            if (loggedIn is { } value)
            {
                await Accounts.ReportAsync(MiAccountSource.Interconnect, value).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or InvalidOperationException)
        {
            AppLog.Error("同步互联账号态到 MiService 失败", ex);
        }
    }
}
