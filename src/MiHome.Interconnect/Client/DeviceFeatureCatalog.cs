using MiHome.Interconnect.Protocol;

namespace MiHome.Interconnect.Client;

/// <summary>一个功能项对当前设备的可用性。</summary>
public enum DeviceFeatureStatus
{
    /// <summary>设备能力位为 true，可以直接用。</summary>
    Available,

    /// <summary>设备能力位为 false：对方没开放（未登录 / 未开启对应开关 / 机型不支持）。</summary>
    PeerDisabled,

    /// <summary>HC 2.0.3.566 原生宿主没有对应方法：与设备无关，现版本就是做不到。</summary>
    HostUnimplemented,
}

/// <summary>功能项（展示用）：名称、说明、图标与三态可用性。</summary>
public sealed record DeviceFeature(
    string Key,
    string Name,
    string Description,
    string Glyph,
    DeviceFeatureStatus Status)
{
    public bool IsAvailable => Status == DeviceFeatureStatus.Available;

    /// <summary>非"可用"（对方未开放 / 原生未实现），界面据此灰显。</summary>
    public bool IsUnavailable => !IsAvailable;

    public bool IsPeerDisabled => Status == DeviceFeatureStatus.PeerDisabled;

    public bool IsHostUnimplemented => Status == DeviceFeatureStatus.HostUnimplemented;

    public string StatusText => Status switch
    {
        DeviceFeatureStatus.Available => "可用",
        DeviceFeatureStatus.PeerDisabled => "对方未开放",
        _ => "原生未实现",
    };
}

/// <summary>
/// 把设备上报的能力位翻译成"功能项清单"。
/// <para>
/// 存在的意义：能力位为 false 时界面过去直接隐藏入口，用户只会看到"功能没了"，
/// 分不清是对方没开、还是宿主根本没实现。这里三态分开，且**不改写**宿主事实。
/// </para>
/// </summary>
public static class DeviceFeatureCatalog
{
    // Segoe Fluent Icons
    private const string SendGlyph = "\uE724";
    private const string ScreenGlyph = "\uE7F4";
    private const string RecentGlyph = "\uE81C";
    private const string ClipboardGlyph = "\uE8C8";
    private const string MirrorGlyph = "\uE7B3";
    private const string KeyboardGlyph = "\uE765";
    private const string RingGlyph = "\uE7ED";
    private const string HotspotGlyph = "\uE701";
    private const string NetworkGlyph = "\uE774";
    private const string CameraGlyph = "\uE722";
    private const string PadGlyph = "\uE7F8";

    private enum DeviceKind
    {
        Unknown,
        Phone,
        Pad,
        Tv,
        Car,
        Earphone,
        Camera,
    }

    private static readonly DeviceKind[] AllKinds =
    [
        DeviceKind.Phone,
        DeviceKind.Pad,
        DeviceKind.Tv,
        DeviceKind.Car,
        DeviceKind.Earphone,
        DeviceKind.Camera,
    ];

    private static readonly DeviceKind[] PhoneOrPad = [DeviceKind.Phone, DeviceKind.Pad];

    private static readonly DeviceKind[] PadOnly = [DeviceKind.Pad];

    private static DeviceKind Classify(string type) => type.ToLowerInvariant() switch
    {
        "phone" => DeviceKind.Phone,
        "pad" or "tablet" => DeviceKind.Pad,
        "tv" => DeviceKind.Tv,
        "car" => DeviceKind.Car,
        "earphone" or "earbuds" => DeviceKind.Earphone,
        "camera" => DeviceKind.Camera,
        _ => DeviceKind.Unknown,
    };

