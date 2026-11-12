using System.Collections.ObjectModel;
using MiHome.Cloud.Models;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Spec;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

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
    private ImageSource? _icon;
    private string _glyph = DeviceGlyphs.Default;

    /// <summary>设备 id。</summary>
    public required string Did { get; init; }

    /// <summary>显示名（自定义名称优先）。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>房间名。</summary>
    public string Room { get; set; } = string.Empty;

    /// <summary>型号。</summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>产品图标（本地缓存的 PNG）；拿不到时为 <c>null</c>，卡片回退到占位图形。</summary>
    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            if (SetProperty(ref _icon, value))
            {
                OnPropertyChanged(nameof(IconVisibility));
                OnPropertyChanged(nameof(PlaceholderVisibility));
            }
        }
    }

    /// <summary>产品图标的可见性。</summary>
    public Visibility IconVisibility => _icon is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>没拿到产品图时的品类图标字形（灯 / 插座 / 传感器…）。</summary>
    public string Glyph
    {
        get => _glyph;
        set => SetProperty(ref _glyph, value);
    }

    /// <summary>没拿到图标时显示的占位图形。</summary>
    public Visibility PlaceholderVisibility => _icon is null ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>是否在线。</summary>
    public bool Online
    {
        get => _online;
        set
        {
            if (SetProperty(ref _online, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(OnlineOpacity));
            }
        }
    }

    /// <summary>卡片副标题：温度、湿度、功率这类主数值。</summary>
    public string Subtitle
    {
        get => _subtitle;
        set => SetProperty(ref _subtitle, value);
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
            if (SetProperty(ref _hasSpec, value))
            {
                OnPropertyChanged(nameof(ToggleVisibility));
            }
        }
    }

    /// <summary>是否能在卡片上直接开关。</summary>
    public bool HasToggle
    {
        get => _hasToggle;
        set
        {
            if (SetProperty(ref _hasToggle, value))
            {
                OnPropertyChanged(nameof(ToggleVisibility));
            }
        }
    }

    /// <summary>开关的可见性（没有开关属性或设备离线时隐藏）。</summary>
    public Visibility ToggleVisibility => HasToggle ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>走的是哪条通道（中枢网关 / 云），只在详情页显示。</summary>
    public string? Channel
    {
        get => _channel;
        set => SetProperty(ref _channel, value);
    }

    /// <summary>开关状态（双向绑定）。</summary>
    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (!SetProperty(ref _isOn, value) || _syncing)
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

/// <summary>房间标签（顶部可拖拽排序的一枚 chip）。</summary>
public sealed class RoomTagViewModel : ObservableObject
{
    private bool _isSelected;

    /// <summary>房间名。</summary>
    public required string Name { get; init; }

    /// <summary>是否当前选中。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>值没变时也通知一次，用来把被点掉的 ToggleButton 拨回选中态。</summary>
    public void NotifySelectionChanged() => OnPropertyChanged(nameof(IsSelected));
}

/// <summary>设备列表页的视图模型。</summary>
public sealed class DevicesPageViewModel : ObservableObject
{
    private readonly DeviceHub _hub;
    private readonly AppSettings _settings;
    private readonly DispatcherQueue _dispatcher;
    private readonly Dictionary<string, DeviceTileViewModel> _tiles = new(StringComparer.Ordinal);
    private readonly DeviceIconService _icons;

    private string _selectedRoom = AllRooms;
    private string _searchText = string.Empty;
    private bool _isBusy;
    private string _status = "正在读取设备…";
    private bool _isEmpty;
    private List<DeviceInfo> _visibleSubset = new();

    private string _temperatureText = string.Empty;
    private string _humidityText = string.Empty;
    private string _activeText = string.Empty;
    private string _consumableText = string.Empty;

    private const string AllRooms = "全部房间";

    /// <summary>创建设备页视图模型。</summary>
    public DevicesPageViewModel(DeviceHub hub, AppSettings settings, DispatcherQueue dispatcher)
    {
        _hub = hub;
        _settings = settings;
        _dispatcher = dispatcher;
        _icons = new DeviceIconService(hub.Api);

        _hub.ValueChanged += OnValueChanged;
        _hub.OnlineChanged += OnOnlineChanged;
    }

    /// <summary>房间分组。</summary>
    public ObservableCollection<RoomGroupViewModel> Groups { get; } = new();

