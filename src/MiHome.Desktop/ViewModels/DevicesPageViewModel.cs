using System.Collections.ObjectModel;
using MiHome.Cloud.Models;
using MiHome.Desktop.Infrastructure;
using MiHome.Desktop.Services;
using MiHome.Spec;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace MiHome.Desktop.ViewModels;

/// <summary>设备卡片。</summary>
public sealed class DeviceTileViewModel : ObservableObject
{
    private bool _isOn;
    private bool _syncing;
    private string _subtitle = "—";
    private bool _online;
    private bool _hasSpec;
    private bool _hasToggle;
    private string? _channel;

    /// <summary>设备 id。</summary>
    public required string Did { get; init; }

    /// <summary>显示名（自定义名称优先）。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>房间名。</summary>
    public string Room { get; set; } = string.Empty;

    /// <summary>型号。</summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>是否在线。</summary>
    public bool Online
    {
        get => _online;
        set
        {
            if (Set(ref _online, value))
            {
                Raise(nameof(StatusText));
                Raise(nameof(OnlineOpacity));
            }
        }
    }

    /// <summary>卡片副标题：温度、湿度、功率这类主数值。</summary>
    public string Subtitle
    {
        get => _subtitle;
        set => Set(ref _subtitle, value);
    }

    /// <summary>在线状态文案。</summary>
    public string StatusText => Online ? "在线" : "离线";

    /// <summary>离线时卡片整体压暗（在线状态用透明度表达，避免额外画刷资源）。</summary>
    public double OnlineOpacity => Online ? 1 : 0.45;

    /// <summary>是否有可用的规格（没有规格就没有控制面板）。</summary>
    public bool HasSpec
    {
        get => _hasSpec;
        set
        {
            if (Set(ref _hasSpec, value))
            {
                Raise(nameof(ToggleVisibility));
            }
        }
    }

    /// <summary>是否能在卡片上直接开关。</summary>
    public bool HasToggle
    {
        get => _hasToggle;
        set
        {
            if (Set(ref _hasToggle, value))
            {
                Raise(nameof(ToggleVisibility));
            }
        }
    }

    /// <summary>开关的可见性（没有开关属性或设备离线时隐藏）。</summary>
    public Visibility ToggleVisibility => HasToggle ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>走的是哪条通道（局域网 / 云），只在详情页显示。</summary>
    public string? Channel
    {
        get => _channel;
        set => Set(ref _channel, value);
    }

    /// <summary>开关状态（双向绑定）。</summary>
    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (!Set(ref _isOn, value) || _syncing)
            {
                return;
            }

            if (ToggleHandler is not null)
            {
                _ = ToggleHandler(this, value);
            }
        }
    }

    /// <summary>开关回调（由页面注入）。</summary>
    public Func<DeviceTileViewModel, bool, Task>? ToggleHandler { get; set; }

    /// <summary>从推送/刷新写入开关状态，不触发写回。</summary>
    public void SyncIsOn(bool value)
    {
        _syncing = true;
        try
        {
            IsOn = value;
        }
        finally
        {
            _syncing = false;
        }
    }
}

/// <summary>按房间分组的一组卡片。</summary>
public sealed class RoomGroupViewModel
{
    /// <summary>分组标题。</summary>
    public required string Name { get; init; }

    /// <summary>组内设备。</summary>
    public ObservableCollection<DeviceTileViewModel> Devices { get; } = new();

    /// <summary>卡片数量文案。</summary>
    public string CountText => $"{Devices.Count} 台";
}

/// <summary>设备列表页的视图模型。</summary>
public sealed class DevicesPageViewModel : ObservableObject
{
    private readonly DeviceHub _hub;
    private readonly AppSettings _settings;
    private readonly DispatcherQueue _dispatcher;
    private readonly Dictionary<string, DeviceTileViewModel> _tiles = new(StringComparer.Ordinal);

    private string _selectedRoom = AllRooms;
    private string _searchText = string.Empty;
    private bool _isBusy;
    private string _status = "正在读取设备…";
    private bool _isEmpty;

    private const string AllRooms = "全部房间";

    /// <summary>创建设备页视图模型。</summary>
    public DevicesPageViewModel(DeviceHub hub, AppSettings settings, DispatcherQueue dispatcher)
    {
        _hub = hub;
        _settings = settings;
        _dispatcher = dispatcher;

        _hub.ValueChanged += OnValueChanged;
        _hub.OnlineChanged += OnOnlineChanged;
    }

    /// <summary>房间分组。</summary>
    public ObservableCollection<RoomGroupViewModel> Groups { get; } = new();

    /// <summary>房间筛选项。</summary>
    public ObservableCollection<string> Rooms { get; } = new() { AllRooms };

