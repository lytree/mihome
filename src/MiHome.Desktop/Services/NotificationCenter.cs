using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using MiHome.Desktop.Mvvm;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace MiHome.Desktop.Services;

/// <summary>通知分类（决定通知中心的图标与文案）。</summary>
public static class NotificationCategory
{
    /// <summary>小米互传：到达 / 完成。</summary>
    public const string Transfer = "transfer";

    /// <summary>设备事件与故障告警。</summary>
    public const string Device = "device";

    /// <summary>定时开关执行结果。</summary>
    public const string Schedule = "schedule";

    /// <summary>自动化规则执行结果。</summary>
    public const string Automation = "automation";

    /// <summary>其他系统提示。</summary>
    public const string System = "system";
}

/// <summary>服务层给用户的一条提示：窗口内提示条与系统通知共用同一份文案。</summary>
/// <param name="Title">标题（系统通知第一行 / 通知中心标题）。</param>
/// <param name="Body">正文。</param>
/// <param name="IsError">是否按错误样式提示。</param>
public sealed record AppNotice(string Title, string Body, bool IsError = false);

/// <summary>应用内通知中心里的一条记录。</summary>
public sealed class NotificationEntry : ObservableObject
{
    private bool _isRead;

    /// <summary>记录标识。</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("n")[..12];

    /// <summary>发生时间。</summary>
    public DateTimeOffset Time { get; set; } = DateTimeOffset.Now;

    /// <summary>分类（见 <see cref="NotificationCategory"/>）。</summary>
    public string Category { get; set; } = NotificationCategory.System;

    /// <summary>标题。</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>正文。</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>是否已读。</summary>
    public bool IsRead
    {
        get => _isRead;
        set
        {
            if (!SetProperty(ref _isRead, value))
            {
                return;
            }

            OnPropertyChanged(nameof(UnreadVisibility));
        }
    }

    /// <summary>分类图标（Segoe Fluent Icons，与 Themes/Icons.xaml 同一套字形）。</summary>
    [JsonIgnore]
    public string Glyph => Category switch
    {
        NotificationCategory.Transfer => "\uE895",
        NotificationCategory.Device => "\uE975",
        NotificationCategory.Schedule => "\uE916",
        NotificationCategory.Automation => "\uE9D5",
        _ => "\uE7E7",
    };

    /// <summary>分类文案。</summary>
    [JsonIgnore]
    public string CategoryText => Category switch
    {
        NotificationCategory.Transfer => "互传",
        NotificationCategory.Device => "设备",
        NotificationCategory.Schedule => "定时",
        NotificationCategory.Automation => "自动化",
        _ => "系统",
    };

    /// <summary>时间文案：当天只显示时刻，更早的带上日期。</summary>
    [JsonIgnore]
    public string TimeText
    {
        get
        {
            var local = Time.LocalDateTime;
            return local.Date == DateTime.Now.Date
                ? local.ToString("HH:mm")
                : local.ToString("MM-dd HH:mm");
        }
    }

    /// <summary>未读圆点是否可见。</summary>
    [JsonIgnore]
    public Visibility UnreadVisibility => IsRead ? Visibility.Collapsed : Visibility.Visible;
}

/// <summary>
/// 应用内通知中心：保存最近的通知记录，供导航角标与「通知」页使用。
/// </summary>
/// <remarks>
/// 记录写在统一数据目录的 <c>notifications.json</c>（最多 200 条，新的在前）。
/// 写入方可能来自后台线程（云 MQTT），所有集合操作都切回 UI 线程执行。
/// </remarks>
public sealed class NotificationCenter
{
    private const int MaxEntries = 200;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly ObservableCollection<NotificationEntry> _entries = new();
    private readonly DispatcherQueue? _dispatcher;
    private readonly string _path;
    private readonly object _fileGate = new();

    /// <summary>创建通知中心并读取本地历史记录。</summary>
    /// <param name="dispatcher">UI 线程调度器（后台线程写入时用它切回来）。</param>
    /// <param name="path">记录文件路径；留空时使用统一数据目录下的 <c>notifications.json</c>。</param>
    public NotificationCenter(DispatcherQueue? dispatcher, string? path = null)
    {
        _dispatcher = dispatcher;
        _path = path ?? Path.Combine(SettingsStore.DataDirectory, "notifications.json");
        Load();
    }

    /// <summary>通知记录（新的在前，直接给界面绑定）。</summary>
    public ObservableCollection<NotificationEntry> Entries => _entries;

    /// <summary>未读条数。</summary>
    public int UnreadCount => _entries.Count(entry => !entry.IsRead);

    /// <summary>记录增删或已读状态变化后触发。</summary>
    public event Action? Changed;

    /// <summary>追加一条通知记录。</summary>
    public void Add(string category, string title, string body)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        Run(() =>
        {
            _entries.Insert(0, new NotificationEntry
            {
                Category = category,
                Title = title.Trim(),
                Body = body?.Trim() ?? string.Empty,
            });

            while (_entries.Count > MaxEntries)
            {
                _entries.RemoveAt(_entries.Count - 1);
            }

            Save();
            Changed?.Invoke();
        });
    }

    /// <summary>把一条记录标为已读。</summary>
    public void MarkRead(NotificationEntry entry)
    {
        Run(() =>
        {
            if (entry.IsRead)
            {
                return;
            }

            entry.IsRead = true;
            Save();
            Changed?.Invoke();
        });
    }

    /// <summary>全部标为已读。</summary>
    public void MarkAllRead()
    {
        Run(() =>
        {
            var changed = false;
            foreach (var entry in _entries)
            {
                if (entry.IsRead)
                {
                    continue;
                }

                entry.IsRead = true;
                changed = true;
            }

            if (changed)
            {
                Save();
                Changed?.Invoke();
            }
        });
    }

    /// <summary>清空全部记录。</summary>
    public void Clear()
    {
        Run(() =>
        {
            if (_entries.Count == 0)
            {
                return;
            }

            _entries.Clear();
            Save();
            Changed?.Invoke();
        });
    }

    private void Run(Action action)
    {
        if (_dispatcher is null || _dispatcher.HasThreadAccess)
        {
            action();
            return;
        }

        _dispatcher.TryEnqueue(() => action());
    }

    private void Load()
    {
        if (!File.Exists(_path))
        {
            return;
        }

        try
        {
            var entries = JsonSerializer.Deserialize<List<NotificationEntry>>(File.ReadAllText(_path), JsonOptions);
            if (entries is null)
            {
                return;
            }

            foreach (var entry in entries
                         .OrderByDescending(entry => entry.Time)
                         .Take(MaxEntries))
            {
                _entries.Add(entry);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // 记录文件坏了就按空历史起步，下次写入会覆盖
            AppLog.Warn($"读取通知记录失败：{ex.Message}");
        }
    }

    private void Save()
    {
        lock (_fileGate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.WriteAllText(_path, JsonSerializer.Serialize(_entries.ToList(), JsonOptions));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn($"保存通知记录失败：{ex.Message}");
            }
        }
    }
}
