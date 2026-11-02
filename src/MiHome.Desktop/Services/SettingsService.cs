using System.IO;

namespace MiHome.Desktop.Services;

/// <summary>
/// 设备互联设置的门面：属性名沿用原 MiHome.HyperConnect 的 <c>SettingsService</c>，
/// 实际读写落在 <see cref="AppSettings.Interconnect"/>，随主设置文件一起落盘。
/// </summary>
/// <remarks>
/// 两个应用合并后设置只有一个文件（<c>%LOCALAPPDATA%\MiHome.NET\settings.json</c>），
/// 保留逐属性 API 是为了让互联侧的会话、通知与 ViewModel 不必改写；
/// 每次写入立即落盘，与合并前 HyperConnect 的自动保存语义一致。
/// </remarks>
public sealed class SettingsService
{
    private readonly AppSettings _app;

    /// <summary>绑定到应用级设置对象（由 <c>App.OnLaunched</c> 注入）。</summary>
    public SettingsService(AppSettings app) => _app = app;

    private InterconnectSettings Data => _app.Interconnect;

    /// <summary>互联设备历史文件路径（跟随统一数据目录）。</summary>
    public string DeviceHistoryPath => Path.Combine(SettingsStore.DataDirectory, "device-history.json");

    /// <summary>不连接原生宿主，直接使用内存 Mock。</summary>
    public bool UseMockService
    {
        get => Data.UseMockService;
        set => Update(d => d.UseMockService = value);
    }

    /// <summary>原生宿主不可用时是否自动回退到 Mock。</summary>
    public bool AllowMockFallback
    {
        get => Data.AllowMockFallback;
        set => Update(d => d.AllowMockFallback = value);
    }

    /// <summary>界面主题：与设备控制侧共用 <see cref="AppSettings.Theme"/>。</summary>
    public string ThemeMode
    {
        get => _app.Theme is "light" or "dark" ? _app.Theme : "system";
        set
        {
            _app.Theme = value is "light" or "dark" ? value : "system";
            SettingsStore.Save(_app);
        }
    }

    /// <summary>收到文件时弹系统通知。</summary>
    public bool NotifyOnTransfer
    {
        get => Data.NotifyOnTransfer;
        set => Update(d => d.NotifyOnTransfer = value);
    }

    /// <summary>设备上线 / 下线时弹系统通知。</summary>
    public bool NotifyOnDeviceChange
    {
        get => Data.NotifyOnDeviceChange;
        set => Update(d => d.NotifyOnDeviceChange = value);
    }

    /// <summary>手机通知同步到电脑。</summary>
    public bool NotifyOnPhoneNotification
    {
        get => Data.NotifyOnPhoneNotification;
        set => Update(d => d.NotifyOnPhoneNotification = value);
    }

    /// <summary>原生宿主可执行文件路径（留空则使用默认探测结果）。</summary>
    public string? NativeHostPath
    {
        get => Data.NativeHostPath;
        set => Update(d => d.NativeHostPath = value);
    }

    /// <summary>把原生投屏窗口嵌入到本应用窗口。</summary>
    public bool EmbedMirrorWindow
    {
        get => Data.EmbedMirrorWindow;
        set => Update(d => d.EmbedMirrorWindow = value);
    }

    /// <summary>上次选中的设备 id（启动时自动选中）。</summary>
    public string? RememberedDeviceId
    {
        get => Data.RememberedDeviceId;
        set => Update(d => d.RememberedDeviceId = value);
    }

    /// <summary>电脑管家互联后端直接使用 Mock。</summary>
    public bool UseSmartShareMock
    {
        get => Data.UseSmartShareMock;
        set => Update(d => d.UseSmartShareMock = value);
    }

    /// <summary>电脑管家管道不可用时是否自动回退到 Mock。</summary>
    public bool AllowSmartShareMockFallback
    {
        get => Data.AllowSmartShareMockFallback;
        set => Update(d => d.AllowSmartShareMockFallback = value);
    }

    /// <summary>设备互联页：优先局域网互联。</summary>
    public bool PreferLanInterconnect
    {
        get => Data.PreferLanInterconnect;
        set => Update(d => d.PreferLanInterconnect = value);
    }

    /// <summary>设备互联页：互联节能模式。</summary>
    public bool PowerSavingInterconnect
    {
        get => Data.PowerSavingInterconnect;
        set => Update(d => d.PowerSavingInterconnect = value);
    }

    /// <summary>设备互联页：应用接续。</summary>
    public bool AppContinuity
    {
        get => Data.AppContinuity;
        set => Update(d => d.AppContinuity = value);
    }

    /// <summary>设备互联页：跨设备低电量通知。</summary>
    public bool LowBatteryNotify
    {
        get => Data.LowBatteryNotify;
        set => Update(d => d.LowBatteryNotify = value);
    }

    /// <summary>设备互联页：自动连接汽车网络。</summary>
    public bool AutoConnectCar
    {
        get => Data.AutoConnectCar;
        set => Update(d => d.AutoConnectCar = value);
    }

