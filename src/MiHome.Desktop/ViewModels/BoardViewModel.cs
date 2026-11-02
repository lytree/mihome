using System.Collections.ObjectModel;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Spec;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace MiHome.Desktop.ViewModels;

/// <summary>快捷面板 / 桌面挂件的视图模型。</summary>
public sealed class BoardViewModel : ObservableObject
{
    private readonly DeviceHub _hub;
    private readonly AppSettings _settings;
    private readonly DispatcherQueue _dispatcher;

    private string _status = "正在读取设备…";
    private bool _isBusy;
    private bool _isEmpty;
    private bool _attached;

    /// <summary>创建挂件视图模型。</summary>
    public BoardViewModel(DeviceHub hub, AppSettings settings, DispatcherQueue dispatcher)
    {
        _hub = hub;
        _settings = settings;
        _dispatcher = dispatcher;
    }

    /// <summary>设备卡片。</summary>
    public ObservableCollection<DeviceTileViewModel> Devices { get; } = new();

    /// <summary>场景卡片。</summary>
    public ObservableCollection<SceneTileViewModel> Scenes { get; } = new();

    /// <summary>状态行。</summary>
    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    /// <summary>是否正在加载。</summary>
    public bool IsBusy
    {
        get => _isBusy;
        set => SetProperty(ref _isBusy, value);
    }

