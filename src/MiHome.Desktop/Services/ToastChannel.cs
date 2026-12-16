using System.Runtime.InteropServices;
using System.Text;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.WinRT;

// WinRT 接口 vtable 槽位签名（nint / int，指针大小对齐 ABI）
using unsafe StringMethod = delegate* unmanaged[Stdcall]<nint, nint, int>;
using unsafe CreateObjectMethod = delegate* unmanaged[Stdcall]<nint, nint, nint*, int>;
using unsafe ShowMethod = delegate* unmanaged[Stdcall]<nint, nint, int>;
using unsafe SettingMethod = delegate* unmanaged[Stdcall]<nint, int*, int>;

namespace MiHome.Desktop.Services;

/// <summary>
/// 系统 Toast 的唯一 WinRT 触点（纯 COM，无 SDK 投影）。
/// </summary>
/// <remarks>
/// <para>
/// 不引用 <c>Windows.UI.Notifications</c> 投影：Win32 侧入口（RoInitialize / RoGetActivationFactory /
/// WindowsCreateString 等）由 CsWin32 生成（见 NativeMethods.txt），WinRT 对象
/// （XmlDocument / ToastNotification / ToastNotificationManager）用
/// <c>RoGetActivationFactory</c> / <c>RoActivateInstance</c> 拿原始 IUnknown 后直接按 vtable 槽位调用。
/// 因此 <c>Microsoft.Windows.SDK.NET.dll</c> / <c>WinRT.Runtime.dll</c> 完全不进产物、不进进程。
/// </para>
/// <para>
/// WinRT 接口的 vtable：槽位 0-2 是 IUnknown（QueryInterface / AddRef / Release），3-5 是
/// IInspectable（GetIids / GetRuntimeClassName / GetTrustLevel），接口自己的方法从槽位 6 开始，
/// 顺序与 WinRT 元数据成员顺序一致（本文件各 Slot 常量按 Microsoft.Windows.SDK.NET 元数据核对过）。
/// </para>
/// <para>注意：本类的方法体不得泄漏 Windows.* 投影类型到返回值 / 参数上。</para>
/// </remarks>
internal static unsafe class ToastChannel
{
    // ---------------------------------------------------------------- WinRT 接口 IID 与槽位

    private static readonly Guid IID_IXmlDocumentIO = new("6CD0E74E-EE65-4489-9EBF-CA43E87BA637");
    private static readonly Guid IID_IToastNotificationManagerStatics = new("50AC103F-D235-4598-BBEF-98FE4D1A3AD4");
    private static readonly Guid IID_IToastNotificationFactory = new("04124B20-82C6-4229-B109-FD9ED4662B53");
    private static readonly Guid IID_IToastNotification2 = new("9DFB9FD1-143A-490E-90BF-B9FBA7132DE7");

    // IXmlDocumentIO::LoadXml(HSTRING)
    private const int SlotXmlDocumentIO_LoadXml = 6;
    // IToastNotificationFactory::CreateToastNotification(IXmlDocument*, IToastNotification**)
    private const int SlotToastNotificationFactory_Create = 6;
    // IToastNotification2（WinRT 元数据顺序：put_Tag, get_Tag, put_Group, get_Group, …）
    private const int SlotToastNotification2_PutTag = 6;
    private const int SlotToastNotification2_PutGroup = 8;
    // IToastNotificationManagerStatics::CreateToastNotifier(HSTRING, IToastNotifier**)
    private const int SlotToastNotificationManagerStatics_CreateNotifier = 7;
    // IToastNotifier：Show 在 6，get_Setting 在 8（7 是 Hide）
    private const int SlotToastNotifier_Show = 6;
    private const int SlotToastNotifier_GetSetting = 8;

    // NotificationSetting.Enabled == 0（WinRT 枚举）
    private const int NotificationSettingEnabled = 0;

    // ---------------------------------------------------------------- 公开入口（由 NotificationService 调用）

    /// <summary>读取系统通知设置；失败时返回错误文案。</summary>
    public static (bool Enabled, string? Error) ReadSetting()
    {
        try
        {
            PInvoke.RoInitialize(RO_INIT_TYPE.RO_INIT_SINGLETHREADED);
            if (!TryCreateToastNotifier(ToastRegistration.AppUserModelId, out var notifier))
            {
                return (false, "无法创建通知通道（ToastNotifier 创建失败）");
            }

            try
            {
                var getSetting = (SettingMethod)GetSlot(notifier, SlotToastNotifier_GetSetting);
                int setting = default;
                var hr = getSetting(notifier, &setting);
                if (hr < 0)
                {
                    return (false, $"读取应用通知设置失败（0x{hr:X8}）");
                }

                return setting == NotificationSettingEnabled
                    ? (true, null)
                    : (false, DescribeSetting(setting));
            }
            finally
            {
                Marshal.Release(notifier);
            }
        }
        catch (Exception ex)
        {
            return (false, $"读取应用通知设置失败：{ex.Message}");
        }
    }

