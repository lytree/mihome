using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.ViewModels;

/// <summary>设置页视图模型（只保留互联外壳设置）。</summary>
public sealed class SettingsPageViewModel : ObservableObject
{
    private readonly AppSettings _settings;

    private string _theme;
    private bool _autoStart;
    private bool _minimizeToTray;
    private bool _minimizeToTrayOnMinimize;
    private bool _startMinimizedToTray;
    private bool _checkUpdatesOnStartup;
    private int _accentPresetIndex;
    private string _status = string.Empty;

    /// <summary>创建设置页视图模型。</summary>
    public SettingsPageViewModel(AppSettings settings)
    {
        _settings = settings;

        _theme = settings.Theme;
        _autoStart = StartupRegistrar.IsEnabled();
        _minimizeToTray = settings.MinimizeToTray;
        _minimizeToTrayOnMinimize = settings.MinimizeToTrayOnMinimize;
        _startMinimizedToTray = settings.StartMinimizedToTray;
        _checkUpdatesOnStartup = settings.CheckUpdatesOnStartup;
        _accentPresetIndex = ResolveAccentIndex(settings.AccentColor);
    }

    /// <summary>
    /// 「跨设备剪贴板」分组（开关、快捷键、托盘入口的原生回读状态）。
    /// 链路仍是 <c>relayBox.clipboardSync.*</c>，逻辑留在原 VM 里复用。
    /// </summary>
    public CapabilitiesViewModel Clipboard { get; } = new();

    /// <summary>「小米互传」分组：接收范围与接收目录。</summary>
    public TransferSettingsViewModel Transfers { get; } = new();

    /// <summary>「妙享桌面」分组：控制栏位置、标题栏 / 任务栏入口与快捷键。</summary>
    public SharedDesktopSettingsViewModel SharedDesktop { get; } = new();

    /// <summary>强调色预设索引（0 跟随系统，1–4 预设，5 自定义）。</summary>
    public int AccentPresetIndex
    {
        get => _accentPresetIndex;
        set
        {
            if (!SetProperty(ref _accentPresetIndex, value))
            {
                return;
            }

            switch (value)
            {
                case 0:
                    _settings.AccentColor = null;
                    App.Current.ApplySettings();
                    OnPropertyChanged(nameof(AccentColorValue));
                    Status = "强调色已跟随系统";
                    break;
                case >= 1 and <= 4:
                    _settings.AccentColor = AccentColorService.Presets[value - 1].Hex;
                    App.Current.ApplySettings();
                    OnPropertyChanged(nameof(AccentColorValue));
                    Status = $"强调色已设为{AccentColorService.Presets[value - 1].Name}";
                    break;
            }
        }
    }

    /// <summary>取色板当前颜色。</summary>
    public System.Windows.Media.Color AccentColorValue
    {
        get
        {
            if (_settings.AccentColor is { Length: > 0 } hex
                && AccentColorService.TryParse(hex, out var color))
            {
                return color;
            }

            return System.Windows.Media.Color.FromArgb(255, 52, 130, 255);
        }
    }

    /// <summary>取色板选了一个颜色。</summary>
    public void SetAccentFromColor(System.Windows.Media.Color color)
    {
        var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        _settings.AccentColor = hex;
        _accentPresetIndex = ResolveAccentIndex(hex);
        OnPropertyChanged(nameof(AccentPresetIndex));
        OnPropertyChanged(nameof(AccentColorValue));
        App.Current.ApplySettings();
        Status = $"强调色已设为 {hex}";
    }

    /// <summary>关闭窗口时收进托盘。</summary>
    public bool MinimizeToTray
    {
        get => _minimizeToTray;
        set
        {
            if (SetProperty(ref _minimizeToTray, value))
            {
                _settings.MinimizeToTray = value;
                App.Current.ApplySettings();
                Status = value ? "关闭窗口后将最小化到托盘" : "关闭窗口将直接退出";
            }
        }
    }

    /// <summary>点最小化按钮时也收进托盘。</summary>
    public bool MinimizeToTrayOnMinimize
    {
        get => _minimizeToTrayOnMinimize;
        set
        {
            if (SetProperty(ref _minimizeToTrayOnMinimize, value))
            {
                _settings.MinimizeToTrayOnMinimize = value;
                App.Current.ApplySettings();
                Status = value ? "最小化窗口时会收进托盘" : "最小化窗口时留在任务栏";
            }
        }
    }

    /// <summary>启动时直接以托盘图标后台运行。</summary>
    public bool StartMinimizedToTray
    {
        get => _startMinimizedToTray;
        set
        {
            if (SetProperty(ref _startMinimizedToTray, value))
            {
                _settings.StartMinimizedToTray = value;
                App.Current.ApplySettings();
                Status = value ? "下次启动将直接在托盘后台运行" : "下次启动会正常显示主窗口";
            }
        }
    }

    /// <summary>启动时检查更新。</summary>
    public bool CheckUpdatesOnStartup
    {
        get => _checkUpdatesOnStartup;
        set
        {
            if (SetProperty(ref _checkUpdatesOnStartup, value))
            {
                _settings.CheckUpdatesOnStartup = value;
                App.Current.ApplySettings();
                Status = value ? "启动时会检查新版本" : "启动时不再检查更新";
            }
        }
    }

    /// <summary>当前版本。</summary>
    public string CurrentVersion => $"当前版本 {UpdateService.CurrentVersion}";

    /// <summary>手动检查更新。</summary>
    public async Task CheckForUpdatesAsync()
    {
        Status = "正在检查更新…";
        await App.Current.CheckForUpdatesAsync(interactive: true);
        Status = $"版本检查完成 · {DateTime.Now:HH:mm:ss}";
    }

    /// <summary>主题：system / light / dark。</summary>
    public string Theme
    {
        get => _theme;
        set
        {
            if (!SetProperty(ref _theme, value))
            {
                return;
            }

            _settings.Theme = value;
            App.Current.ApplySettings();
        }
    }

    /// <summary>主题下拉索引。</summary>
    public int ThemeIndex
    {
        get => _theme switch { "light" => 1, "dark" => 2, _ => 0 };
        set => Theme = value switch { 1 => "light", 2 => "dark", _ => "system" };
    }

    /// <summary>底部状态文案。</summary>
    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    /// <summary>开机自启动（写入 HKCU 的 Run 键）。</summary>
    public bool AutoStart
    {
        get => _autoStart;
        set
        {
            if (!SetProperty(ref _autoStart, value))
            {
                return;
            }

            var applied = StartupRegistrar.Apply(value);
            _settings.AutoStart = applied && value;
            App.Current.ApplySettings();

            if (!applied)
            {
                Status = "自启动设置失败：注册表写入被拒绝";
            }
            else
            {
                Status = value ? "已开启开机自启动" : "已关闭开机自启动";
            }
        }
    }

    /// <summary>数据目录。</summary>
    public string DataDirectory => SettingsStore.DataDirectory;

    private static int ResolveAccentIndex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return 0;
        }

        for (var i = 0; i < AccentColorService.Presets.Count; i++)
        {
            if (string.Equals(AccentColorService.Presets[i].Hex, hex, StringComparison.OrdinalIgnoreCase))
            {
                return i + 1;
            }
        }

        return 5;
    }
}
