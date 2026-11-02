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
    /// <summary>不连接原生宿主，直接使用内存 Mock（无设备时也能演示完整界面）。</summary>
    public bool UseMockService { get; set; }

    /// <summary>原生宿主不可用时是否自动回退到 Mock。</summary>
    public bool AllowMockFallback { get; set; } = true;

    /// <summary>收到文件时弹系统通知。</summary>
    public bool NotifyOnTransfer { get; set; } = true;

    /// <summary>设备上线 / 下线时弹系统通知。</summary>
    public bool NotifyOnDeviceChange { get; set; } = true;

    /// <summary>手机通知同步到电脑。</summary>
    public bool NotifyOnPhoneNotification { get; set; } = true;

    /// <summary>原生宿主可执行文件路径（留空则使用默认探测结果）。</summary>
    public string? NativeHostPath { get; set; }

    /// <summary>把原生投屏窗口嵌入本应用窗口；关闭时使用原生独立窗口。</summary>
    public bool EmbedMirrorWindow { get; set; } = true;

    /// <summary>上次选中的互联设备 id（启动时自动选中）。</summary>
    public string? RememberedDeviceId { get; set; }

    /// <summary>电脑管家互联后端直接使用 Mock（未安装电脑管家时也能操作界面）。</summary>
    public bool UseSmartShareMock { get; set; }

    /// <summary>电脑管家管道不可用时是否自动回退到 Mock。</summary>
    public bool AllowSmartShareMockFallback { get; set; } = true;

    /// <summary>优先局域网互联（同一网络内优先走局域网直连）。</summary>
    public bool PreferLanInterconnect { get; set; } = true;

    /// <summary>互联节能模式（未接电源时只发现同一 WLAN 下的设备）。</summary>
    public bool PowerSavingInterconnect { get; set; } = true;

    /// <summary>应用接续（两台设备间续接同一应用）。</summary>
    public bool AppContinuity { get; set; } = true;

    /// <summary>跨设备低电量通知。</summary>
    public bool LowBatteryNotify { get; set; } = true;

    /// <summary>自动连接汽车网络。</summary>
    public bool AutoConnectCar { get; set; }

    /// <summary>小米互传接收范围（<c>sameAccount</c> 仅同账号设备）。</summary>
    public string TransferReceiveScope { get; set; } = "sameAccount";

    /// <summary>接收文件的保存目录（留空时用 Downloads）。</summary>
    public string? TransferSaveDirectory { get; set; }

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

    /// <summary>屏幕扩展：控制栏在平板上的位置（0 隐藏 / 1 左侧 / 2 右侧）。</summary>
    public int ExtensionControlBarPosition { get; set; } = 1;

    /// <summary>屏幕扩展：音频输出（0 平板 / 1 电脑）。</summary>
    public int ExtensionAudioOutput { get; set; }

    /// <summary>键鼠共享：屏幕边缘快捷连接。</summary>
    public bool KeyboardEdgeQuickConnect { get; set; }

    /// <summary>键鼠共享：跨屏布局（0 左 / 1 右 / 2 上 / 3 下）。</summary>
    public int KeyboardPadLayout { get; set; } = 1;

    /// <summary>跨设备剪贴板：总开关。</summary>
    public bool ClipboardSyncEnabled { get; set; } = true;

    /// <summary>跨设备剪贴板：显示托盘图标。</summary>
    public bool ClipboardTrayIcon { get; set; } = true;

    /// <summary>跨设备剪贴板：打开剪贴板快捷键。</summary>
    public string ClipboardShortcut { get; set; } = "Alt+V";
}
