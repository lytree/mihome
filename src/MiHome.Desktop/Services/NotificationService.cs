namespace MiHome.Desktop.Services;

/// <summary>
/// 系统通知与通知中心入库的统一入口。
/// </summary>
/// <remarks>
/// <para>互联侧：传输到达、传输完成、设备上下线。</para>
/// <para>每条通知同时写入 <see cref="NotificationCenter"/>，窗口收进托盘时用户仍然能看到。</para>
/// <para>
/// 系统通知走 AwAUI 平台通知服务（<see cref="AwAUI.Platform.PlatformBackend.Notifications"/>，
/// Win32 后端是 <c>AwAUI.Win32.Win32NotificationService</c>）：它用原生 COM 直接调 WinRT Toast，
/// 不依赖 <c>Microsoft.Windows.SDK.NET</c> 投影；Toast 不可用时 AwAUI 自己会退回托盘气泡。
/// 管理员权限下 Windows 不显示应用通知，这里先判定并退回 <see cref="Fallback"/>（托盘气泡）。
/// </para>
/// </remarks>
public sealed class NotificationService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly NotificationCenter _center;
    private readonly AwAUI.Platform.NotificationService? _platform;
    private bool _registered;

    public NotificationService(
        SettingsService settings,
        NotificationCenter center,
        AwAUI.Platform.NotificationService? platformNotifications = null)
    {
        _settings = settings;
        _center = center;
        _platform = platformNotifications;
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

        // 管理员权限下 Toast 不显示，必须先判定，否则会误报「可用」
        if (ElevatedServiceRunner.IsElevated())
        {
            IsAvailable = false;
            LastError = "应用以管理员权限运行，Windows 不显示应用通知；请用普通权限启动";
            AppLog.Warn($"应用通知不可用：{LastError}");
            return;
        }

        if (_platform is null)
        {
            IsAvailable = false;
            LastError = "平台通知服务不可用";
            AppLog.Warn($"应用通知不可用：{LastError}");
            return;
        }

        // AwAUI 用进程 AppUserModelID 调 CreateToastNotifierWithId；必须在弹通知前设好
        ToastRegistration.EnsureProcessAppUserModelId();

        if (!ToastRegistration.Ensure())
        {
            IsAvailable = false;
            LastError = "无法注册通知通道（开始菜单快捷方式创建失败）";
            return;
        }

        _registered = true;
        IsAvailable = true;
        LastError = null;
        AppLog.Write("应用通知已注册（AwAUI 平台通知）");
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

        Publish($"{action}完成", body, "transfer-done", NotificationCategory.Transfer);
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
            NotificationCategory.Device);
    }

    /// <summary>设置页的「发送测试通知」：绕开各开关，直接验证系统通知是否可用。</summary>
    public void ShowTest()
    {
        Publish(
            "测试通知",
            $"这是一条来自小米互联桌面端的测试通知（{DateTime.Now:HH:mm:ss}）。",
            "test",
            NotificationCategory.System);
    }

    public void Dispose() => _registered = false;

    /// <summary>写通知中心并弹系统通知；系统通知不可用时退回托盘气泡。</summary>
    private void Publish(string title, string body, string id, string category)
    {
        _center.Add(category, title, body);

        if (IsAvailable && _platform is not null)
        {
            _ = ShowViaPlatformAsync(title, body, id);
            return;
        }

        ShowFallback(title, body);
    }

    private async Task ShowViaPlatformAsync(string title, string body, string id)
    {
        try
        {
            await _platform!.ShowAsync(
                new AwAUI.Platform.NotificationRequest
                {
                    Id = id,
                    Title = title,
                    Body = body,
                },
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LastError = $"显示通知失败：{ex.Message}（0x{ex.HResult:X8}）";
            AppLog.Warn(LastError);
            ShowFallback(title, body);
        }
    }

    private void ShowFallback(string title, string body)
    {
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
