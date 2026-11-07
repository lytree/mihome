using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace MiHome.Desktop.Services;

/// <summary>
/// 系统通知（Windows App SDK 的 AppNotificationManager）。
/// 对应逆向里主进程的 notification 包：传输到达、传输完成、设备上下线都落在这里。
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
            $"{deviceName} 想向你发送 {fileCount} 个文件，请在弹窗里接受，或到「概览 › 小米互传」确认。",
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
            ? $"{deviceName} 的文件传输已完成（{FormatSize(totalBytes)}）。"
            : $"{fileName} 已从 {deviceName} 接收完成（{FormatSize(totalBytes)}）。";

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
            notification.Group = "interconnect";
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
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