    /// <summary>小米互传页：接收范围（<c>sameAccount</c> 仅同账号设备）。</summary>
    public string TransferReceiveScope
    {
        get => Data.TransferReceiveScope;
        set => Update(d => d.TransferReceiveScope = value);
    }

    /// <summary>小米互传页：接收文件的保存目录（留空时用 Downloads）。</summary>
    public string? TransferSaveDirectory
    {
        get => Data.TransferSaveDirectory;
        set => Update(d => d.TransferSaveDirectory = value);
    }

    /// <summary>妙享桌面页：任务栏展示妙享桌面入口。</summary>
    public bool SharedDesktopTaskbarEntry
    {
        get => Data.SharedDesktopTaskbarEntry;
        set => Update(d => d.SharedDesktopTaskbarEntry = value);
    }

    /// <summary>妙享桌面页：自动隐藏标题栏和虚拟导航键。</summary>
    public bool SharedDesktopAutoHideTitleBar
    {
        get => Data.SharedDesktopAutoHideTitleBar;
        set => Update(d => d.SharedDesktopAutoHideTitleBar = value);
    }

    /// <summary>妙享桌面页：返回快捷键。</summary>
    public string SharedDesktopShortcutBack
    {
        get => Data.SharedDesktopShortcutBack;
        set => Update(d => d.SharedDesktopShortcutBack = value);
    }

    /// <summary>妙享桌面页：回桌面快捷键。</summary>
    public string SharedDesktopShortcutDesktop
    {
        get => Data.SharedDesktopShortcutDesktop;
        set => Update(d => d.SharedDesktopShortcutDesktop = value);
    }

    /// <summary>妙享桌面页：最近任务快捷键。</summary>
    public string SharedDesktopShortcutRecentTask
    {
        get => Data.SharedDesktopShortcutRecentTask;
        set => Update(d => d.SharedDesktopShortcutRecentTask = value);
    }

    /// <summary>屏幕镜像页：控制栏位置（0 隐藏 / 1 左侧 / 2 右侧）。</summary>
    public int MirrorControlBarPosition
    {
        get => Data.MirrorControlBarPosition;
        set => Update(d => d.MirrorControlBarPosition = value);
    }

    /// <summary>屏幕镜像页：屏幕比例（0 与笔记本一致 / 1 填充平板）。</summary>
    public int MirrorAspectMode
    {
        get => Data.MirrorAspectMode;
        set => Update(d => d.MirrorAspectMode = value);
    }

    /// <summary>屏幕镜像页：音频输出（0 平板 / 1 电脑）。</summary>
    public int MirrorAudioOutput
    {
        get => Data.MirrorAudioOutput;
        set => Update(d => d.MirrorAudioOutput = value);
    }

    /// <summary>屏幕扩展页：控制栏位置（0 隐藏 / 1 左侧 / 2 右侧）。</summary>
    public int ExtensionControlBarPosition
    {
        get => Data.ExtensionControlBarPosition;
        set => Update(d => d.ExtensionControlBarPosition = value);
    }

    /// <summary>屏幕扩展页：音频输出（0 平板 / 1 电脑）。</summary>
    public int ExtensionAudioOutput
    {
        get => Data.ExtensionAudioOutput;
        set => Update(d => d.ExtensionAudioOutput = value);
    }

    /// <summary>键鼠共享页：屏幕边缘快捷连接。</summary>
    public bool KeyboardEdgeQuickConnect
    {
        get => Data.KeyboardEdgeQuickConnect;
        set => Update(d => d.KeyboardEdgeQuickConnect = value);
    }

    /// <summary>键鼠共享页：跨屏布局（0 左 / 1 右 / 2 上 / 3 下）。</summary>
    public int KeyboardPadLayout
    {
        get => Data.KeyboardPadLayout;
        set => Update(d => d.KeyboardPadLayout = value);
    }

    /// <summary>跨设备剪贴板页：总开关。</summary>
    public bool ClipboardSyncEnabled
    {
        get => Data.ClipboardSyncEnabled;
        set => Update(d => d.ClipboardSyncEnabled = value);
    }

    /// <summary>跨设备剪贴板页：显示托盘图标。</summary>
    public bool ClipboardTrayIcon
    {
        get => Data.ClipboardTrayIcon;
        set => Update(d => d.ClipboardTrayIcon = value);
    }

    /// <summary>跨设备剪贴板页：打开剪贴板快捷键。</summary>
    public string ClipboardShortcut
    {
        get => Data.ClipboardShortcut;
        set => Update(d => d.ClipboardShortcut = value);
    }

    /// <summary>互传页展示用的默认保存目录（用户未指定时取 Downloads）。</summary>
    public string EffectiveTransferSaveDirectory
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Data.TransferSaveDirectory))
            {
                return Data.TransferSaveDirectory!;
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads");
        }
    }

    private void Update(Action<InterconnectSettings> mutate)
    {
        mutate(Data);
        SettingsStore.Save(_app);
    }
}
