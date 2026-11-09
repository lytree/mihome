using System.Collections.ObjectModel;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.ViewModels;

/// <summary>设置页里的一条定时规则。</summary>
public sealed class ScheduleEntryViewModel : ObservableObject
{
    private bool _enabled;

    /// <summary>包装的规则。</summary>
    public required ScheduleRule Rule { get; init; }

    /// <summary>触发时刻。</summary>
    public string TimeText => Rule.Time;

    /// <summary>设备名。</summary>
    public string DeviceText => Rule.DeviceName;

    /// <summary>动作文案。</summary>
    public string ActionText => Rule.TurnOn ? "打开" : "关闭";

    /// <summary>是否启用。</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (!SetProperty(ref _enabled, value))
            {
                return;
            }

            Rule.Enabled = value;
            App.Current.ApplySettings();
        }
    }

    /// <summary>最后执行日期。</summary>
    public string LastRunText => string.IsNullOrEmpty(Rule.LastRun) ? "尚未执行" : $"上次执行 {Rule.LastRun}";
}

/// <summary>自定义名称条目。</summary>
public sealed class CustomNameEntryViewModel
{
    /// <summary>设备 id。</summary>
    public required string Did { get; init; }

    /// <summary>本机显示名。</summary>
    public required string Custom { get; init; }

    /// <summary>云端原名。</summary>
    public required string Original { get; init; }
}

/// <summary>手动登记的局域网设备条目。</summary>
public sealed class ManualLanEntryViewModel
{
    /// <summary>设备 id。</summary>
    public required string Did { get; init; }

    /// <summary>设备显示名（云端查不到时回显示 did）。</summary>
    public required string Name { get; init; }

    /// <summary>局域网地址。</summary>
    public required string Host { get; init; }

    /// <summary>脱敏后的 token（只显示后 4 位）。</summary>
    public required string TokenMasked { get; init; }
}

/// <summary>定时任务可选的设备。</summary>
public sealed class DeviceOption
{
    /// <summary>设备 id。</summary>
    public required string Did { get; init; }

    /// <summary>设备名。</summary>
    public required string Name { get; init; }

    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>设置页视图模型。</summary>
public sealed class SettingsPageViewModel : ObservableObject
{
    private readonly DeviceHub _hub;
    private readonly AppSettings _settings;

    private string _theme;
    private bool _hideOffline;
    private bool _hideUncontrollable;
    private double _refreshSeconds;
    private bool _enableLan;
    private bool _enablePush;
    private bool _notifyOnSchedule;
    private bool _notifyOnAutomation;
    private bool _notifyOnDeviceEvent;
    private bool _autoStart;
    private bool _historyEnabled;
    private double _historyIntervalMinutes;
    private double _historyDays;
    private bool _showScenesEntry;
    private bool _minimizeToTray;
    private bool _minimizeToTrayOnMinimize;
    private bool _startMinimizedToTray;
    private bool _checkUpdatesOnStartup;
    private double _uiScale;
    private int _accentPresetIndex;
    private string _defaultRoomOption = FollowLastRoom;
    private string _status = string.Empty;

    private const string FollowLastRoom = "跟随上次停留的房间";

    /// <summary>创建设置页视图模型。</summary>
    public SettingsPageViewModel(DeviceHub hub, AppSettings settings)
    {
        _hub = hub;
        _settings = settings;

        _theme = settings.Theme;
        _hideOffline = settings.HideOffline;
        _hideUncontrollable = settings.HideUncontrollable;
        _refreshSeconds = settings.RefreshSeconds;
        _enableLan = settings.EnableLan;
        _enablePush = settings.EnablePush;
        _notifyOnSchedule = settings.NotifyOnSchedule;
        _notifyOnAutomation = settings.NotifyOnAutomation;
        _notifyOnDeviceEvent = settings.NotifyOnDeviceEvent;
        _autoStart = StartupRegistrar.IsEnabled();
        _historyEnabled = settings.HistoryEnabled;
        _historyIntervalMinutes = settings.HistoryIntervalMinutes;
        _historyDays = settings.HistoryDays;
        _showScenesEntry = settings.ShowScenesEntry;
        _minimizeToTray = settings.MinimizeToTray;
        _minimizeToTrayOnMinimize = settings.MinimizeToTrayOnMinimize;
        _startMinimizedToTray = settings.StartMinimizedToTray;
        _checkUpdatesOnStartup = settings.CheckUpdatesOnStartup;
        _uiScale = settings.UiScale;
        _accentPresetIndex = ResolveAccentIndex(settings.AccentColor);
        _defaultRoomOption = settings.DefaultRoom is { Length: > 0 } room ? room : FollowLastRoom;

        ReloadSchedules();
        ReloadCustomNames();
        ReloadManualLanDevices();
    }