    /// <summary>房间筛选项。</summary>
    public ObservableCollection<string> Rooms { get; } = new() { AllRooms };

    /// <summary>顶部房间标签（可拖拽排序）。</summary>
    public ObservableCollection<RoomTagViewModel> RoomTags { get; } = new();

    /// <summary>「全部房间」是否选中。</summary>
    public bool IsAllRoomsSelected => _selectedRoom == AllRooms;

    /// <summary>温度胶囊文案。</summary>
    public string TemperatureText
    {
        get => _temperatureText;
        private set
        {
            if (SetProperty(ref _temperatureText, value))
            {
                OnPropertyChanged(nameof(TemperatureVisibility));
            }
        }
    }

    /// <summary>湿度胶囊文案。</summary>
    public string HumidityText
    {
        get => _humidityText;
        private set
        {
            if (SetProperty(ref _humidityText, value))
            {
                OnPropertyChanged(nameof(HumidityVisibility));
            }
        }
    }

    /// <summary>开启设备数文案。</summary>
    public string ActiveText
    {
        get => _activeText;
        private set
        {
            if (SetProperty(ref _activeText, value))
            {
                OnPropertyChanged(nameof(ActiveVisibility));
            }
        }
    }

    /// <summary>耗材不足文案。</summary>
    public string ConsumableText
    {
        get => _consumableText;
        private set
        {
            if (SetProperty(ref _consumableText, value))
            {
                OnPropertyChanged(nameof(ConsumableVisibility));
            }
        }
    }

    /// <summary>温度胶囊可见性。</summary>
    public Visibility TemperatureVisibility => string.IsNullOrEmpty(TemperatureText) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>湿度胶囊可见性。</summary>
    public Visibility HumidityVisibility => string.IsNullOrEmpty(HumidityText) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>开启数胶囊可见性。</summary>
    public Visibility ActiveVisibility => string.IsNullOrEmpty(ActiveText) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>耗材胶囊可见性。</summary>
    public Visibility ConsumableVisibility => string.IsNullOrEmpty(ConsumableText) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>当前房间筛选。</summary>
    public string SelectedRoom
    {
        get => _selectedRoom;
        set
        {
            if (!SetProperty(ref _selectedRoom, value))
            {
                return;
            }

            // 记住上次停留的房间：下次启动直接落在这里
            _settings.LastRoom = value == AllRooms ? null : value;
            SettingsStore.Save(_settings);
            OnPropertyChanged(nameof(IsAllRoomsSelected));
            SyncTagSelection();
            Rebuild();
        }
    }

    /// <summary>选中某个房间标签。</summary>
    public void SelectRoom(string room)
    {
        var target = string.IsNullOrEmpty(room) ? AllRooms : room;
        if (string.Equals(target, _selectedRoom, StringComparison.Ordinal))
        {
            // 再点一次已选中的标签会把它自己拨掉，这里把选中态通知回去
            SyncTagSelection(forceNotify: true);
            return;
        }

        SelectedRoom = target;
    }

    /// <summary>选中「全部房间」。</summary>
    public void SelectAllRooms()
    {
        if (_selectedRoom == AllRooms)
        {
            OnPropertyChanged(nameof(IsAllRoomsSelected));
            SyncTagSelection(forceNotify: true);
            return;
        }

        SelectedRoom = AllRooms;
    }

    /// <summary>把当前标签顺序写回设置（拖拽排序后调用）。</summary>
    public void SaveRoomOrder()
    {
        _settings.RoomOrder = RoomTags.Select(tag => tag.Name).ToList();
        SettingsStore.Save(_settings);
        Rebuild();
    }

    /// <summary>恢复房间名称顺序。</summary>
    public void ResetRoomOrder()
    {
        _settings.RoomOrder = new List<string>();
        SettingsStore.Save(_settings);
        SyncRooms();
        Rebuild();
    }

    /// <summary>当前房间标签顺序快照（设置页展示用）。</summary>
    public IReadOnlyList<string> OrderedRooms => RoomTags.Select(tag => tag.Name).ToList();

