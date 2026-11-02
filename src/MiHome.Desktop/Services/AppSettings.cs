using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiHome.Desktop.Services;

/// <summary>秒级定时开关规则：某设备在某时刻打开或关闭。</summary>
public sealed class ScheduleRule
{
    /// <summary>设备 id。</summary>
    public string Did { get; set; } = string.Empty;

    /// <summary>设备显示名（只用于列表展示，设备改名后由界面刷新覆盖）。</summary>
    public string DeviceName { get; set; } = string.Empty;

    /// <summary>触发时刻，<c>HH:mm</c>。</summary>
    public string Time { get; set; } = "07:00";

    /// <summary>true 打开，false 关闭。</summary>
    public bool TurnOn { get; set; } = true;

    /// <summary>是否启用。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>最后一次执行的日期（<c>yyyy-MM-dd</c>），用来保证一天只触发一次。</summary>
    public string? LastRun { get; set; }

    /// <summary>规则标识（界面上主键）。</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("n")[..8];

    /// <summary>解析时刻；格式不合法时返回 <c>null</c>。</summary>
    [JsonIgnore]
    public TimeOnly? TimeOfDay
        => TimeOnly.TryParse(Time, out var parsed) ? parsed : null;
}

/// <summary>应用设置（<c>%LOCALAPPDATA%\MiHome.NET\desktop\settings.json</c>）。</summary>
public sealed class AppSettings
{
    /// <summary>主题：<c>system</c> / <c>light</c> / <c>dark</c>。</summary>
    public string Theme { get; set; } = "system";

    /// <summary>隐藏离线设备。</summary>
    public bool HideOffline { get; set; }

    /// <summary>隐藏没有任何可控属性的设备（纯蓝牙传感器等）。</summary>
    public bool HideUncontrollable { get; set; }

    /// <summary>后台刷新秒数，0 表示关闭自动刷新。</summary>
    public int RefreshSeconds { get; set; } = 60;

    /// <summary>启用局域网 miIO 通道（更快，但要求设备与电脑同网段且 token 有效）。</summary>
    public bool EnableLan { get; set; } = true;

    /// <summary>启用云 MQTT 推送（需要先执行过 <c>mihome login --oauth</c>）。</summary>
    public bool EnablePush { get; set; } = true;

    /// <summary>自定义设备名称（设备 id → 名称），只影响本机显示。</summary>
    public Dictionary<string, string> CustomNames { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 卡片副标题里显式挑选的属性（设备 id → <c>siid.piid</c>，最多两项）。
    /// 没挑过的设备走默认规则：温湿度优先，其次第一个数值属性。
    /// </summary>
    public Dictionary<string, List<string>> CardMetrics { get; set; } = new(StringComparer.Ordinal);

    /// <summary>开机自启动（写 HKCU Run）。</summary>
    public bool AutoStart { get; set; }

    /// <summary>定时开关规则。</summary>
    public List<ScheduleRule> Schedules { get; set; } = new();

    /// <summary>上次停留的房间标签。</summary>
    public string? LastRoom { get; set; }

    /// <summary>启动后默认打开的房间（空表示沿用上次停留的房间）。</summary>
    public string? DefaultRoom { get; set; }

    /// <summary>房间标签的自定义顺序；没列出的房间按名称排在后面。</summary>
    public List<string> RoomOrder { get; set; } = new();

    /// <summary>是否在左侧导航里显示「场景」入口。</summary>
    public bool ShowScenesEntry { get; set; } = true;

    /// <summary>界面缩放百分比（50–200，叠加在系统缩放之上）。</summary>
    public int UiScale { get; set; } = 100;

    /// <summary>强调色（<c>#RRGGBB</c>）；空表示跟随系统。</summary>
    public string? AccentColor { get; set; }

    /// <summary>启动时检查 GitHub Releases 新版本。</summary>
    public bool CheckUpdatesOnStartup { get; set; } = true;

    /// <summary>关闭窗口时最小化到托盘而不是退出。</summary>
    public bool MinimizeToTray { get; set; } = true;

    /// <summary>启用桌面挂件（随应用启动自动显示）。</summary>
    public bool BoardEnabled { get; set; }

    /// <summary>挂件不透明度（20–100）。</summary>
    public int BoardOpacity { get; set; } = 90;

    /// <summary>挂件是否置顶。</summary>
    public bool BoardTopMost { get; set; } = true;

    /// <summary>挂件上显示的设备 id（空表示自动取前 12 台可控设备）。</summary>
    public List<string> BoardDeviceIds { get; set; } = new();

    /// <summary>窗口宽度。</summary>
    public double WindowWidth { get; set; } = 1180;

    /// <summary>窗口高度。</summary>
    public double WindowHeight { get; set; } = 780;

    /// <summary>取自定义名称，没有则返回 <c>null</c>。</summary>
    public string? CustomNameFor(string did)
        => CustomNames.TryGetValue(did, out var name) && !string.IsNullOrWhiteSpace(name) ? name : null;
}

/// <summary>设置的读写与落盘。</summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly object Gate = new();

    /// <summary>桌面端数据目录。</summary>
    public static string DataDirectory { get; } = ResolveDataDirectory();

    /// <summary>设置文件路径。</summary>
    public static string SettingsPath => Path.Combine(DataDirectory, "settings.json");

    /// <summary>从磁盘读取设置；文件不存在或损坏时返回默认值。</summary>
    public static AppSettings Load()
    {
        lock (Gate)
        {
            try
            {
                if (!File.Exists(SettingsPath))
                {
                    return new AppSettings();
                }

                var json = File.ReadAllText(SettingsPath);
                return JsonSerializer.Deserialize<AppSettings>(json, Options) ?? new AppSettings();
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                return new AppSettings();
            }
        }
    }

    /// <summary>写回磁盘（先写临时文件再替换，避免半截文件）。</summary>
    public static void Save(AppSettings settings)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(DataDirectory);
                var json = JsonSerializer.Serialize(settings, Options);
                var temp = SettingsPath + ".tmp";
                File.WriteAllText(temp, json);

                if (File.Exists(SettingsPath))
                {
                    File.Replace(temp, SettingsPath, null);
                }
                else
                {
                    File.Move(temp, SettingsPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 设置写不进去不该让界面崩掉，丢掉这一次即可
            }
        }
    }

    private static string ResolveDataDirectory()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(root))
        {
            root = AppContext.BaseDirectory;
        }

        return Path.Combine(root, "MiHome.NET", "desktop");
    }
}