    /// <summary>定时规则。</summary>
    public ObservableCollection<ScheduleEntryViewModel> Schedules { get; } = new();

    /// <summary>
    /// 「跨设备剪贴板」分组（原「跨设备剪贴板」独立页已并入设置页）。
    /// 链路仍是 <c>setFeatureSetting</c> → <c>getFeatureSettings</c> 回读，逻辑留在原 VM 里复用。
    /// </summary>
    public CapabilitiesViewModel Clipboard { get; } = new();

    /// <summary>自定义名称。</summary>
    public ObservableCollection<CustomNameEntryViewModel> CustomNames { get; } = new();

    /// <summary>手动登记的局域网设备（云端拿不到 token 时使用）。</summary>
    public ObservableCollection<ManualLanEntryViewModel> ManualLanDevices { get; } = new();

    private string _lanDid = string.Empty;
    private string _lanHost = string.Empty;
    private string _lanToken = string.Empty;

    /// <summary>待添加的局域网设备 did。</summary>
    public string LanDid
    {
        get => _lanDid;
        set => SetProperty(ref _lanDid, value);
    }

    /// <summary>待添加的局域网地址。</summary>
    public string LanHost
    {
        get => _lanHost;
        set => SetProperty(ref _lanHost, value);
    }

    /// <summary>待添加的 32 位十六进制 token。</summary>
    public string LanToken
    {
        get => _lanToken;
        set => SetProperty(ref _lanToken, value);
    }

    /// <summary>可配置定时的设备。</summary>
    public ObservableCollection<DeviceOption> Devices { get; } = new();

    /// <summary>默认房间可选项（第一项是「跟随上次停留」）。</summary>
    public ObservableCollection<string> RoomOptions { get; } = new() { FollowLastRoom };

    /// <summary>启动后默认打开的房间。</summary>
    public string DefaultRoomOption
    {
        get => _defaultRoomOption;
        set
        {
            if (!SetProperty(ref _defaultRoomOption, value ?? FollowLastRoom))
            {
                return;
            }

            _settings.DefaultRoom = value == FollowLastRoom || string.IsNullOrEmpty(value) ? null : value;
            App.Current.ApplySettings();
            Status = _settings.DefaultRoom is null
                ? "启动后将回到上次停留的房间"
                : $"启动后默认打开「{_settings.DefaultRoom}」";
        }
    }

    /// <summary>界面缩放百分比。</summary>
    public double UiScale
    {
        get => _uiScale;
        set
        {
            var clamped = Math.Clamp(Math.Round(value), 50, 200);
            if (!SetProperty(ref _uiScale, clamped))
            {
                return;
            }

            _settings.UiScale = (int)clamped;
            App.Current.ApplySettings();
            Status = $"界面缩放已设为 {clamped:0}%";
        }
    }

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
    public Windows.UI.Color AccentColorValue
    {
        get
        {
            if (_settings.AccentColor is { Length: > 0 } hex
                && AccentColorService.TryParse(hex, out var color))
            {
                return color;
            }

            return Windows.UI.Color.FromArgb(255, 0, 120, 212);
        }
    }

    /// <summary>取色板选了一个颜色。</summary>
    public void SetAccentFromColor(Windows.UI.Color color)
    {
        var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        _settings.AccentColor = hex;
        _accentPresetIndex = ResolveAccentIndex(hex);
        OnPropertyChanged(nameof(AccentPresetIndex));
        OnPropertyChanged(nameof(AccentColorValue));
        App.Current.ApplySettings();
        Status = $"强调色已设为 {hex}";
    }

