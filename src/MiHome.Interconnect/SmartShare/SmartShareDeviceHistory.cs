using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiHome.Interconnect.SmartShare;

/// <summary>设备历史策略。</summary>
public sealed class DeviceHistoryOptions
{
    /// <summary>当前文件版本；版本不匹配时整体重建。</summary>
    public const int CurrentVersion = 3;

    /// <summary>每个账号最多保留的设备数（20 台）。</summary>
    public int MaxDevices { get; init; } = 20;

    /// <summary>保留窗口：4320 小时。</summary>
    public TimeSpan Retention { get; init; } = TimeSpan.FromHours(4320);
}

/// <summary>
/// 历史里的一条设备记录：实时设备快照 + 历史元数据。
/// <para>
/// 设备本身用 <see cref="SmartShareDevice"/>（电脑管家口径，<c>idhash</c> 为设备身份），
/// 最近使用时间、选中态这些历史字段单独记在条目上。
/// </para>
/// </summary>
public sealed record SmartShareDeviceHistoryEntry
{
    /// <summary>设备快照。</summary>
    public SmartShareDevice Device { get; init; } = new();

    /// <summary>最近一次出现时间（Unix 毫秒）。</summary>
    public long? LastSeenAt { get; init; }

    /// <summary>是否是该账号当前选中的设备（历史只保留一个选中项）。</summary>
    public bool Selected { get; init; }
}

/// <summary>历史文件根对象。</summary>
public sealed class SmartShareDeviceHistoryFile
{
    public int Version { get; set; } = DeviceHistoryOptions.CurrentVersion;

    public Dictionary<string, List<SmartShareDeviceHistoryEntry>> Accounts { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// 设备历史存储：单文件、每账号最多 20 台、4320 小时过期、原子写。
/// <para>
/// 设备身份用电脑管家口径的 <c>idhash</c>；电脑管家没有「删除设备记录」的 RPC，
/// 所以「移除设备」= 断开连接（<c>connection.disconnectDevice</c>）+ 这里删掉本地记录。
/// </para>
/// </summary>
public sealed class SmartShareDeviceHistoryStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    private readonly string _filePath;
    private readonly DeviceHistoryOptions _options;
    private readonly object _gate = new();

    private SmartShareDeviceHistoryFile? _data;

    public SmartShareDeviceHistoryStore(string filePath, DeviceHistoryOptions? options = null)
    {
        _filePath = filePath;
        _options = options ?? new DeviceHistoryOptions();
    }

    public string FilePath => _filePath;

    /// <summary>读取某账号的历史设备（按最近出现时间倒序，最多 20 台）。</summary>
    public IReadOnlyList<SmartShareDeviceHistoryEntry> Get(string accountId, DateTimeOffset? now = null)
    {
        lock (_gate)
        {
            var data = ReadLocked();
            var raw = data.Accounts.TryGetValue(accountId, out var list) ? list : [];
            var cutoff = (now ?? DateTimeOffset.UtcNow).Add(-_options.Retention).ToUnixTimeMilliseconds();

            var filtered = raw
                .Where(entry => entry.LastSeenAt is { } seen && seen >= cutoff)
                .ToList();

            if (filtered.Count != raw.Count)
            {
                data.Accounts[accountId] = filtered;
                WriteLocked();
            }

            return Trim(filtered);
        }
    }

    /// <summary>把实时设备并入历史（同 id 合并，保留缺失的名称等字段）。</summary>
    public void Upsert(string accountId, IEnumerable<SmartShareDevice> liveDevices, DateTimeOffset? now = null)
    {
        var live = liveDevices
            .Where(device => !string.IsNullOrEmpty(device.IdHash))
            .ToList();
        if (live.Count == 0)
        {
            return;
        }

        lock (_gate)
        {
            var data = ReadLocked();
            var merged = new Dictionary<string, SmartShareDeviceHistoryEntry>(StringComparer.Ordinal);
            if (data.Accounts.TryGetValue(accountId, out var existing))
            {
                foreach (var entry in existing)
                {
                    merged[entry.Device.IdHash] = entry;
                }
            }

            var selectedHistoryId = existing?.FirstOrDefault(entry => entry.Selected)?.Device.IdHash;

            foreach (var device in live)
            {
                merged.TryGetValue(device.IdHash, out var previous);

                var isSelected = selectedHistoryId is not null
                    ? device.IdHash == selectedHistoryId
                    : previous?.Selected ?? false;

                merged[device.IdHash] = new SmartShareDeviceHistoryEntry
                {
                    Device = device with
                    {
                        // 实时列表里名字可能为空，回填历史里记住的名字
                        Name = string.IsNullOrWhiteSpace(device.Name) && previous is not null
                            ? previous.Device.Name
                            : device.Name,
                        ModelName = string.IsNullOrWhiteSpace(device.ModelName) && previous is not null
                            ? previous.Device.ModelName
                            : device.ModelName,
                    },
                    LastSeenAt = (now ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds(),
                    Selected = isSelected,
                };
            }

            data.Accounts[accountId] = Trim(merged.Values);
            WriteLocked();
        }
    }

    /// <summary>记录当前选中设备（历史只保留一个选中项）。</summary>
    public void Select(string accountId, string deviceId)
    {
        lock (_gate)
        {
            var data = ReadLocked();
            if (!data.Accounts.TryGetValue(accountId, out var list) || !list.Any(entry => entry.Device.IdHash == deviceId))
            {
                return;
            }

            data.Accounts[accountId] = list
                .Select(entry => entry with { Selected = entry.Device.IdHash == deviceId })
                .ToList();
            WriteLocked();
        }
    }

    /// <summary>删除某台设备的本地历史记录（配合断开连接实现「移除设备」）。</summary>
    public void Remove(string accountId, string deviceId)
    {
        lock (_gate)
        {
            var data = ReadLocked();
            if (!data.Accounts.TryGetValue(accountId, out var list))
            {
                return;
            }

            var filtered = list.Where(entry => entry.Device.IdHash != deviceId).ToList();
            if (filtered.Count == list.Count)
            {
                return;
            }

            data.Accounts[accountId] = filtered;
            WriteLocked();
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            var data = ReadLocked();
            if (data.Accounts.Count == 0)
            {
                return;
            }

            data.Accounts.Clear();
            WriteLocked();
        }
    }

    private List<SmartShareDeviceHistoryEntry> Trim(IEnumerable<SmartShareDeviceHistoryEntry> entries)
        => entries
            .OrderByDescending(entry => entry.LastSeenAt ?? 0)
            .ThenBy(entry => entry.Device.IdHash, StringComparer.Ordinal)
            .Take(_options.MaxDevices)
            .ToList();

    private SmartShareDeviceHistoryFile ReadLocked()
    {
        if (_data is not null)
        {
            return _data;
        }

        try
        {
            if (File.Exists(_filePath))
            {
                var text = File.ReadAllText(_filePath);
                var parsed = JsonSerializer.Deserialize<SmartShareDeviceHistoryFile>(text, SerializerOptions);
                if (parsed is { Version: DeviceHistoryOptions.CurrentVersion, Accounts: not null })
                {
                    _data = parsed;
                    return _data;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // 读失败按空历史处理
        }

        _data = new SmartShareDeviceHistoryFile();
        return _data;
    }

    private void WriteLocked()
    {
        if (_data is null)
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // 先写临时文件再改名，避免半截文件
            var temp = _filePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_data, SerializerOptions));
            File.Move(temp, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 持久化失败不影响内存中的历史
        }
    }
}