    /// <summary>搜索关键字。</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                Rebuild();
            }
        }
    }

    /// <summary>是否正在加载。</summary>
    public bool IsBusy
    {
        get => _isBusy;
        set => SetProperty(ref _isBusy, value);
    }

    /// <summary>状态行文案。</summary>
    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    /// <summary>列表为空时显示空状态。</summary>
    public bool IsEmpty
    {
        get => _isEmpty;
        set
        {
            if (SetProperty(ref _isEmpty, value))
            {
                OnPropertyChanged(nameof(EmptyVisibility));
            }
        }
    }

    /// <summary>空状态的可见性。</summary>
    public Visibility EmptyVisibility => IsEmpty ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>空态里的「扫码登录」只在没有凭据时露出。</summary>
    public Visibility SignInVisibility
        => _hub.HasCredentials ? Visibility.Collapsed : Visibility.Visible;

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
                OnPropertyChanged(nameof(SignInVisibility));
                return;
            }

            SyncRooms();

            // 启动时优先用「默认房间」，没有配置再沿用上次停留的房间
            var startupRoom = _settings.DefaultRoom is { Length: > 0 } configured ? configured : _settings.LastRoom;
            if (_selectedRoom == AllRooms && startupRoom is { Length: > 0 } && Rooms.Contains(startupRoom))
            {
                _selectedRoom = startupRoom;
                OnPropertyChanged(nameof(SelectedRoom));
                OnPropertyChanged(nameof(IsAllRoomsSelected));
                SyncTagSelection();
            }

            // 首屏只刷在线设备，避免一次性打出几十个请求
            var targets = devices
                .Where(d => d.IsOnline != false && !string.IsNullOrEmpty(d.Did))
                .Select(d => d.Did!)
                .Take(40)
                .ToList();

            Rebuild();

            // 图标走本地缓存，第一屏先出卡片再补图标，不等网络
            _ = LoadIconsAsync();
            Status = $"共 {devices.Count} 台设备，正在刷新状态…";

            await _hub.ReadValuesAsync(targets);
            Rebuild();
            Status = $"共 {devices.Count} 台设备 · {DateTime.Now:HH:mm:ss} 已刷新";
            _ = RefreshConsumablesAsync();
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
            _ = RefreshConsumablesAsync();
        }
        catch (Exception ex)
        {
            Status = $"刷新失败：{ex.Message}";
        }
    }

    /// <summary>按型号补设备图标：只对没缓存的型号拉一次，失败不影响列表。</summary>
    private async Task LoadIconsAsync()
    {
        var models = _hub.Devices
            .Where(d => !string.IsNullOrEmpty(d.Model) && !string.IsNullOrEmpty(d.Did))
            .Select(d => d.Model!)
            .Distinct(StringComparer.Ordinal)
            .Take(40)
            .ToList();

        if (models.Count == 0)
        {
            return;
        }

        using var gate = new SemaphoreSlim(4, 4);
        await Task.WhenAll(models.Select(async model =>
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var path = await _icons.EnsureAsync(model).ConfigureAwait(false);
                if (path is null)
                {
                    return;
                }

                // BitmapImage 必须在 UI 线程创建
                _dispatcher.TryEnqueue(() =>
                {
                    var icon = CreateImage(path);
                    if (icon is null)
                    {
                        return;
                    }

                    foreach (var tile in _tiles.Values)
                    {
                        if (string.Equals(tile.Model, model, StringComparison.Ordinal))
                        {
                            tile.Icon = icon;
                        }
                    }
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // 图标只是装饰，失败就保持占位图形
            }
            finally
            {
                gate.Release();
            }
        })).ConfigureAwait(false);
    }

    private static BitmapImage? CreateImage(string path)
    {
        try
        {
            return new BitmapImage(new Uri(path));
        }
        catch (Exception ex) when (ex is UriFormatException or ArgumentException)
        {
            return null;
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
            .ToList();

        // 设置里的自定义顺序优先，没列出的房间按名称排后面
        rooms = rooms
            .OrderBy(RoomRank)
            .ThenBy(name => name, StringComparer.CurrentCulture)
            .ToList();

        var current = Rooms.ToList();
        var expected = new List<string> { AllRooms };
        expected.AddRange(rooms);

        if (!current.SequenceEqual(expected))
        {
            Rooms.Clear();
            foreach (var room in expected)
            {
                Rooms.Add(room);
            }
        }

        RoomTags.Clear();
        foreach (var room in rooms)
        {
            RoomTags.Add(new RoomTagViewModel
            {
                Name = room,
                IsSelected = string.Equals(room, _selectedRoom, StringComparison.Ordinal),
            });
        }

        if (!Rooms.Contains(_selectedRoom))
        {
            _selectedRoom = AllRooms;
            OnPropertyChanged(nameof(SelectedRoom));
            OnPropertyChanged(nameof(IsAllRoomsSelected));
            SyncTagSelection();
        }
    }

    private int RoomRank(string room)
    {
        var index = _settings.RoomOrder.IndexOf(room);
        return index >= 0 ? index : int.MaxValue;
    }

    private void SyncTagSelection(bool forceNotify = false)
    {
        foreach (var tag in RoomTags)
        {
            tag.IsSelected = string.Equals(tag.Name, _selectedRoom, StringComparison.Ordinal);
            if (forceNotify)
            {
                tag.NotifySelectionChanged();
            }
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

        _visibleSubset = list;
        Groups.Clear();

        foreach (var group in list
                     .GroupBy(DeviceHub.RoomOf)
                     .OrderBy(g => RoomRank(g.Key))
                     .ThenBy(g => g.Key, StringComparer.CurrentCulture))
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

        UpdateEnvironment();
    }

    /// <summary>顶部的温湿度 / 开启数 / 耗材不足胶囊（口径与当前筛选后的设备一致）。</summary>
    private void UpdateEnvironment()
    {
        string temperature = string.Empty;
        string humidity = string.Empty;
        var active = 0;

        foreach (var info in _visibleSubset)
        {
            var did = info.Did;
            if (string.IsNullOrEmpty(did))
            {
                continue;
            }

            var spec = _hub.FindSpec(did);
            if (spec is null)
            {
                continue;
            }

            var values = _hub.Snapshot(did);

            if (temperature.Length == 0)
            {
                temperature = FindMetric(spec, values, property => property.Name.Contains("temperature", StringComparison.OrdinalIgnoreCase));
            }

            if (humidity.Length == 0)
            {
                humidity = FindMetric(spec, values, property => property.Name.Contains("humidity", StringComparison.OrdinalIgnoreCase));
            }

            var power = ScheduleService.FindPowerProperty(spec, did);
            if (power is not null)
            {
                var key = DeviceHub.PropertyKey(power.Service.Iid, power.Iid);
                if (values.TryGetValue(key, out var value) && ControlFormatter.AsBool(value))
                {
                    active++;
                }
            }
        }

        TemperatureText = temperature;
        HumidityText = humidity;
        ActiveText = active > 0 ? $"开启 {active}" : string.Empty;

        var dids = _visibleSubset
            .Where(d => !string.IsNullOrEmpty(d.Did))
            .Select(d => d.Did!)
            .ToHashSet(StringComparer.Ordinal);

        var low = (_consumables ?? Array.Empty<ConsumableItem>()).Count(item =>
            item.Did is { Length: > 0 } did
            && dids.Contains(did)
            && DeviceHub.IsLowConsumable(item));

        ConsumableText = low > 0 ? $"耗材不足 {low}" : string.Empty;
    }

    private static string FindMetric(MiotSpec spec, Dictionary<string, object?> values, Func<MiotProperty, bool> predicate)
    {
        var property = spec.Properties.FirstOrDefault(p =>
            p.Service.Iid != 1
            && p.Readable
            && p.Format is MiotFormat.Int or MiotFormat.UInt or MiotFormat.Float
            && predicate(p));

        if (property is null)
        {
            return string.Empty;
        }

        var key = DeviceHub.PropertyKey(property.Service.Iid, property.Iid);
        return values.TryGetValue(key, out var value) && value is not null
            ? ControlFormatter.Compose(property, value)
            : string.Empty;
    }

    private IReadOnlyList<ConsumableItem>? _consumables;

    private async Task RefreshConsumablesAsync()
    {
        try
        {
            _consumables = await _hub.GetConsumablesAsync();
            _dispatcher.TryEnqueue(UpdateEnvironment);
        }
        catch (Exception)
        {
            // 耗材只是概览信息，失败时保留上一次结果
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
        var power = spec is null ? null : ScheduleService.FindPowerProperty(spec, tile.Did);

        tile.Name = _hub.DisplayName(info);
        tile.Room = DeviceHub.RoomOf(info);
        tile.Model = info.Model ?? string.Empty;
        tile.Glyph = DeviceGlyphs.Resolve(info, spec);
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
            var power = spec is null ? null : ScheduleService.FindPowerProperty(spec, tile.Did);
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

            var power = ScheduleService.FindPowerProperty(spec, e.Did);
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