    /// <summary>当前房间筛选。</summary>
    public string SelectedRoom
    {
        get => _selectedRoom;
        set
        {
            if (!Set(ref _selectedRoom, value))
            {
                return;
            }

            // 记住上次停留的房间：下次启动直接落在这里
            _settings.LastRoom = value == AllRooms ? null : value;
            SettingsStore.Save(_settings);
            Rebuild();
        }
    }

    /// <summary>搜索关键字。</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value ?? string.Empty))
            {
                Rebuild();
            }
        }
    }

    /// <summary>是否正在加载。</summary>
    public bool IsBusy
    {
        get => _isBusy;
        set => Set(ref _isBusy, value);
    }

    /// <summary>状态行文案。</summary>
    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    /// <summary>列表为空时显示空状态。</summary>
    public bool IsEmpty
    {
        get => _isEmpty;
        set
        {
            if (Set(ref _isEmpty, value))
            {
                Raise(nameof(EmptyVisibility));
            }
        }
    }

    /// <summary>空状态的可见性。</summary>
    public Visibility EmptyVisibility => IsEmpty ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>设备总数（用于标题）。</summary>
    public int TotalCount => _hub.Devices.Count;

    /// <summary>加载设备目录并刷新一轮数值。</summary>
    public async Task LoadAsync(bool force)
    {
        IsBusy = true;
        Status = "正在读取设备…";

        try
        {
            await _hub.EnsureLoadedAsync(force);
            var devices = _hub.Devices;

            if (devices.Count == 0)
            {
                Status = _hub.HasCredentials ? "这个账号下还没有设备" : "还没有登录";
                IsEmpty = true;
                return;
            }

            SyncRooms();

            // 恢复上次的房间筛选（漂移掉就退回全部）
            if (_selectedRoom == AllRooms
                && _settings.LastRoom is { Length: > 0 } lastRoom
                && Rooms.Contains(lastRoom))
            {
                _selectedRoom = lastRoom;
                Raise(nameof(SelectedRoom));
            }

            // 首屏只刷在线设备，避免一次性打出几十个请求
            var targets = devices
                .Where(d => d.IsOnline != false && !string.IsNullOrEmpty(d.Did))
                .Select(d => d.Did!)
                .Take(40)
                .ToList();

            Rebuild();
            Status = $"共 {devices.Count} 台设备，正在刷新状态…";

            await _hub.ReadValuesAsync(targets);
            Rebuild();
            Status = $"共 {devices.Count} 台设备 · {DateTime.Now:HH:mm:ss} 已刷新";
        }
        catch (Exception ex)
        {
            Status = $"读取设备失败：{ex.Message}";
            IsEmpty = Groups.Count == 0;
            App.Current.Notify(Status, error: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>只刷新数值（定时刷新调用）。</summary>
    public async Task RefreshValuesAsync()
    {
        var targets = _hub.Devices
            .Where(d => d.IsOnline != false && !string.IsNullOrEmpty(d.Did))
            .Select(d => d.Did!)
            .Take(40)
            .ToList();

        if (targets.Count == 0)
        {
            return;
        }

        try
        {
            await _hub.ReadValuesAsync(targets);
            Rebuild();
            Status = $"共 {_hub.Devices.Count} 台设备 · {DateTime.Now:HH:mm:ss} 已刷新";
        }
        catch (Exception ex)
        {
            Status = $"刷新失败：{ex.Message}";
        }
    }

    /// <summary>页面离开时摘掉事件订阅，避免多次进页面后重复回调。</summary>
    public void Detach()
    {
        _hub.ValueChanged -= OnValueChanged;
        _hub.OnlineChanged -= OnOnlineChanged;
    }

    private void SyncRooms()
    {
        var rooms = _hub.Devices
            .Select(DeviceHub.RoomOf)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.CurrentCulture)
            .ToList();

        var current = Rooms.ToList();
        var expected = new List<string> { AllRooms };
        expected.AddRange(rooms);

        if (current.SequenceEqual(expected))
        {
            return;
        }

        Rooms.Clear();
        foreach (var room in expected)
        {
            Rooms.Add(room);
        }

        if (!Rooms.Contains(_selectedRoom))
        {
            _selectedRoom = AllRooms;
            Raise(nameof(SelectedRoom));
        }
    }

    private void Rebuild()
    {
        var keyword = _searchText.Trim();
        var multiHome = _hub.Homes.Count > 1;

        var devices = _hub.Devices
            .Where(d => !string.IsNullOrEmpty(d.Did))
            .Where(d => !_settings.HideOffline || d.IsOnline != false)
            .Where(d => !_settings.HideUncontrollable || _hub.FindSpec(d.Did!) is not null)
            .Where(d => _selectedRoom == AllRooms || string.Equals(DeviceHub.RoomOf(d), _selectedRoom, StringComparison.Ordinal));

        var list = devices.ToList();
        if (keyword.Length > 0)
        {
            list = list
                .Where(d => _hub.DisplayName(d).Contains(keyword, StringComparison.CurrentCultureIgnoreCase)
                            || (d.Model ?? string.Empty).Contains(keyword, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        Groups.Clear();

        foreach (var group in list
                     .GroupBy(DeviceHub.RoomOf)
                     .OrderBy(g => g.Key, StringComparer.CurrentCulture))
        {
            var roomName = group.Key;
            var homeName = multiHome ? _hub.HomeName(group.First().HomeId) : null;
            var model = new RoomGroupViewModel
            {
                Name = string.IsNullOrEmpty(homeName) ? roomName : $"{homeName} · {roomName}",
            };

            foreach (var info in group.OrderBy(d => _hub.DisplayName(d), StringComparer.CurrentCulture))
            {
                model.Devices.Add(GetOrCreateTile(info));
            }

            Groups.Add(model);
        }

        IsEmpty = Groups.Count == 0;

        if (IsEmpty)
        {
            Status = keyword.Length > 0 ? "没有匹配的设备" : _settings.HideOffline ? "没有在线设备（可在设置里显示离线设备）" : "没有设备";
        }
    }

    private DeviceTileViewModel GetOrCreateTile(DeviceInfo info)
    {
        var did = info.Did!;
        if (!_tiles.TryGetValue(did, out var tile))
        {
            tile = new DeviceTileViewModel
            {
                Did = did,
                ToggleHandler = ToggleAsync,
            };
            _tiles[did] = tile;
        }

        var spec = _hub.FindSpec(did);
        var values = _hub.Snapshot(did);
        var power = spec is null ? null : ScheduleService.FindPowerProperty(spec);

        tile.Name = _hub.DisplayName(info);
        tile.Room = DeviceHub.RoomOf(info);
        tile.Model = info.Model ?? string.Empty;
        tile.Online = info.IsOnline != false;
        tile.HasSpec = spec is not null;
        tile.HasToggle = power is not null && info.IsOnline != false;
        tile.Channel = _hub.ChannelOf(did);
        tile.Subtitle = BuildSubtitle(did, spec, values);

        if (power is not null)
        {
            var key = DeviceHub.PropertyKey(power.Service.Iid, power.Iid);
            if (values.TryGetValue(key, out var value))
            {
                tile.SyncIsOn(ControlFormatter.AsBool(value));
            }
        }

        return tile;
    }

    /// <summary>副标题：用户挑过的属性优先，其次温湿度，最后第一个可读数值。</summary>
    private string BuildSubtitle(string did, MiotSpec? spec, Dictionary<string, object?> values)
    {
        if (spec is null)
        {
            return "无规格 · 只能改名";
        }

        if (_settings.CardMetrics.TryGetValue(did, out var picked) && picked.Count > 0)
        {
            var chosen = new List<string>();
            foreach (var key in picked)
            {
                var property = spec.Properties.FirstOrDefault(p => DeviceHub.PropertyKey(p.Service.Iid, p.Iid) == key);
                if (property is null)
                {
                    continue;
                }

                if (values.TryGetValue(key, out var value) && value is not null)
                {
                    chosen.Add(ControlFormatter.Compose(property, value));
                }
            }

            if (chosen.Count > 0)
            {
                return string.Join(" · ", chosen);
            }
        }

        var readable = spec.Properties
            .Where(p => p.Service.Iid != 1 && p.Readable && p.Format is MiotFormat.Int or MiotFormat.UInt or MiotFormat.Float)
            .ToList();

        var picks = readable
            .OrderByDescending(p => p.Unit is "celsius" or "percentage" ? 1 : 0)
            .ThenBy(p => p.Service.Iid)
            .ThenBy(p => p.Iid)
            .Take(2)
            .ToList();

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

    /// <summary>卡片上的开关：写失败要把状态拨回去。</summary>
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
            if (!_tiles.TryGetValue(e.Did, out var tile))
            {
                return;
            }

            var spec = _hub.FindSpec(e.Did);
            if (spec is null)
            {
                return;
            }

            tile.Subtitle = BuildSubtitle(e.Did, spec, _hub.Snapshot(e.Did));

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
            if (_tiles.TryGetValue(e.Did, out var tile))
            {
                tile.Online = e.Online;
                tile.HasToggle = e.Online && _hub.FindSpec(e.Did) is not null;
            }
        });
    }
}
