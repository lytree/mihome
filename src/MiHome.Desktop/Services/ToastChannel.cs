using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace MiHome.Desktop.Services;

/// <summary>
/// 系统 Toast 的唯一 WinRT 触点。
/// </summary>
/// <remarks>
/// <para>
/// 把 <c>Windows.UI.Notifications</c> / <c>Windows.Data.Xml.Dom</c> 的全部引用隔离在这个类里：
/// <see cref="NotificationService"/> 自身不再出现任何 Windows.* 类型，启动路径
/// （托盘创建、主窗口、页面导航）也就不会把 <c>Microsoft.Windows.SDK.NET.dll</c>（约 25 MB）
/// 加载进进程——只有真的要弹 Toast（或设置页读通知状态）时才第一次进入本类，届时按需加载。
/// </para>
/// <para>注意：本类的方法体内不要泄漏 Windows.* 类型到返回值 / 参数上。</para>
/// </remarks>
internal static class ToastChannel
{
    /// <summary>读取系统通知设置；失败时返回错误文案。</summary>
    public static (bool Enabled, string? Error) ReadSetting()
    {
        try
        {
            var setting = CreateNotifier().Setting;
            var enabled = setting == NotificationSetting.Enabled;
            return (enabled, enabled ? null : DescribeSetting(setting));
        }
        catch (Exception ex)
        {
            return (false, $"读取应用通知设置失败：{ex.Message}");
        }
    }

    /// <summary>尝试弹一条系统 Toast；失败时返回错误文案（成功返回 null）。</summary>
    public static string? TryShow(string title, string body, string tag, string group)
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
            return null;
        }
        catch (Exception ex)
        {
            return $"显示通知失败：{ex.Message}（0x{ex.HResult:X8}）";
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
}