    /// <summary>尝试弹一条系统 Toast；失败时返回错误文案（成功返回 null）。</summary>
    public static string? TryShow(string title, string body, string tag, string group)
    {
        nint xmlDocument = 0, xmlDocumentIo = 0, notificationFactory = 0, toast = 0, toast2 = 0, managerFactory = 0, notifier = 0;
        HSTRING xml = default, tagH = default, groupH = default, aumidH = default;
        try
        {
            PInvoke.RoInitialize(RO_INIT_TYPE.RO_INIT_SINGLETHREADED);

            // 1) XmlDocument + LoadXml（Toast 模板：ToastText02，标题 + 正文）
            if (!TryActivate("Windows.Data.Xml.Dom.XmlDocument", out xmlDocument))
            {
                return "创建 Toast 文档失败（XmlDocument 激活失败）";
            }

            xmlDocumentIo = QueryInterface(xmlDocument, IID_IXmlDocumentIO);
            if (xmlDocumentIo == 0)
            {
                return "创建 Toast 文档失败（IXmlDocumentIO 查询失败）";
            }

            xml = CreateHString(BuildToastXml(title, body));
            var loadXml = (StringMethod)GetSlot(xmlDocumentIo, SlotXmlDocumentIO_LoadXml);
            if (loadXml(xmlDocumentIo, (nint)xml.Value) < 0)
            {
                return "创建 Toast 文档失败（LoadXml 失败）";
            }

            // 2) ToastNotification.CreateToastNotification(xml)
            if (!TryGetActivationFactory("Windows.UI.Notifications.ToastNotification", IID_IToastNotificationFactory, out notificationFactory))
            {
                return "显示通知失败（ToastNotificationFactory 激活失败）";
            }

            var createNotification = (CreateObjectMethod)GetSlot(notificationFactory, SlotToastNotificationFactory_Create);
            if (createNotification(notificationFactory, xmlDocumentIo, &toast) < 0 || toast == 0)
            {
                return "显示通知失败（ToastNotification 创建失败）";
            }

            // 3) put_Tag / put_Group（Tag 上限 16 个字符）
            toast2 = QueryInterface(toast, IID_IToastNotification2);
            if (toast2 != 0)
            {
                tagH = CreateHString(tag.Length > 16 ? tag[..16] : tag);
                groupH = CreateHString(group);
                var putTag = (StringMethod)GetSlot(toast2, SlotToastNotification2_PutTag);
                var putGroup = (StringMethod)GetSlot(toast2, SlotToastNotification2_PutGroup);
                putTag(toast2, (nint)tagH.Value);
                putGroup(toast2, (nint)groupH.Value);
            }

            // 4) ToastNotificationManager.CreateToastNotifier(aumid).Show(toast)
            if (!TryGetActivationFactory("Windows.UI.Notifications.ToastNotificationManager", IID_IToastNotificationManagerStatics, out managerFactory))
            {
                return "显示通知失败（ToastNotificationManager 激活失败）";
            }

            var createNotifier = (CreateObjectMethod)GetSlot(managerFactory, SlotToastNotificationManagerStatics_CreateNotifier);
            aumidH = CreateHString(ToastRegistration.AppUserModelId);
            if (createNotifier(managerFactory, (nint)aumidH.Value, &notifier) < 0 || notifier == 0)
            {
                return "显示通知失败（ToastNotifier 创建失败）";
            }

            var show = (ShowMethod)GetSlot(notifier, SlotToastNotifier_Show);
            if (show(notifier, toast) < 0)
            {
                return "显示通知失败（Show 返回失败）";
            }

            return null;
        }
        catch (Exception ex)
        {
            return $"显示通知失败：{ex.Message}（0x{ex.HResult:X8}）";
        }
        finally
        {
            ReleaseIf(ref notifier);
            ReleaseIf(ref managerFactory);
            ReleaseIf(ref toast2);
            ReleaseIf(ref toast);
            ReleaseIf(ref notificationFactory);
            ReleaseIf(ref xmlDocumentIo);
            ReleaseIf(ref xmlDocument);
            DeleteHString(ref aumidH);
            DeleteHString(ref groupH);
            DeleteHString(ref tagH);
            DeleteHString(ref xml);
        }
    }