    /// <summary>
    /// 按固定顺序给出当前设备的功能项（含未实现项，便于如实展示）。
    /// 设备类型决定哪些功能项适用：平板扩展只给平板，投屏/最近应用/相机只给手机与平板，
    /// 互传/剪贴板/热点/网络协同对所有类型适用；类型未知时保持全量展示。
    /// </summary>
    /// <param name="device">设备快照。</param>
    /// <param name="hostImplemented">
    /// 宿主方法面判定（<see cref="InterconnectClient.IsHostImplemented"/>）；为 <c>null</c> 时按老行为
    /// 假定互传 / 妙享桌面 / 最近应用 / 剪贴板都实现了。
    /// </param>
    public static IReadOnlyList<DeviceFeature> Describe(
        InterconnectDevice? device,
        Func<string, bool>? hostImplemented = null)
    {
        if (device is null)
        {
            return [];
        }

        bool Host(string method) => hostImplemented?.Invoke(method) ?? true;

        var capabilities = device.Capabilities;
        var kind = Classify(device.Type);

        var entries = new (DeviceFeature Feature, DeviceKind[] Kinds)[]
        {
            (Build("fileTransfer", "小米互传", "发送 / 接收文件", SendGlyph, capabilities.FileTransfer,
                hostImplemented: Host(InterconnectMethods.SendFileTransfer)), AllKinds),
            (Build("sharedDesktop", "妙享桌面", "在电脑上操作手机", ScreenGlyph, capabilities.SharedDesktop,
                hostImplemented: Host(InterconnectMethods.OpenSharedDesktop)), PhoneOrPad),
            (Build("recentApps", "最近应用", "在电脑上打开手机应用", RecentGlyph, capabilities.RecentApps,
                hostImplemented: Host(InterconnectMethods.GetRecentApps)
                    && Host(InterconnectMethods.OpenRecentApp)), PhoneOrPad),
            (Build("clipboard", "跨设备剪贴板", "复制粘贴跨设备", ClipboardGlyph, capabilities.Clipboard,
                hostImplemented: Host(InterconnectMethods.SetFeatureSetting)), AllKinds),
            // 屏幕镜像 / 键鼠共享在两条后端上都没有独立 RPC（AGENTS 已整项移出）。
            (Build("screenMirroring", "屏幕镜像", "仅镜像画面", MirrorGlyph, capabilities.ScreenMirroring,
                hostImplemented: false), PhoneOrPad),
            (Build("keyboardMouseShare", "键鼠共享", "一套键鼠控制两台设备", KeyboardGlyph, capabilities.KeyboardMouseShare, hostImplemented: false), PhoneOrPad),
            (Build("ring", "响铃查找", "让手机响铃定位", RingGlyph, capabilities.Ring,
                hostImplemented: Host(InterconnectMethods.RingDevice)), PhoneOrPad),
            (Build("hotspot", "热点直连", "无网络时点对点传输", HotspotGlyph, capabilities.Hotspot, hostImplemented: false), AllKinds),
            (Build("networkCollaboration", "网络协同", "共享两端网络", NetworkGlyph, capabilities.NetworkCollaboration, hostImplemented: false), AllKinds),
            (Build("distributedCamera", "分布式相机", "把手机相机当摄像头", CameraGlyph, capabilities.DistributedCamera, hostImplemented: false), PhoneOrPad),
            (Build("padExtension", "平板扩展", "把平板当副屏", PadGlyph, capabilities.PadExtension, hostImplemented: false), PadOnly),
        };

        return entries
            .Where(entry => kind is DeviceKind.Unknown || entry.Kinds.Contains(kind))
            .Select(entry => entry.Feature)
            .ToArray();
    }

    /// <summary>一行摘要：「对方开放 1 项」/「宿主实现了 5 项」这类。</summary>
    public static string Summarize(IReadOnlyList<DeviceFeature> features)
    {
        if (features.Count == 0)
        {
            return "未选择设备";
        }

        var available = features.Count(f => f.IsAvailable);
        return available == 0
            ? "对方未开放任何功能项"
            : $"对方开放了 {available} 项";
    }

    private static DeviceFeature Build(
        string key,
        string name,
        string description,
        string glyph,
        bool peerEnabled,
        bool hostImplemented)
    {
        // 宿主没实现的方法优先说明——否则"对方没开"会把现版本的缺口掩盖掉。
        var status = !hostImplemented
            ? DeviceFeatureStatus.HostUnimplemented
            : peerEnabled
                ? DeviceFeatureStatus.Available
                : DeviceFeatureStatus.PeerDisabled;

        return new DeviceFeature(key, name, description, glyph, status);
    }
}
