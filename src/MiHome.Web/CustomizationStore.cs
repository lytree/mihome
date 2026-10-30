using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiHome.Web;

/// <summary>单台设备的自定义信息。</summary>
public sealed class DeviceCustomization
{
    /// <summary>自定义名称（覆盖米家里的名字）。</summary>
    public string? Alias { get; set; }

    /// <summary>自定义房间（米家设备列表通常不带房间，平台侧自行归类）。</summary>
    public string? Room { get; set; }

    /// <summary>是否收藏（出现在概览页）。</summary>
    public bool Favorite { get; set; }

    /// <summary>是否在列表中隐藏。</summary>
    public bool Hidden { get; set; }

    /// <summary>手动排序权重（越小越靠前）。</summary>
    public int Order { get; set; }

    /// <summary>概览页是否展示快捷开关。</summary>
    public bool ShowOnCard { get; set; } = true;
}

/// <summary>平台级自定义配置（落地为 <c>platform.json</c>）。</summary>
public sealed class PlatformConfig
{
    public Dictionary<string, DeviceCustomization> Devices { get; set; } = new(StringComparer.Ordinal);

    /// <summary>默认房间顺序。</summary>
    public List<string> Rooms { get; set; } = new();
}

/// <summary>
/// 设备自定义配置存储：别名、房间、收藏、排序。
/// 写入采用「临时文件 + 替换」，避免进程中断留下半截 JSON。
/// </summary>
public sealed class CustomizationStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _path;
    private readonly object _gate = new();
    private PlatformConfig _config;

    public CustomizationStore(string directory)
    {
        Directory = directory;
        _path = Path.Combine(directory, "platform.json");
        _config = Load(_path);
    }

    /// <summary>数据目录。</summary>
    public string Directory { get; }

    /// <summary>配置快照。</summary>
    public PlatformConfig Snapshot
    {
        get
        {
            lock (_gate)
            {
                return _config;
            }
        }
    }

    /// <summary>取某台设备的自定义信息（不存在时返回默认值）。</summary>
    public DeviceCustomization Get(string did)
    {
        lock (_gate)
        {
            return _config.Devices.TryGetValue(did, out var item) ? item : new DeviceCustomization();
        }
    }

    /// <summary>更新某台设备的自定义信息。</summary>
    public DeviceCustomization Update(string did, Action<DeviceCustomization> mutate)
    {
        lock (_gate)
        {
            if (!_config.Devices.TryGetValue(did, out var item))
            {
                item = new DeviceCustomization();
                _config.Devices[did] = item;
            }

            mutate(item);

            if (string.IsNullOrWhiteSpace(item.Alias))
            {
                item.Alias = null;
            }

            if (string.IsNullOrWhiteSpace(item.Room))
            {
                item.Room = null;
            }
            else if (!_config.Rooms.Contains(item.Room))
            {
                _config.Rooms.Add(item.Room);
            }

            Save();
            return item;
        }
    }

    /// <summary>移除某台设备的自定义信息。</summary>
    public bool Remove(string did)
    {
        lock (_gate)
        {
            var removed = _config.Devices.Remove(did);
            if (removed)
            {
                Save();
            }

            return removed;
        }
    }

    private void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_config, JsonOptions));
            File.Move(temp, _path, overwrite: true);
        }
        catch (IOException)
        {
            // 配置写入失败不应让管理接口整体失败，下次写入会再尝试
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static PlatformConfig Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new PlatformConfig();
            }

            var config = JsonSerializer.Deserialize<PlatformConfig>(File.ReadAllText(path), JsonOptions);
            if (config is null)
            {
                return new PlatformConfig();
            }

            config.Devices = new Dictionary<string, DeviceCustomization>(
                config.Devices ?? new Dictionary<string, DeviceCustomization>(),
                StringComparer.Ordinal);
            config.Rooms ??= new List<string>();
            return config;
        }
        catch (JsonException)
        {
            return new PlatformConfig();
        }
    }
}
