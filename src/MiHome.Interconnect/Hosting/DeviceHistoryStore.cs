using System.Text.Json;
using System.Text.Json.Serialization;
using MiHome.Interconnect.Client;

namespace MiHome.Interconnect.Hosting;

/// <summary>设备历史策略（对应 deviceHistory.ts 顶部的常量）。</summary>
public sealed class DeviceHistoryOptions
{
    /// <summary>当前文件版本；版本不匹配时整体重建。</summary>
    public const int CurrentVersion = 2;

    /// <summary>每个账号最多保留的设备数（20 台）。</summary>
    public int MaxDevices { get; init; } = 20;

    /// <summary>保留窗口：4320 小时。</summary>
    public TimeSpan Retention { get; init; } = TimeSpan.FromHours(4320);

    /// <summary>是否写入并校验 interconnectEligible 位。</summary>
    public bool EnableInterconnectEligibility { get; init; }
}

/// <summary>设备身份迁移结果：历史里的旧 id / uniDid 被新的实时 id 取代。</summary>
public sealed record DeviceIdentityMigration(string FromId, string ToId, string? UniDid);

/// <summary>历史文件根对象。</summary>
public sealed class DeviceHistoryFile
{
    public int Version { get; set; } = DeviceHistoryOptions.CurrentVersion;

