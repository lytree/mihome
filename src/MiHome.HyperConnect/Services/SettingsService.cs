using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiHome.HyperConnect.Services;

/// <summary>本地设置（%LOCALAPPDATA%\MiHome.HyperConnect\settings.json）。</summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _filePath;
    private SettingsData _data;

    public SettingsService(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MiHome.HyperConnect",
            "settings.json");

        _data = Load();
    }

    public string FilePath => _filePath;

    /// <summary>不连接原生宿主，直接使用内存 Mock（无设备时也能演示完整界面）。</summary>
    public bool UseMockService
    {
        get => _data.UseMockService;
        set => Update(d => d.UseMockService = value);
    }

    /// <summary>原生宿主不可用时是否自动回退到 Mock。</summary>
    public bool AllowMockFallback
    {
        get => _data.AllowMockFallback;
        set => Update(d => d.AllowMockFallback = value);
    }

    /// <summary>界面主题：system / light / dark。</summary>
    public string ThemeMode
    {
        get => _data.ThemeMode is "light" or "dark" ? _data.ThemeMode : "system";
        set => Update(d => d.ThemeMode = value is "light" or "dark" ? value : "system");
    }

    /// <summary>收到文件时弹系统通知（AppNotificationManager）。</summary>
    public bool NotifyOnTransfer
    {
        get => _data.NotifyOnTransfer;
        set => Update(d => d.NotifyOnTransfer = value);
    }

    /// <summary>设备上线/下线时弹系统通知。</summary>
    public bool NotifyOnDeviceChange
    {
        get => _data.NotifyOnDeviceChange;
        set => Update(d => d.NotifyOnDeviceChange = value);
    }

    /// <summary>手机通知同步到电脑（原生宿主推送 <c>interconnect.notify.show</c> 时弹系统通知）。</summary>
    public bool NotifyOnPhoneNotification
    {
        get => _data.NotifyOnPhoneNotification;
        set => Update(d => d.NotifyOnPhoneNotification = value);
    }

    /// <summary>原生宿主可执行文件路径（留空则使用默认探测结果）。</summary>
    public string? NativeHostPath
    {
        get => _data.NativeHostPath;
        set => Update(d => d.NativeHostPath = value);
    }

    /// <summary>把原生投屏窗口（MiScreenShare.exe）嵌入到本应用窗口；关闭时使用原生独立窗口。</summary>
    public bool EmbedMirrorWindow
    {
        get => _data.EmbedMirrorWindow;
        set => Update(d => d.EmbedMirrorWindow = value);
    }

    /// <summary>上次选中的设备 id（启动时自动选中）。</summary>
    public string? RememberedDeviceId
    {
        get => _data.RememberedDeviceId;
        set => Update(d => d.RememberedDeviceId = value);
    }

    /// <summary>电脑管家互联后端直接使用 Mock（未安装电脑管家时也能操作界面）。</summary>
    public bool UseSmartShareMock
    {
        get => _data.UseSmartShareMock;
        set => Update(d => d.UseSmartShareMock = value);
    }

    /// <summary>电脑管家管道不可用时是否自动回退到 Mock。</summary>
    public bool AllowSmartShareMockFallback
    {
        get => _data.AllowSmartShareMockFallback;
        set => Update(d => d.AllowSmartShareMockFallback = value);
    }

    /// <summary>设备历史文件路径（跟随设置目录）。</summary>
    public string DeviceHistoryPath => Path.Combine(Path.GetDirectoryName(_filePath) ?? ".", "device-history.json");

    /// <summary>「设备互联」页：优先局域网互联（同一网络内优先走局域网直连）。</summary>
    public bool PreferLanInterconnect
    {
        get => _data.PreferLanInterconnect;
        set => Update(d => d.PreferLanInterconnect = value);
    }

    /// <summary>「设备互联」页：互联节能模式（未接电源时只发现同一 WLAN 下的设备）。</summary>
    public bool PowerSavingInterconnect
    {
        get => _data.PowerSavingInterconnect;
        set => Update(d => d.PowerSavingInterconnect = value);
    }

    /// <summary>「设备互联」页：应用接续（两台设备间续接同一应用）。</summary>
    public bool AppContinuity
    {
        get => _data.AppContinuity;
        set => Update(d => d.AppContinuity = value);
    }

    /// <summary>「设备互联」页：跨设备低电量通知。</summary>
    public bool LowBatteryNotify
    {
        get => _data.LowBatteryNotify;
        set => Update(d => d.LowBatteryNotify = value);
    }

    /// <summary>「设备互联」页：自动连接汽车网络。</summary>
    public bool AutoConnectCar
    {
        get => _data.AutoConnectCar;
        set => Update(d => d.AutoConnectCar = value);
    }

    /// <summary>「小米互传」页：接收范围（<c>sameAccount</c> 仅同账号设备）。</summary>
    public string TransferReceiveScope
    {
        get => _data.TransferReceiveScope;
        set => Update(d => d.TransferReceiveScope = value);
    }

    /// <summary>「小米互传」页：接收文件的保存目录（留空时用 Downloads）。</summary>
    public string? TransferSaveDirectory
    {
        get => _data.TransferSaveDirectory;
        set => Update(d => d.TransferSaveDirectory = value);
    }

    /// <summary>「妙享桌面」页：任务栏展示妙享桌面入口。</summary>
    public bool SharedDesktopTaskbarEntry
    {
        get => _data.SharedDesktopTaskbarEntry;
        set => Update(d => d.SharedDesktopTaskbarEntry = value);
    }

    /// <summary>「妙享桌面」页：自动隐藏标题栏和虚拟导航键。</summary>
    public bool SharedDesktopAutoHideTitleBar
    {
        get => _data.SharedDesktopAutoHideTitleBar;
        set => Update(d => d.SharedDesktopAutoHideTitleBar = value);
    }

    public string SharedDesktopShortcutBack
    {
        get => _data.SharedDesktopShortcutBack;
        set => Update(d => d.SharedDesktopShortcutBack = value);
    }

    public string SharedDesktopShortcutDesktop
    {
        get => _data.SharedDesktopShortcutDesktop;
        set => Update(d => d.SharedDesktopShortcutDesktop = value);
    }

    public string SharedDesktopShortcutRecentTask
    {
        get => _data.SharedDesktopShortcutRecentTask;
        set => Update(d => d.SharedDesktopShortcutRecentTask = value);
    }

    /// <summary>「屏幕镜像」页：控制栏在平板上的位置（0 隐藏 / 1 左侧 / 2 右侧）。</summary>
    public int MirrorControlBarPosition
    {
        get => _data.MirrorControlBarPosition;
        set => Update(d => d.MirrorControlBarPosition = value);
    }

    /// <summary>「屏幕镜像」页：屏幕比例（0 与笔记本长宽比一致 / 1 填充平板）。</summary>
    public int MirrorAspectMode
    {
        get => _data.MirrorAspectMode;
        set => Update(d => d.MirrorAspectMode = value);
    }

    /// <summary>「屏幕镜像」页：音频输出（0 平板 / 1 电脑）。</summary>
    public int MirrorAudioOutput
    {
        get => _data.MirrorAudioOutput;
        set => Update(d => d.MirrorAudioOutput = value);
    }

    /// <summary>「屏幕扩展」页：控制栏在平板上的位置（0 隐藏 / 1 左侧 / 2 右侧）。</summary>
    public int ExtensionControlBarPosition
    {
        get => _data.ExtensionControlBarPosition;
        set => Update(d => d.ExtensionControlBarPosition = value);
    }

    /// <summary>「屏幕扩展」页：音频输出（0 平板 / 1 电脑）。</summary>
    public int ExtensionAudioOutput
    {
        get => _data.ExtensionAudioOutput;
        set => Update(d => d.ExtensionAudioOutput = value);
    }

    /// <summary>「键鼠共享」页：屏幕边缘快捷连接。</summary>
    public bool KeyboardEdgeQuickConnect
    {
        get => _data.KeyboardEdgeQuickConnect;
        set => Update(d => d.KeyboardEdgeQuickConnect = value);
    }

    /// <summary>「键鼠共享」页：跨屏布局（0 左 / 1 右 / 2 上 / 3 下）。</summary>
    public int KeyboardPadLayout
    {
        get => _data.KeyboardPadLayout;
        set => Update(d => d.KeyboardPadLayout = value);
    }

    /// <summary>「跨设备剪贴板」页：总开关（与电脑管家管道同步）。</summary>
    public bool ClipboardSyncEnabled
    {
        get => _data.ClipboardSyncEnabled;
        set => Update(d => d.ClipboardSyncEnabled = value);
    }

    /// <summary>「跨设备剪贴板」页：显示托盘图标。</summary>
    public bool ClipboardTrayIcon
    {
        get => _data.ClipboardTrayIcon;
        set => Update(d => d.ClipboardTrayIcon = value);
    }

    /// <summary>「跨设备剪贴板」页：打开剪贴板快捷键。</summary>
    public string ClipboardShortcut
    {
        get => _data.ClipboardShortcut;
        set => Update(d => d.ClipboardShortcut = value);
    }

    /// <summary>互传页展示用的默认保存目录（用户未指定时取 Downloads）。</summary>
    public string EffectiveTransferSaveDirectory
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_data.TransferSaveDirectory))
            {
                return _data.TransferSaveDirectory!;
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads");
        }
    }

    private void Update(Action<SettingsData> mutate)
    {
        mutate(_data);
        Save();
    }

    private SettingsData Load()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                var parsed = JsonSerializer.Deserialize<SettingsData>(File.ReadAllText(_filePath), Options);
                if (parsed is not null)
                {
                    return parsed;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // 读失败用默认设置
        }

        return new SettingsData();
    }

    private void Save()
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temp = _filePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_data, Options));
            File.Move(temp, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 持久化失败不影响运行
        }
    }

    private sealed class SettingsData
    {
        public bool UseMockService { get; set; }

        public bool AllowMockFallback { get; set; } = true;

        public string ThemeMode { get; set; } = "system";

        public bool NotifyOnTransfer { get; set; } = true;

        public bool NotifyOnDeviceChange { get; set; } = true;

        public bool NotifyOnPhoneNotification { get; set; } = true;

        public string? NativeHostPath { get; set; }

        public bool EmbedMirrorWindow { get; set; } = true;

        public string? RememberedDeviceId { get; set; }

        public bool UseSmartShareMock { get; set; }

        public bool AllowSmartShareMockFallback { get; set; } = true;

        public bool PreferLanInterconnect { get; set; } = true;

        public bool PowerSavingInterconnect { get; set; } = true;

        public bool AppContinuity { get; set; } = true;

        public bool LowBatteryNotify { get; set; } = true;

        public bool AutoConnectCar { get; set; }

        public string TransferReceiveScope { get; set; } = "sameAccount";

        public string? TransferSaveDirectory { get; set; }

        public bool SharedDesktopTaskbarEntry { get; set; } = true;

        public bool SharedDesktopAutoHideTitleBar { get; set; } = true;

        public string SharedDesktopShortcutBack { get; set; } = "Alt+B";

        public string SharedDesktopShortcutDesktop { get; set; } = "Alt+H";

        public string SharedDesktopShortcutRecentTask { get; set; } = "Alt+R";

        public int MirrorControlBarPosition { get; set; } = 1;

        public int MirrorAspectMode { get; set; }

        public int MirrorAudioOutput { get; set; }

        public int ExtensionControlBarPosition { get; set; } = 1;

        public int ExtensionAudioOutput { get; set; }

        public bool KeyboardEdgeQuickConnect { get; set; }

        public int KeyboardPadLayout { get; set; } = 1;

        public bool ClipboardSyncEnabled { get; set; } = true;

        public bool ClipboardTrayIcon { get; set; } = true;

        public string ClipboardShortcut { get; set; } = "Alt+V";
    }
}
