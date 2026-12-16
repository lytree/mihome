namespace MiHome.Desktop.Services;

/// <summary>
/// 系统通知（桌面 Toast）与通知中心入库的统一入口。
/// </summary>
/// <remarks>
/// <para>互联侧：传输到达、传输完成、设备上下线。</para>
/// <para>每条通知同时写入 <see cref="NotificationCenter"/>，窗口收进托盘时用户仍然能看到。</para>
/// <para>
/// 非打包应用的 Toast 需要「带 AppUserModelID 的开始菜单快捷方式」（见 <see cref="ToastRegistration"/>）；
/// Windows 只在「非管理员进程 + 系统通知已开启」时显示：管理员权限下通知不显示，
/// 注册失败 / 系统关掉通知时统一退回 <see cref="Fallback"/>（托盘气泡），保证提醒仍然落到桌面。
/// </para>
/// <para>
/// 本类**不得**出现任何 Windows.* / WinRT 类型：启动路径会走到 <see cref="Initialize"/>，
/// 而系统 Toast 的全部 WinRT 引用都隔离在 <see cref="ToastChannel"/> 里（第一次真正用 Toast 时
/// 才把 <c>Microsoft.Windows.SDK.NET.dll</c>（约 25 MB）加载进进程）。系统设置状态因此是
/// 惰性读取的：启动只注册快捷方式，不读 <c>ToastNotifier.Setting</c>。
/// </para>
/// </remarks>
public sealed class NotificationService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly NotificationCenter _center;
    private bool _registered;
    private bool _settingChecked;

    public NotificationService(SettingsService settings, NotificationCenter center)
    {
        _settings = settings;
        _center = center;
    }

    public bool IsAvailable { get; private set; }

    public string? LastError { get; private set; }

    /// <summary>
    /// 系统通知不可用时的兜底提醒（托盘气泡）：由 App 在托盘创建后注入。
    /// 参数为标题、正文、是否按错误样式显示。
    /// </summary>
    public Action<string, string, bool>? Fallback { get; set; }

    /// <summary>注册通知：必须在应用启动早期调用一次。</summary>
    public void Initialize()
    {
        if (_registered)
        {
            return;
        }

        // 管理员权限下 Toast 不显示，必须先判定，否则会误报「可用」。
        // 这条判定不碰 WinRT（TokenElevation），不会把 Windows.SDK.NET.dll 拉进进程。
        if (ElevatedServiceRunner.IsElevated())
        {
            IsAvailable = false;
            LastError = "应用以管理员权限运行，Windows 不显示应用通知；请用普通权限启动";
            AppLog.Warn($"应用通知不可用：{LastError}");
            return;
        }

        if (!ToastRegistration.Ensure())
        {
            IsAvailable = false;
            LastError = "无法注册通知通道（开始菜单快捷方式创建失败）";
            return;
        }

        _registered = true;
        AppLog.Write("应用通知已注册（开始菜单快捷方式就绪；系统通知状态在首次使用时读取）");
    }

    /// <summary>传输到达通知（带设备名）。</summary>
    public void ShowTransferArrived(string deviceName, int fileCount)
    {
        if (!_settings.NotifyOnTransfer)
        {
            return;
        }

        Publish(
            "收到新文件",
            $"{deviceName} 想向你发送 {fileCount} 个文件，请在弹窗里接受，或到「概览 › 小米互传」确认。",
            "transfer-arrived",
            "interconnect",
            NotificationCategory.Transfer);
    }

    /// <summary>传输完成通知；按方向区分「接收完成」与「发送完成」。</summary>
    public void ShowTransferCompleted(string deviceName, string? fileName, long totalBytes, string? direction = null)
    {
        if (!_settings.NotifyOnTransfer)
        {
            return;
        }

        var sending = string.Equals(direction, "send", StringComparison.OrdinalIgnoreCase);
        var action = sending ? "发送" : "接收";
        var body = string.IsNullOrEmpty(fileName)
            ? $"{deviceName} 的文件{action}已完成（{FormatSize(totalBytes)}）。"
            : $"{fileName} 已{action}完成（{FormatSize(totalBytes)}），对方设备 {deviceName}。";

        Publish($"{action}完成", body, "transfer-done", "interconnect", NotificationCategory.Transfer);
    }

    /// <summary>互联设备上线/下线通知。</summary>
    public void ShowDeviceChanged(string deviceName, bool online)
    {
        if (!_settings.NotifyOnDeviceChange)
        {
            return;
        }

        Publish(
            online ? "设备已连接" : "设备已断开",
            online ? $"{deviceName} 已上线，可以开始互联。" : $"{deviceName} 已离线。",
            "device-changed",
            "interconnect",
            NotificationCategory.Device);
    }

    /// <summary>设置页的「发送测试通知」：绕开各开关，直接验证系统通知是否可用。</summary>
    public void ShowTest()
    {
        // 用户可能刚在系统「设置 › 通知」里改了开关，测试前重新读一次真实状态
        RefreshSetting();

        Publish(
            "测试通知",
            $"这是一条来自小米互联桌面端的测试通知（{DateTime.Now:HH:mm:ss}）。",
            "test",
            "interconnect",
            NotificationCategory.System);
    }

    /// <summary>
    /// 按系统通知设置刷新可用性（仅对已注册成功的进程有效）。
    /// <para>这是启动路径之外的懒触发点：只有弹 Toast 或设置页读状态才会走到 WinRT。</para>
    /// </summary>
    private void RefreshSetting()    {
        if (!_registered)
        {
            return;
        }

        _settingChecked = true;
        var (enabled, error) = ToastChannel.ReadSetting();
        IsAvailable = enabled;
        LastError = error;
        if (!enabled && error is not null)
        {
            AppLog.Warn(error);
        }
    }

    /// <summary>设置页读状态用：显式触发一次系统通知状态刷新（首次调用会加载 WinRT 投影）。</summary>
    public void RefreshAvailability() => RefreshSetting();

    public void Dispose() => _registered = false;

    /// <summary>写通知中心并弹系统通知；系统通知不可用时退回托盘气泡。</summary>
    private void Publish(string title, string body, string tag, string group, string category)
    {
        _center.Add(category, title, body);

        if (!_settingChecked)
        {
            RefreshSetting();
        }

        var shown = false;
        if (IsAvailable)
        {
            var error = ToastChannel.TryShow(title, body, tag, group);
            if (error is null)
            {
                shown = true;
            }
            else
            {
                LastError = error;
                AppLog.Warn(error);
            }
        }

        if (shown)
        {
            return;
        }

        // 管理员权限 / 通知被系统关闭 / 注册失败时，用托盘气泡保证用户仍能看到提醒
        try
        {
            Fallback?.Invoke(title, body, false);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"托盘气泡提示失败：{ex.Message}");
        }
    }

    /// <summary>字节数格式化（B / KB / MB / GB，保留 1 位小数）。</summary>
    private static string FormatSize(long bytes)
    {
        var value = Math.Max(bytes, 0);
        if (value < 1024)
        {
            return $"{value} B";
        }

        var kilobytes = value / 1024d;
        if (kilobytes < 1024)
        {
            return $"{kilobytes:0.#} KB";
        }

        var megabytes = kilobytes / 1024d;
        return megabytes < 1024 ? $"{megabytes:0.#} MB" : $"{megabytes / 1024d:0.#} GB";
    }
}