    /// <summary>是否显示「场景」导航入口。</summary>
    public bool ShowScenesEntry
    {
        get => _showScenesEntry;
        set
        {
            if (SetProperty(ref _showScenesEntry, value))
            {
                _settings.ShowScenesEntry = value;
                App.Current.ApplySettings();
                Status = value ? "已显示场景入口" : "已隐藏场景入口";
            }
        }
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

    /// <summary>恢复房间的默认排序。</summary>
    public void ResetRoomOrder()
    {
        _settings.RoomOrder = new List<string>();
        App.Current.ApplySettings();
        LoadRooms();
        Status = "房间标签顺序已恢复为名称排序";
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

    /// <summary>隐藏离线设备。</summary>
    public bool HideOffline
    {
        get => _hideOffline;
        set
        {
            if (SetProperty(ref _hideOffline, value))
            {
                _settings.HideOffline = value;
                App.Current.ApplySettings();
            }
        }
    }

    /// <summary>隐藏没有规格的设备。</summary>
    public bool HideUncontrollable
    {
        get => _hideUncontrollable;
        set
        {
            if (SetProperty(ref _hideUncontrollable, value))
            {
                _settings.HideUncontrollable = value;
                App.Current.ApplySettings();
            }
        }
    }

    /// <summary>自动刷新秒数（0 表示关闭）。</summary>
    public double RefreshSeconds
    {
        get => _refreshSeconds;
        set
        {
            var clamped = Math.Clamp(value, 0, 3600);
            if (!SetProperty(ref _refreshSeconds, clamped))
            {
                return;
            }

            _settings.RefreshSeconds = (int)clamped;
            App.Current.ApplySettings();
        }
    }

    /// <summary>启用历史采样（设备详情页的趋势曲线）。</summary>
    public bool HistoryEnabled
    {
        get => _historyEnabled;
        set
        {
            if (SetProperty(ref _historyEnabled, value))
            {
                _settings.HistoryEnabled = value;
                App.Current.ApplySettings();
                OnPropertyChanged(nameof(HistoryHint));
            }
        }
    }

    /// <summary>采样间隔（分钟）。</summary>
    public double HistoryIntervalMinutes
    {
        get => _historyIntervalMinutes;
        set
        {
            var clamped = Math.Clamp(value, 1, 60);
            if (SetProperty(ref _historyIntervalMinutes, clamped))
            {
                _settings.HistoryIntervalMinutes = (int)clamped;
                App.Current.ApplySettings();
                OnPropertyChanged(nameof(HistoryHint));
            }
        }
    }

    /// <summary>历史保留天数。</summary>
    public double HistoryDays
    {
        get => _historyDays;
        set
        {
            var clamped = Math.Clamp(value, 1, 90);
            if (SetProperty(ref _historyDays, clamped))
            {
                _settings.HistoryDays = (int)clamped;
                App.Current.ApplySettings();
                OnPropertyChanged(nameof(HistoryHint));
            }
        }
    }

    /// <summary>历史采样的说明文字。</summary>
    public string HistoryHint => _historyEnabled
        ? $"应用运行期间每 {_historyIntervalMinutes:0} 分钟记录一次数值属性，保留 {_historyDays:0} 天；数据存在本地 history 目录，只记数值型属性。"
        : "已关闭历史采样，设备详情页不显示趋势曲线；重新打开后从下一次采样开始累积。";

    /// <summary>启用局域网 miIO。</summary>
    public bool EnableLan
    {
        get => _enableLan;
        set
        {
            if (SetProperty(ref _enableLan, value))
            {
                _settings.EnableLan = value;
                App.Current.ApplySettings();
                _hub.Reset();
                Status = "通道设置已保存，下次刷新设备时生效";
            }
        }
    }

    /// <summary>启用云 MQTT 推送。</summary>
    public bool EnablePush
    {
        get => _enablePush;
        set
        {
            if (SetProperty(ref _enablePush, value))
            {
                _settings.EnablePush = value;
                App.Current.ApplySettings();
                _hub.Reset();
                Status = "推送设置已保存，下次刷新设备时生效（需要先执行 mihome login --oauth）";
            }
        }
    }

    /// <summary>定时执行结果弹系统通知。</summary>
    public bool NotifyOnSchedule
    {
        get => _notifyOnSchedule;
        set
        {
            if (SetProperty(ref _notifyOnSchedule, value))
            {
                _settings.NotifyOnSchedule = value;
                App.Current.ApplySettings();
                Status = value ? "定时执行结果会弹系统通知" : "已关闭定时执行结果通知";
            }
        }
    }

    /// <summary>自动化规则执行结果弹系统通知。</summary>
    public bool NotifyOnAutomation
    {
        get => _notifyOnAutomation;
        set
        {
            if (SetProperty(ref _notifyOnAutomation, value))
            {
                _settings.NotifyOnAutomation = value;
                App.Current.ApplySettings();
                Status = value ? "自动化执行结果会弹系统通知" : "已关闭自动化执行结果通知";
            }
        }
    }

    /// <summary>设备事件与故障告警弹系统通知。</summary>
    public bool NotifyOnDeviceEvent
    {
        get => _notifyOnDeviceEvent;
        set
        {
            if (SetProperty(ref _notifyOnDeviceEvent, value))
            {
                _settings.NotifyOnDeviceEvent = value;
                App.Current.ApplySettings();
                Status = value ? "设备事件与告警会弹系统通知" : "已关闭设备事件与告警通知";
            }
        }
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

    /// <summary>凭据文件路径。</summary>
    public string AuthFilePath => _hub.AuthFilePath;

    /// <summary>数据目录。</summary>
    public string DataDirectory => SettingsStore.DataDirectory;

    /// <summary>定时规则为空时的提示。</summary>
    public string ScheduleHint => Schedules.Count == 0
        ? "还没有定时规则。定时只在应用运行期间生效，关掉程序不会触发。"
        : "定时只在应用运行期间生效；错过时间不补执行，只提示一次。";

    /// <summary>刷新设备清单（供定时任务的设备下拉使用）。</summary>
    public async Task LoadDevicesAsync()
    {
        try
        {
            await _hub.EnsureLoadedAsync();
        }
        catch (Exception ex)
        {
            Status = $"读取设备失败：{ex.Message}";
            return;
        }

        Devices.Clear();
        foreach (var info in _hub.Devices.OrderBy(d => _hub.DisplayName(d), StringComparer.CurrentCulture))
        {
            if (info.Did is null)
            {
                continue;
            }

            var spec = _hub.FindSpec(info.Did);
            if (spec is null || ScheduleService.FindPowerProperty(spec, info.Did) is null)
            {
                continue;
            }

            Devices.Add(new DeviceOption { Did = info.Did, Name = _hub.DisplayName(info) });
        }

        Status = Devices.Count == 0 ? "没有找到带开关属性的设备" : $"可配置定时的设备：{Devices.Count} 台";
        LoadRooms();
    }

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

    private void LoadRooms()
    {
        var rooms = _hub.Devices
            .Select(DeviceHub.RoomOf)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < _settings.RoomOrder.Count; i++)
        {
            rank.TryAdd(_settings.RoomOrder[i], i);
        }

        rooms = rooms
            .OrderBy(room => rank.TryGetValue(room, out var index) ? index : int.MaxValue)
            .ThenBy(room => room, StringComparer.CurrentCulture)
            .ToList();

        RoomOptions.Clear();
        RoomOptions.Add(FollowLastRoom);
        foreach (var room in rooms)
        {
            RoomOptions.Add(room);
        }

        var current = _settings.DefaultRoom is { Length: > 0 } configured && rooms.Contains(configured)
            ? configured
            : FollowLastRoom;

        // 这里不是属性 setter，显式传属性名让 x:Bind 能收到通知
        SetProperty(ref _defaultRoomOption, current, nameof(DefaultRoomOption));
    }

    /// <summary>新增一条定时规则。</summary>
    public void AddSchedule(DeviceOption device, TimeSpan time, bool turnOn)
    {
        var rule = new ScheduleRule
        {
            Did = device.Did,
            DeviceName = device.Name,
            Time = $"{time.Hours:00}:{time.Minutes:00}",
            TurnOn = turnOn,
            Enabled = true,
        };

        _settings.Schedules.Add(rule);
        App.Current.ApplySettings();
        ReloadSchedules();
        Status = $"已添加：每天 {rule.Time} {(turnOn ? "打开" : "关闭")}「{device.Name}」";
    }

    /// <summary>删除规则。</summary>
    public void RemoveSchedule(ScheduleEntryViewModel entry)
    {
        _settings.Schedules.Remove(entry.Rule);
        App.Current.ApplySettings();
        ReloadSchedules();
        Status = "已删除定时规则";
    }

    /// <summary>立即按规则执行一次。</summary>
    public async Task RunScheduleNowAsync(ScheduleEntryViewModel entry)
    {
        var ok = await App.Current.Scheduler.RunNowAsync(entry.Rule);
        Status = ok ? "已立即执行一次" : "执行失败，详见提示条";
        ReloadSchedules();
    }

    /// <summary>删除自定义名称。</summary>
    public void RemoveCustomName(CustomNameEntryViewModel entry)
    {
        _settings.CustomNames.Remove(entry.Did);
        App.Current.ApplySettings();
        ReloadCustomNames();
        Status = $"「{entry.Custom}」已恢复云端原名";
    }

    /// <summary>重新读取规则列表。</summary>
    public void ReloadSchedules()
    {
        Schedules.Clear();
        foreach (var rule in _settings.Schedules
                     .OrderBy(r => r.Time, StringComparer.Ordinal))
        {
            Schedules.Add(new ScheduleEntryViewModel
            {
                Rule = rule,
                Enabled = rule.Enabled,
            });
        }

        OnPropertyChanged(nameof(ScheduleHint));
    }

    /// <summary>重新读取自定义名称。</summary>
    public void ReloadCustomNames()
    {
        CustomNames.Clear();

        foreach (var (did, custom) in _settings.CustomNames)
        {
            var info = _hub.Devices.FirstOrDefault(d => string.Equals(d.Did, did, StringComparison.Ordinal));
            CustomNames.Add(new CustomNameEntryViewModel
            {
                Did = did,
                Custom = custom,
                Original = info?.Name ?? did,
            });
        }

        OnPropertyChanged(nameof(CustomNameHint));
    }

    /// <summary>自定义名称空状态文案。</summary>
    public string CustomNameHint => CustomNames.Count == 0
        ? "还没有改过名字。在设备详情页点「改名」即可，只影响本机显示。"
        : string.Empty;

    /// <summary>重新读取手动登记的局域网设备。</summary>
    public void ReloadManualLanDevices()
    {
        ManualLanDevices.Clear();
        _settings.ManualLanDevices ??= new Dictionary<string, LanDeviceCredential>(StringComparer.Ordinal);

        foreach (var (did, credential) in _settings.ManualLanDevices)
        {
            if (credential is null)
            {
                continue;
            }

            var info = _hub.Devices.FirstOrDefault(d => string.Equals(d.Did, did, StringComparison.Ordinal));
            var token = credential.Token ?? string.Empty;
            ManualLanDevices.Add(new ManualLanEntryViewModel
            {
                Did = did,
                Name = info?.Name ?? did,
                Host = credential.Host ?? string.Empty,
                TokenMasked = token.Length > 4 ? $"****{token[^4..]}" : "****",
            });
        }

        OnPropertyChanged(nameof(ManualLanHint));
    }

    /// <summary>手动登记一台局域网设备。</summary>
    public void AddManualLanDevice()
    {
        var did = LanDid.Trim();
        var host = LanHost.Trim();
        var token = LanToken.Trim();

        if (did.Length == 0 || host.Length == 0)
        {
            Status = "请填写设备 did 与局域网地址";
            return;
        }

        if (token.Length != 32 || !token.All(Uri.IsHexDigit))
        {
            Status = "token 必须是 32 位十六进制字符串";
            return;
        }

        _settings.ManualLanDevices ??= new Dictionary<string, LanDeviceCredential>(StringComparer.Ordinal);
        _settings.ManualLanDevices[did] = new LanDeviceCredential { Host = host, Token = token };
        App.Current.ApplySettings();
        _hub.Reset();
        ReloadManualLanDevices();

        LanDid = string.Empty;
        LanHost = string.Empty;
        LanToken = string.Empty;
        Status = "已登记局域网设备，下次刷新设备时生效";
    }

    /// <summary>删除手动登记的局域网设备。</summary>
    public void RemoveManualLanDevice(ManualLanEntryViewModel entry)
    {
        _settings.ManualLanDevices.Remove(entry.Did);
        App.Current.ApplySettings();
        _hub.Reset();
        ReloadManualLanDevices();
        Status = $"已移除局域网设备「{entry.Name}」";
    }

    /// <summary>手动登记列表的空状态说明。</summary>
    public string ManualLanHint => ManualLanDevices.Count == 0
        ? "云端设备信息里有 localip 与 token 时会自动直连；拿不到时在这里补 IP 与 token，运行时不再依赖云端。"
        : string.Empty;

    /// <summary>退出登录。</summary>
    public void SignOut() => App.Current.SignOut();
}
