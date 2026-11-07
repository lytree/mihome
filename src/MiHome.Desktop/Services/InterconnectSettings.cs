namespace MiHome.Desktop.Services;

/// <summary>
/// 设备互联相关的本地设置（原 MiHome.HyperConnect 的 <c>SettingsData</c>）。
/// </summary>
/// <remarks>
/// 两个应用合并后只保留一个设置文件，本类作为 <see cref="AppSettings.Interconnect"/> 嵌套节落盘；
/// 属性名与原 HyperConnect 设置一致，避免互联侧消费方改写。主题不在这里 —— 两条产品线共用
/// <see cref="AppSettings.Theme"/>。
/// </remarks>
public sealed class InterconnectSettings
{
    /// <summary>收到文件时弹系统通知。</summary>
    public bool NotifyOnTransfer { get; set; } = true;

    /// <summary>设备上线 / 下线时弹系统通知。</summary>
    public bool NotifyOnDeviceChange { get; set; } = true;

    /// <summary>原生宿主可执行文件路径（留空则使用默认探测结果）。</summary>
    public string? NativeHostPath { get; set; }

    /// <summary>上次选中的互联设备 id（启动时自动选中）。</summary>
    public string? RememberedDeviceId { get; set; }

    /// <summary>本机是否已记录隐私协议同意（纯本地状态，不上报任何使用数据）。</summary>
    public bool PrivacyConsentAccepted { get; set; }

    /// <summary>小米互传接收范围（<c>sameAccount</c> 仅同账号设备）。</summary>
    public string TransferReceiveScope { get; set; } = "sameAccount";

    /// <summary>接收文件的保存目录（留空时用 Downloads）。</summary>
    public string? TransferSaveDirectory { get; set; }

    /// <summary>MiDrop 本机 HTTPS 服务是否随程序启动（默认关闭，开启后监听 <see cref="MiDropServerPort"/>）。</summary>
    public bool MiDropServerEnabled { get; set; }

    /// <summary>MiDrop 本机 HTTPS 服务端口（官方客户端默认 10000）。</summary>
    public int MiDropServerPort { get; set; } = 10000;

    /// <summary>MiDrop 直连的对端地址（<c>host:port</c>）。</summary>
    public string MiDropPeerAddress { get; set; } = "127.0.0.1:10000";

    /// <summary>MiDrop 直连的对端 user 标识（接收任务 / 拉取剪贴板用）。</summary>
    public string MiDropUser { get; set; } = string.Empty;

    /// <summary>MiDrop 直连的对端 task 标识（接收任务用）。</summary>
    public string MiDropTaskId { get; set; } = string.Empty;

    /// <summary>妙享桌面：任务栏展示入口。</summary>
    public bool SharedDesktopTaskbarEntry { get; set; } = true;

    /// <summary>妙享桌面：自动隐藏标题栏和虚拟导航键。</summary>
    public bool SharedDesktopAutoHideTitleBar { get; set; } = true;

    /// <summary>妙享桌面：返回快捷键。</summary>
    public string SharedDesktopShortcutBack { get; set; } = "Alt+B";

    /// <summary>妙享桌面：回桌面快捷键。</summary>
    public string SharedDesktopShortcutDesktop { get; set; } = "Alt+H";

    /// <summary>妙享桌面：最近任务快捷键。</summary>
    public string SharedDesktopShortcutRecentTask { get; set; } = "Alt+R";

    /// <summary>屏幕镜像：控制栏在平板上的位置（0 隐藏 / 1 左侧 / 2 右侧）。</summary>
    public int MirrorControlBarPosition { get; set; } = 1;

    /// <summary>屏幕镜像：屏幕比例（0 与笔记本一致 / 1 填充平板）。</summary>
    public int MirrorAspectMode { get; set; }

    /// <summary>屏幕镜像：音频输出（0 平板 / 1 电脑）。</summary>
    public int MirrorAudioOutput { get; set; }

    /// <summary>跨设备剪贴板：上次原生回读确认的状态（JSON：enabled / deviceId / deviceName）。</summary>
    public string? ClipboardSyncStateJson { get; set; }

    /// <summary>跨设备剪贴板：同步开关的全局热键（本机 RegisterHotKey，至少包含一个修饰键）。</summary>
    public string ClipboardToggleShortcut { get; set; } = "Ctrl+Alt+V";
}