    public Dictionary<string, List<InterconnectDevice>> Accounts { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// 设备历史存储（移植自 packages/interconnect/src/deviceHistory.ts）：
/// 单文件、版本 2、每账号最多 20 台、4320 小时过期、uniDid 身份迁移、原子写。
/// </summary>
public sealed class DeviceHistoryStore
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

    private DeviceHistoryFile? _data;

    public DeviceHistoryStore(string filePath, DeviceHistoryOptions? options = null)
    {
        _filePath = filePath;
        _options = options ?? new DeviceHistoryOptions();
    }

    public string FilePath => _filePath;

    /// <summary>读取某账号的历史设备（按 lastSeenAt 倒序，最多 20 台）。</summary>
    public IReadOnlyList<InterconnectDevice> Get(string accountId, DateTimeOffset? now = null)
    {
        lock (_gate)
        {
            var data = ReadLocked();
            var raw = data.Accounts.TryGetValue(accountId, out var list) ? list : [];
            var cutoff = (now ?? DateTimeOffset.UtcNow).Add(-_options.Retention).ToUnixTimeMilliseconds();

            var filtered = raw
                .Where(d => (_options.EnableInterconnectEligibility && d.InterconnectEligible == true)
                    || (d.LastSeenAt is { } seen && seen >= cutoff))
                .ToList();

            if (filtered.Count != raw.Count)
            {
                data.Accounts[accountId] = filtered;
                WriteLocked();
            }

            return Trim(filtered);
        }
    }

    /// <summary>实时设备列表与历史做身份对齐，返回被迁移的条目。</summary>
    public IReadOnlyList<DeviceIdentityMigration> ReconcileIdentities(string accountId, IEnumerable<InterconnectDevice> liveDevices)
    {
        lock (_gate)
        {
            var live = liveDevices
                .Where(d => !string.IsNullOrEmpty(d.Id) && (d.Type is "phone" or "pad"))
                .ToList();
            if (live.Count == 0)
            {
                return [];
            }

            var data = ReadLocked();
            if (!data.Accounts.TryGetValue(accountId, out var history) || history.Count == 0)
            {
                return [];
            }

            var migrations = new List<DeviceIdentityMigration>();
            var liveByUniDid = live
                .Where(d => d.SameAccount && !string.IsNullOrEmpty(d.UniDid))
                .GroupBy(d => d.UniDid!, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

            var changed = false;
            var updated = new List<InterconnectDevice>(history.Count);
            foreach (var entry in history)
            {
                if (!string.IsNullOrEmpty(entry.UniDid)
                    && liveByUniDid.TryGetValue(entry.UniDid!, out var match)
                    && match.Id != entry.Id)
                {
                    changed = true;
                    migrations.Add(new DeviceIdentityMigration(entry.Id, match.Id, entry.UniDid));
                    updated.Add(entry with { Id = match.Id });
                    continue;
                }

                updated.Add(entry);
            }

            if (changed)
            {
                data.Accounts[accountId] = updated;
                WriteLocked();
            }

            return migrations;
        }
    }

    /// <summary>把实时设备并入历史（同名/同 uniDid 的设备会被合并）。</summary>
    public void Upsert(string accountId, IEnumerable<InterconnectDevice> liveDevices, DateTimeOffset? now = null)
    {
        var live = liveDevices
            .Where(d => d.Type is "phone" or "pad")
            .ToList();
        if (live.Count == 0)
        {
            return;
        }

        lock (_gate)
        {
            var data = ReadLocked();
            var merged = new Dictionary<string, InterconnectDevice>(StringComparer.Ordinal);
            if (data.Accounts.TryGetValue(accountId, out var existing))
            {
                foreach (var entry in existing)
                {
                    merged[entry.Id] = entry;
                }
            }

            var selectedHistoryId = existing?.FirstOrDefault(d => d.Selected)?.Id;

            foreach (var device in live)
            {
                var previous = FindHistory(merged, device);
                if (previous is not null && previous.Id != device.Id)
                {
                    merged.Remove(previous.Id);
                }

                var isSelected = selectedHistoryId is not null
                    ? device.Id == selectedHistoryId
                    : device.Selected;

                merged[device.Id] = device with
                {
                    History = true,
                    Selected = isSelected,
                    Name = string.IsNullOrWhiteSpace(device.Name) && previous is not null ? previous.Name : device.Name,
                    ModelCode = string.IsNullOrWhiteSpace(device.ModelCode) ? previous?.ModelCode : device.ModelCode,
                    ModelName = string.IsNullOrWhiteSpace(device.ModelName) ? previous?.ModelName : device.ModelName,
                    MarketName = previous?.MarketName ?? device.MarketName,
                    IsGenericName = device.IsGenericName || previous?.IsGenericName == true,
                    IsGenericMarketName = device.IsGenericMarketName || previous?.IsGenericMarketName == true,
                    LastSeenAt = (now ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds(),
                    RecentApps = previous?.RecentApps,
                    UniDid = device.SameAccount ? device.UniDid ?? previous?.UniDid : previous?.UniDid,
                    BuildRegion = string.IsNullOrWhiteSpace(device.BuildRegion) ? previous?.BuildRegion : device.BuildRegion,
                    OsVersion = string.IsNullOrWhiteSpace(device.OsVersion) ? previous?.OsVersion : device.OsVersion,
                    ConnectionType = device.ConnectionType ?? previous?.ConnectionType,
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
            if (!data.Accounts.TryGetValue(accountId, out var list) || !list.Any(d => d.Id == deviceId))
            {
                return;
            }

            data.Accounts[accountId] = list
                .Select(d => d with { Selected = d.Id == deviceId })
                .ToList();
            WriteLocked();
        }
    }

    /// <summary>缓存最近应用（最多 4 个）。</summary>
    public void SetRecentApps(string accountId, string deviceId, IEnumerable<RecentApp> apps)
    {
        lock (_gate)
        {
            var data = ReadLocked();
            if (!data.Accounts.TryGetValue(accountId, out var list))
            {
                return;
            }

            var index = list.FindIndex(d => d.Id == deviceId);
            if (index < 0)
            {
                return;
            }

            list[index] = list[index] with { RecentApps = apps.Take(4).ToList() };
            WriteLocked();
        }
    }

    public void Remove(string accountId, string deviceId)
    {
        lock (_gate)
        {
            var data = ReadLocked();
            if (!data.Accounts.TryGetValue(accountId, out var list))
            {
                return;
            }

            var filtered = list.Where(d => d.Id != deviceId).ToList();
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

    private static InterconnectDevice? FindHistory(Dictionary<string, InterconnectDevice> merged, InterconnectDevice device)
    {
        if (merged.TryGetValue(device.Id, out var sameId))
        {
            return sameId;
        }

        if (!string.IsNullOrEmpty(device.UniDid))
        {
            return merged.Values.FirstOrDefault(
                d => !string.IsNullOrEmpty(d.UniDid) && string.Equals(d.UniDid, device.UniDid, StringComparison.Ordinal));
        }

        return null;
    }

    private List<InterconnectDevice> Trim(IEnumerable<InterconnectDevice> devices)
        => devices
            .OrderByDescending(d => d.LastSeenAt ?? 0)
            .ThenBy(d => d.Id, StringComparer.Ordinal)
            .Take(_options.MaxDevices)
            .ToList();

    private DeviceHistoryFile ReadLocked()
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
                var parsed = JsonSerializer.Deserialize<DeviceHistoryFile>(text, SerializerOptions);
                if (parsed is { Version: DeviceHistoryOptions.CurrentVersion, Accounts: not null })
                {
                    _data = parsed;
                    return _data;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // 读失败按空历史处理（上游同样是"读失败即清空"）
        }

        _data = new DeviceHistoryFile();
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