    // ---------------------------------------------------------------- vtable 槽位签名见文件头 using 别名

    /// <summary>取 vtable 第 slot 个槽位的函数指针（调用点显式转成对应签名）。</summary>
    private static void* GetSlot(nint obj, int slot)
        => *(void**)(*(nint*)obj + slot * sizeof(nint));

    // ---------------------------------------------------------------- COM 生命周期（Marshal 承担 QI / Release）

    private static nint QueryInterface(nint unk, Guid iid)
    {
        if (unk == 0)
        {
            return 0;
        }

        var result = Marshal.QueryInterface(unk, in iid, out var ppv);
        return result < 0 ? 0 : ppv;
    }

    private static void ReleaseIf(ref nint unk)
    {
        if (unk != 0)
        {
            Marshal.Release(unk);
            unk = 0;
        }
    }

    private static void DeleteHString(ref HSTRING hstring)
    {
        if (hstring.Value is not null)
        {
            PInvoke.WindowsDeleteString(hstring);
            hstring = default;
        }
    }

    private static bool TryActivate(string activatableClassId, out nint instance)
    {
        instance = 0;
        HSTRING hstring = default;
        try
        {
            fixed (char* p = activatableClassId)
            {
                if (PInvoke.WindowsCreateString(p, (uint)activatableClassId.Length, &hstring).Failed)
                {
                    return false;
                }
            }

            IInspectable* inspectable;
            if (PInvoke.RoActivateInstance(hstring, &inspectable).Failed)
            {
                return false;
            }

            instance = (nint)inspectable;
            return instance != 0;
        }
        finally
        {
            DeleteHString(ref hstring);
        }
    }

    private static bool TryGetActivationFactory(string activatableClassId, Guid iid, out nint factory)
    {
        factory = 0;
        HSTRING hstring = default;
        try
        {
            fixed (char* p = activatableClassId)
            {
                if (PInvoke.WindowsCreateString(p, (uint)activatableClassId.Length, &hstring).Failed)
                {
                    return false;
                }
            }

            var localIid = iid;
            void* rawFactory;
            if (PInvoke.RoGetActivationFactory(hstring, &localIid, &rawFactory).Failed)
            {
                return false;
            }

            factory = (nint)rawFactory;
            return factory != 0;
        }
        finally
        {
            DeleteHString(ref hstring);
        }
    }

    private static bool TryCreateToastNotifier(string aumid, out nint notifier)
    {
        notifier = 0;
        if (!TryGetActivationFactory("Windows.UI.Notifications.ToastNotificationManager", IID_IToastNotificationManagerStatics, out var factory))
        {
            return false;
        }

        try
        {
            HSTRING hstring = CreateHString(aumid);
            try
            {
                nint local = 0;
                var createNotifier = (CreateObjectMethod)GetSlot(factory, SlotToastNotificationManagerStatics_CreateNotifier);
                var ok = createNotifier(factory, (nint)hstring.Value, &local) >= 0 && local != 0;
                notifier = local;
                return ok;
            }
            finally
            {
                DeleteHString(ref hstring);
            }
        }
        finally
        {
            ReleaseIf(ref factory);
        }
    }

    // ---------------------------------------------------------------- HString / XML

    private static HSTRING CreateHString(string value)
    {
        HSTRING hstring = default;
        fixed (char* p = value)
        {
            PInvoke.WindowsCreateString(p, (uint)value.Length, &hstring).ThrowOnFailure();
        }

        return hstring;
    }

    /// <summary>与投影版 <c>GetTemplateContent(ToastText02) + 两个 text 节点</c> 等价的 XML。</summary>
    private static string BuildToastXml(string title, string body)
    {
        var sb = new StringBuilder(256);
        sb.Append("<toast><visual><binding template=\"ToastText02\">");
        sb.Append("<text id=\"1\">").Append(EscapeXml(title)).Append("</text>");
        sb.Append("<text id=\"2\">").Append(EscapeXml(body)).Append("</text>");
        sb.Append("</binding></visual></toast>");
        return sb.ToString();
    }

    private static string EscapeXml(string value)
        => value.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("'", "&apos;", StringComparison.Ordinal);

    private static string DescribeSetting(int setting) => setting switch
    {
        1 => "系统「设置 › 通知」里关闭了本应用的通知",
        2 => "系统通知总开关已关闭（设置 › 系统 › 通知）",
        3 => "通知被组策略禁用",
        4 => "应用清单（manifest）禁用了通知",
        _ => $"系统通知不可用（{setting}）",
    };
}
