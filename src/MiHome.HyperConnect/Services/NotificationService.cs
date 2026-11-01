using System.Text.Json.Nodes;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using MiHome.Interconnect.Protocol;

namespace MiHome.HyperConnect.Services;

/// <summary>
/// 系统通知（Windows App SDK 的 AppNotificationManager）。
/// 对应逆向里主进程的 notification 包：传输到达、传输进度、设备上下线都落在这里。
/// </summary>
public sealed class NotificationService : IDisposable
{
    private readonly SettingsService _settings;
    private bool _registered;

    public NotificationService(SettingsService settings)
    {
        _settings = settings;
    }

    public bool IsAvailable { get; private set; }

    public string? LastError { get; private set; }

    /// <summary>注册通知：必须在应用启动早期调用一次。</summary>
    public void Initialize()
    {
        if (_registered)
        {
            return;
        }

        try
        {
            AppNotificationManager.Default.Register();
            _registered = true;
            IsAvailable = true;
            LastError = null;
        }
        catch (Exception ex)
        {
            // 未打包 / 系统不支持时降级为无通知（不影响主流程）
            IsAvailable = false;
            LastError = ex.Message;
        }
    }

    /// <summary>传输到达通知（带设备名）。</summary>
    public void ShowTransferArrived(string deviceName, int fileCount)
    {
        if (!_settings.NotifyOnTransfer)
        {
            return;
        }

        Show(
            "收到新文件",
            $"{deviceName} 想向你发送 {fileCount} 个文件，请在「文件互传」页确认。",
            "transfer-arrived");
    }

    /// <summary>传输完成通知。</summary>
    public void ShowTransferCompleted(string deviceName, string? fileName, long totalBytes)
    {
        if (!_settings.NotifyOnTransfer)
        {
            return;
        }

        var body = string.IsNullOrEmpty(fileName)
            ? $"{deviceName} 的文件传输已完成（{MiHome.Interconnect.Client.TransferSize.Format(totalBytes)}）。"
            : $"{fileName} 已从 {deviceName} 接收完成（{MiHome.Interconnect.Client.TransferSize.Format(totalBytes)}）。";

        Show("传输完成", body, "transfer-completed");
    }

    /// <summary>设备上线/下线通知。</summary>
    public void ShowDeviceChanged(string deviceName, bool online)
    {
        if (!_settings.NotifyOnDeviceChange)
        {
            return;
        }

        Show(
            online ? "设备已连接" : "设备已断开",
            online ? $"{deviceName} 已上线，可以开始互联。" : $"{deviceName} 已离线。",
            "device-changed");
    }

    public void Show(string title, string body, string tag)
    {
        if (!IsAvailable)
        {
            return;
        }

        try
        {
            var notification = new AppNotificationBuilder()
                .AddText(title)
                .AddText(body)
                .BuildNotification();

            notification.Tag = tag;
            notification.Group = "hyperconnect";
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }

    /// <summary>
    /// 原生宿主推送 <c>interconnect.notify.show</c> 时在 Windows 上展示手机通知。
    /// <para>
    /// 事件载荷未在逆向中给出完整 IDL，这里按常见字段做宽松读取（title/body/content/text/message），
    /// 读不到就回退成原始 JSON，保证不会因为字段差异把通知吞掉。
    /// </para>
    /// </summary>
    public void HandleInterconnectEvent(string topic, JsonNode? payload)
    {
        if (topic != InterconnectEvents.NotifyShow || !_settings.NotifyOnPhoneNotification)
        {
            return;
        }

        var title = ReadFirst(payload, "title", "appName", "subtitle");
        var body = ReadFirst(payload, "body", "content", "text", "message");
        if (string.IsNullOrWhiteSpace(body) && payload is not null)
        {
            body = payload.ToJsonString();
        }

        Show(
            string.IsNullOrWhiteSpace(title) ? "手机通知" : title,
            body ?? string.Empty,
            "phone-notification");
    }

    private static string? ReadFirst(JsonNode? payload, params string[] names)
    {
        if (payload is not JsonObject obj)
        {
            return null;
        }

        foreach (var name in names)
        {
            if (obj[name] is JsonValue value && value.GetValueKind() == System.Text.Json.JsonValueKind.String)
            {
                var text = value.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
        }

        return null;
    }

    public void Dispose()
    {
        if (!_registered)
        {
            return;
        }

        try
        {
            AppNotificationManager.Default.Unregister();
        }
        catch (Exception)
        {
            // 注销失败忽略
        }

        _registered = false;
    }
}
