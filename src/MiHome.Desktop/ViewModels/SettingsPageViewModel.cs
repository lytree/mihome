using System.Collections.ObjectModel;
using MiHome.Desktop.Infrastructure;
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
            if (!Set(ref _enabled, value))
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
    private bool _autoStart;
    private string _status = string.Empty;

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
        _autoStart = StartupRegistrar.IsEnabled();

        ReloadSchedules();
        ReloadCustomNames();
    }

    /// <summary>定时规则。</summary>
    public ObservableCollection<ScheduleEntryViewModel> Schedules { get; } = new();

    /// <summary>自定义名称。</summary>
    public ObservableCollection<CustomNameEntryViewModel> CustomNames { get; } = new();

    /// <summary>可配置定时的设备。</summary>
    public ObservableCollection<DeviceOption> Devices { get; } = new();

    /// <summary>主题：system / light / dark。</summary>
    public string Theme
    {
        get => _theme;
        set
        {
            if (!Set(ref _theme, value))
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
            if (Set(ref _hideOffline, value))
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
            if (Set(ref _hideUncontrollable, value))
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
            if (!Set(ref _refreshSeconds, clamped))
            {
                return;
            }

            _settings.RefreshSeconds = (int)clamped;
            App.Current.ApplySettings();
        }
    }

    /// <summary>启用局域网 miIO。</summary>
    public bool EnableLan
    {
        get => _enableLan;
        set
        {
            if (Set(ref _enableLan, value))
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
            if (Set(ref _enablePush, value))
            {
                _settings.EnablePush = value;
                App.Current.ApplySettings();
                _hub.Reset();
                Status = "推送设置已保存，下次刷新设备时生效（需要先执行 mihome login --oauth）";
            }
        }
    }

    /// <summary>底部状态文案。</summary>
    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    /// <summary>开机自启动（写入 HKCU 的 Run 键）。</summary>
    public bool AutoStart
    {
        get => _autoStart;
        set
        {
            if (!Set(ref _autoStart, value))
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
            if (spec is null || ScheduleService.FindPowerProperty(spec) is null)
            {
                continue;
            }

            Devices.Add(new DeviceOption { Did = info.Did, Name = _hub.DisplayName(info) });
        }

        Status = Devices.Count == 0 ? "没有找到带开关属性的设备" : $"可配置定时的设备：{Devices.Count} 台";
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

        Raise(nameof(ScheduleHint));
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

        Raise(nameof(CustomNameHint));
    }

    /// <summary>自定义名称空状态文案。</summary>
    public string CustomNameHint => CustomNames.Count == 0
        ? "还没有改过名字。在设备详情页点「改名」即可，只影响本机显示。"
        : string.Empty;

    /// <summary>退出登录。</summary>
    public void SignOut() => App.Current.SignOut();
}
