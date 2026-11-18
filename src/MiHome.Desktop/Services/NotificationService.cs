using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace MiHome.Desktop.Services;

/// <summary>
/// 系统通知（桌面 Toast）与通知中心入库的统一入口。
/// </summary>
/// <remarks>
/// <para>互联侧：传输到达、传输完成、设备上下线。</para>
/// <para>设备控制侧：定时执行结果、自动化规则执行结果、设备事件与故障告警。</para>
/// <para>每条通知同时写入 <see cref="NotificationCenter"/>，窗口收进托盘时用户仍然能看到。</para>
/// <para>
/// 非打包应用的 Toast 需要「带 AppUserModelID 的开始菜单快捷方式」（见 <see cref="ToastRegistration"/>）；
/// Windows 只在「非管理员进程 + 系统通知已开启」时显示：管理员权限下通知不显示，
/// 注册失败 / 系统关掉通知时统一退回 <see cref="Fallback"/>（托盘气泡），保证提醒仍然落到桌面。
/// </para>
/// </remarks>
public sealed class NotificationService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly AppSettings _app;
    private readonly NotificationCenter _center;
    private bool _registered;

    public NotificationService(SettingsService settings, AppSettings app, NotificationCenter center)
    {
        _settings = settings;
        _app = app;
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

        // 管理员权限下 Toast 不显示，必须先判定，否则会误报「可用」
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
        RefreshSetting();
        if (IsAvailable)
        {
            AppLog.Write("应用通知已注册，系统通知开关为「已启用」");
        }
        else
        {
            AppLog.Warn($"应用通知已注册但被系统拦截：{LastError}");
        }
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

    /// <summary>定时开关执行结果。</summary>
    public void ShowSchedule(string title, string body)
    {
        if (!_app.NotifyOnSchedule)
        {
            return;
        }

        Publish(title, body, "schedule", "mihome", NotificationCategory.Schedule);
    }

    /// <summary>自动化规则执行结果。</summary>
    public void ShowAutomation(string title, string body)
    {
        if (!_app.NotifyOnAutomation)
        {
            return;
        }

        Publish(title, body, "automation", "mihome", NotificationCategory.Automation);
    }

    /// <summary>米家设备主动上报的事件或故障告警。</summary>
    public void ShowDeviceEvent(string title, string body)
    {
        if (!_app.NotifyOnDeviceEvent)
        {
            return;
        }

        Publish(title, body, "device-event", "mihome", NotificationCategory.Device);
    }

    /// <summary>设置页的「发送测试通知」：绕开各开关，直接验证系统通知是否可用。</summary>
    public void ShowTest()
    {
        // 用户可能刚在系统「设置 › 通知」里改了开关，测试前重新读一次真实状态
        RefreshSetting();

        Publish(
            "测试通知",
            $"这是一条来自米家桌面端的测试通知（{DateTime.Now:HH:mm:ss}）。",
            "test",
            "mihome",
            NotificationCategory.System);
    }

    /// <summary>按系统通知设置刷新可用性（仅对已注册成功的进程有效）。</summary>
    private void RefreshSetting()
    {
        if (!_registered)
        {
            return;
        }

        try
        {
            var setting = CreateNotifier().Setting;
            IsAvailable = setting == NotificationSetting.Enabled;
            LastError = IsAvailable ? null : DescribeSetting(setting);
        }
        catch (Exception ex)
        {
            IsAvailable = false;
            LastError = $"读取应用通知设置失败：{ex.Message}";
            AppLog.Warn(LastError);
        }
    }

    public void Dispose() => _registered = false;

    /// <summary>写通知中心并弹系统通知；系统通知不可用时退回托盘气泡。</summary>
    private void Publish(string title, string body, string tag, string group, string category)
    {
        _center.Add(category, title, body);

        var shown = false;
        if (IsAvailable)
        {
            try
            {
                var xml = ToastNotificationManager.GetTemplateContent(ToastTemplateType.ToastText02);
                var texts = xml.GetElementsByTagName("text");
                ((XmlElement)texts[0]).AppendChild(xml.CreateTextNode(title));
                ((XmlElement)texts[1]).AppendChild(xml.CreateTextNode(body));

                // WinRT 的 Tag 上限 16 个字符，超了会抛异常
                var toast = new ToastNotification(xml)
                {
                    Tag = tag.Length > 16 ? tag[..16] : tag,
                    Group = group,
                };

                CreateNotifier().Show(toast);
                shown = true;
            }
            catch (Exception ex)
            {
                LastError = $"显示通知失败：{ex.Message}（0x{ex.HResult:X8}）";
                AppLog.Warn(LastError);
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

    private static ToastNotifier CreateNotifier()
        => ToastNotificationManager.CreateToastNotifier(ToastRegistration.AppUserModelId);

    /// <summary>系统通知被系统拦截时的原因文案（对应 <see cref="NotificationSetting"/>）。</summary>
    private static string DescribeSetting(NotificationSetting setting) => setting switch
    {
        NotificationSetting.DisabledForApplication => "系统「设置 › 通知」里关闭了本应用的通知",
        NotificationSetting.DisabledForUser => "系统通知总开关已关闭（设置 › 系统 › 通知）",
        NotificationSetting.DisabledByGroupPolicy => "通知被组策略禁用",
        _ => $"系统通知不可用（{setting}）",
    };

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