    /// <summary>空状态可见性。</summary>
    public Visibility EmptyVisibility => _isEmpty ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>加载设备与场景。</summary>
    public async Task LoadAsync(bool force = false)
    {
        IsBusy = true;
        Status = "正在读取设备…";

        try
        {
            await _hub.EnsureLoadedAsync(force);
            BuildDevices();
            await RefreshValuesAsync();
            await LoadScenesAsync(force);

            Status = Devices.Count == 0
                ? "没有可放在挂件上的设备（可在设置里选择）"
                : $"{Devices.Count} 台设备 · {Scenes.Count} 个场景";
        }
        catch (Exception ex)
        {
            Status = $"读取失败：{ex.Message}";
            App.Current.Notify(Status, error: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>只刷新数值。</summary>
    public async Task RefreshValuesAsync()
    {
        if (Devices.Count == 0)
        {
            return;
        }

        try
        {
            await _hub.ReadValuesAsync(Devices.Select(d => d.Did).ToList());
            foreach (var tile in Devices)
            {
                UpdateTile(tile);
            }

            Status = $"{Devices.Count} 台设备 · {DateTime.Now:HH:mm:ss} 已刷新";
        }
        catch (Exception ex)
        {
            Status = $"刷新失败：{ex.Message}";
        }
    }

    /// <summary>记录用户挑选的设备 id（空表示自动取前 12 台）。</summary>
    public void SetPinnedDevices(IEnumerable<string> ids)
    {
        _settings.BoardDeviceIds = ids.Distinct(StringComparer.Ordinal).ToList();
        SettingsStore.Save(_settings);
        BuildDevices();
        _ = RefreshValuesAsync();
        Status = Devices.Count == 0 ? "还没有选择设备" : $"已选择 {Devices.Count} 台设备";
    }

    /// <summary>当前固定的设备 id（编辑对话框回显用）。</summary>
    public IReadOnlyList<string> PinnedDevices => _settings.BoardDeviceIds;

    /// <summary>可选的设备清单（所有在线且带开关属性的设备，供选择对话框使用）。</summary>
    public async Task<IReadOnlyList<(string Did, string Name)>> GetSelectableDevicesAsync()
    {
        await _hub.EnsureLoadedAsync();

        return _hub.Devices
            .Where(d => !string.IsNullOrEmpty(d.Did) && d.IsOnline != false)
            .Where(d => _hub.FindSpec(d.Did!) is { } spec && ScheduleService.FindPowerProperty(spec) is not null)
            .OrderBy(DeviceHub.RoomOf, StringComparer.CurrentCulture)
            .ThenBy(_hub.DisplayName, StringComparer.CurrentCulture)
            .Select(d => (d.Did!, _hub.DisplayName(d)))
            .ToList();
    }

    /// <summary>执行场景。</summary>
    public async Task RunSceneAsync(SceneTileViewModel scene)
    {
        if (scene.Running)
        {
            return;
        }

        scene.Running = true;
        scene.Status = "执行中…";

        try
        {
            var result = await _hub.RunSceneAsync(scene.Id);
            scene.Status = result.Success
                ? $"已执行 · {result.Channel?.ToString() ?? "云端"}"
                : string.IsNullOrEmpty(result.Message) ? "执行失败" : result.Message!;
            App.Current.Notify(result.Success ? $"已执行场景「{scene.Name}」" : $"场景「{scene.Name}」执行失败",
                error: !result.Success);
        }
        catch (Exception ex)
        {
            scene.Status = ex.Message;
            App.Current.Notify($"场景「{scene.Name}」执行失败：{ex.Message}", error: true);
        }
        finally
        {
            scene.Running = false;
        }
    }

    /// <summary>订阅设备事件（窗口每次显示时调用，重复调用不会重复订阅）。</summary>
    public void Attach()
    {
        if (_attached)
        {
            return;
        }

        _hub.ValueChanged += OnValueChanged;
        _hub.OnlineChanged += OnOnlineChanged;
        _attached = true;
    }

    /// <summary>摘掉事件订阅。</summary>
    public void Detach()
    {
        if (!_attached)
        {
            return;
        }

        _hub.ValueChanged -= OnValueChanged;
        _hub.OnlineChanged -= OnOnlineChanged;
        _attached = false;
    }

    private void BuildDevices()
    {
        var snapshot = _hub.Devices;
        var pinned = _settings.BoardDeviceIds;
        var picked = new List<MiHome.Cloud.Models.DeviceInfo>();

        if (pinned.Count > 0)
        {
            foreach (var did in pinned)
            {
                var info = snapshot.FirstOrDefault(d => string.Equals(d.Did, did, StringComparison.Ordinal));
                if (info is not null)
                {
                    picked.Add(info);
                }
            }
        }
        else
        {
            picked = snapshot
                .Where(d => !string.IsNullOrEmpty(d.Did) && d.IsOnline != false)
                .Where(d => _hub.FindSpec(d.Did!) is not null)
                .Where(d => ScheduleService.FindPowerProperty(_hub.FindSpec(d.Did!)!) is not null)
                .OrderBy(DeviceHub.RoomOf, StringComparer.CurrentCulture)
                .ThenBy(_hub.DisplayName, StringComparer.CurrentCulture)
                .Take(12)
                .ToList();
        }

        Devices.Clear();
        foreach (var info in picked)
        {
            var tile = new DeviceTileViewModel
            {
                Did = info.Did!,
                ToggleHandler = ToggleAsync,
            };
            UpdateTile(tile, info);
            Devices.Add(tile);
        }

        _isEmpty = Devices.Count == 0 && Scenes.Count == 0;
        OnPropertyChanged(nameof(EmptyVisibility));
    }

    private async Task LoadScenesAsync(bool force)
    {
        try
        {
            var scenes = await _hub.GetScenesAsync(force);
            Scenes.Clear();
            foreach (var scene in scenes.Take(12))
            {
                Scenes.Add(new SceneTileViewModel
                {
                    Id = scene.Id,
                    Name = string.IsNullOrWhiteSpace(scene.Name) ? scene.Id : scene.Name!,
                    HomeName = _hub.HomeName(scene.HomeId) ?? string.Empty,
                    Local = scene.Local,
                });
            }
        }
        catch (Exception ex)
        {
            Status = $"读取场景失败：{ex.Message}";
        }

        _isEmpty = Devices.Count == 0 && Scenes.Count == 0;
        OnPropertyChanged(nameof(EmptyVisibility));
    }

    private void UpdateTile(DeviceTileViewModel tile, MiHome.Cloud.Models.DeviceInfo? info = null)
    {
        info ??= _hub.Devices.FirstOrDefault(d => string.Equals(d.Did, tile.Did, StringComparison.Ordinal));
        if (info is null)
        {
            return;
        }

        var spec = _hub.FindSpec(tile.Did);
        var values = _hub.Snapshot(tile.Did);
        var power = spec is null ? null : ScheduleService.FindPowerProperty(spec);

        tile.Name = _hub.DisplayName(info);
        tile.Room = DeviceHub.RoomOf(info);
        tile.Online = info.IsOnline != false;
        tile.HasSpec = spec is not null;
        tile.HasToggle = power is not null && info.IsOnline != false;
        tile.Subtitle = BuildSubtitle(spec, values);

        if (power is not null)
        {
            var key = DeviceHub.PropertyKey(power.Service.Iid, power.Iid);
            if (values.TryGetValue(key, out var value))
            {
                tile.SyncIsOn(ControlFormatter.AsBool(value));
            }
        }
    }

    private static string BuildSubtitle(MiotSpec? spec, Dictionary<string, object?> values)
    {
        if (spec is null)
        {
            return "无规格";
        }

        var picks = spec.Properties
            .Where(p => p.Service.Iid != 1 && p.Readable && p.Format is MiotFormat.Int or MiotFormat.UInt or MiotFormat.Float)
            .OrderByDescending(p => p.Unit is "celsius" or "percentage" ? 1 : 0)
            .ThenBy(p => p.Service.Iid)
            .ThenBy(p => p.Iid)
            .Take(2);

        var parts = new List<string>();
        foreach (var property in picks)
        {
            var key = DeviceHub.PropertyKey(property.Service.Iid, property.Iid);
            if (values.TryGetValue(key, out var value) && value is not null)
            {
                parts.Add(ControlFormatter.Compose(property, value));
            }
        }

        return parts.Count == 0 ? "—" : string.Join(" · ", parts);
    }

    private async Task ToggleAsync(DeviceTileViewModel tile, bool value)
    {
        var info = _hub.Devices.FirstOrDefault(d => string.Equals(d.Did, tile.Did, StringComparison.Ordinal));
        if (info is null)
        {
            return;
        }

        try
        {
            var spec = _hub.FindSpec(tile.Did) ?? await _hub.LoadSpecAsync(info);
            var power = spec is null ? null : ScheduleService.FindPowerProperty(spec);
            if (power is null)
            {
                tile.SyncIsOn(!value);
                App.Current.Notify("这台设备没有可写的开关属性", error: true);
                return;
            }

            var result = await _hub.SetPropertyAsync(tile.Did, power, value);
            if (result.Code is not (0 or 1))
            {
                tile.SyncIsOn(!value);
                App.Current.Notify($"操作失败：{tile.Name} 返回 code={result.Code}", error: true);
            }
        }
        catch (Exception ex)
        {
            tile.SyncIsOn(!value);
            App.Current.Notify($"操作失败：{ex.Message}", error: true);
        }
    }

    private void OnValueChanged(object? sender, DeviceValueEventArgs e)
    {
        _dispatcher.TryEnqueue(() =>
        {
            var tile = Devices.FirstOrDefault(d => string.Equals(d.Did, e.Did, StringComparison.Ordinal));
            if (tile is null)
            {
                return;
            }

            var spec = _hub.FindSpec(e.Did);
            if (spec is null)
            {
                return;
            }

            tile.Subtitle = BuildSubtitle(spec, _hub.Snapshot(e.Did));

            var power = ScheduleService.FindPowerProperty(spec);
            if (power is not null && power.Service.Iid == e.Siid && power.Iid == e.Piid)
            {
                tile.SyncIsOn(ControlFormatter.AsBool(e.Value));
            }
        });
    }

    private void OnOnlineChanged(object? sender, (string Did, bool Online) e)
    {
        _dispatcher.TryEnqueue(() =>
        {
            var tile = Devices.FirstOrDefault(d => string.Equals(d.Did, e.Did, StringComparison.Ordinal));
            if (tile is null)
            {
                return;
            }

            tile.Online = e.Online;
            tile.HasToggle = e.Online && _hub.FindSpec(e.Did) is not null;
            Status = e.Online ? $"{tile.Name} 上线" : $"{tile.Name} 离线";
        });
    }
}
