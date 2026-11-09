using System.Data.Common;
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

/// <summary>手动登记的局域网设备：云端拿不到 token 时用 IP + token 直连 miIO。</summary>
public sealed class LanDeviceCredential
{
    /// <summary>设备局域网地址（IPv4 或主机名）。</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>32 位十六进制 token。</summary>
    public string Token { get; set; } = string.Empty;
}

/// <summary>应用设置（存在 <c>%LOCALAPPDATA%\MiHome.NET\settings.db</c> 的 <c>app_settings</c> 表里）。</summary>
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

    /// <summary>启用局域网 miIO 通道（采样/控制更快，要求设备与电脑同网段）。</summary>
    public bool EnableLan { get; set; } = true;

    /// <summary>
    /// 手动登记的局域网设备（did → IP + token）。
    /// 云端设备信息里没有 localip/token 时用这里补，运行时不再依赖云端。
    /// </summary>
    public Dictionary<string, LanDeviceCredential> ManualLanDevices { get; set; } = new(StringComparer.Ordinal);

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

    /// <summary>自动化规则（属性触发 / 定时触发 + 动作链）。</summary>
    public List<AutomationRule> Automations { get; set; } = new();

    /// <summary>规则命中通知（Webhook）。</summary>
    public WebhookSettings Webhook { get; set; } = new();

    /// <summary>定时开关执行结果弹系统通知。</summary>
    public bool NotifyOnSchedule { get; set; } = true;

    /// <summary>自动化规则执行结果弹系统通知。</summary>
    public bool NotifyOnAutomation { get; set; } = true;

    /// <summary>米家设备事件（门铃、告警、故障）弹系统通知。</summary>
    public bool NotifyOnDeviceEvent { get; set; } = true;

    /// <summary>是否做历史采样（设备详情页的趋势曲线靠它）。</summary>
    public bool HistoryEnabled { get; set; } = true;

    /// <summary>历史采样间隔（分钟，1–60）。</summary>
    public int HistoryIntervalMinutes { get; set; } = 5;

    /// <summary>历史保留天数（1–90）。</summary>
    public int HistoryDays { get; set; } = 7;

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

    /// <summary>点最小化按钮时也收进托盘（而不是留在任务栏）。</summary>
    public bool MinimizeToTrayOnMinimize { get; set; } = true;

    /// <summary>启动时直接以托盘图标后台运行，不弹主窗口（未登录时仍会正常显示登录框）。</summary>
    public bool StartMinimizedToTray { get; set; }

    /// <summary>是否已经提示过「关窗后程序仍在托盘运行」（只提示一次，避免每次关窗都弹）。</summary>
    public bool TrayHintShown { get; set; }

    /// <summary>窗口宽度。</summary>
    public double WindowWidth { get; set; } = 1180;

    /// <summary>窗口高度。</summary>
    public double WindowHeight { get; set; } = 780;

    /// <summary>设备互联设置（原 MiHome.HyperConnect 的设置，合并后作为嵌套节）。</summary>
    public InterconnectSettings Interconnect { get; set; } = new();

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

    /// <summary>统一数据目录（合并后设备控制与设备互联共用）。</summary>
    public static string DataDirectory { get; } = ResolveDataDirectory();

    /// <summary>设置库路径（EF Core + SQLite）。</summary>
    public static string DatabasePath => Path.Combine(DataDirectory, "settings.db");

    /// <summary>旧版统一设置文件（仅用于首次导入到 <see cref="DatabasePath"/>）。</summary>
    private static string UnifiedJsonPath => Path.Combine(DataDirectory, "settings.json");

    /// <summary>互联设备历史文件路径。</summary>
    public static string DeviceHistoryPath => Path.Combine(DataDirectory, "device-history.json");

    private static readonly string LocalRoot = ResolveLocalRoot();

    private static string LegacyDesktopDir => Path.Combine(LocalRoot, "MiHome.NET", "desktop");

    private static string LegacyDesktopSettings => Path.Combine(LegacyDesktopDir, "settings.json");

    private static string LegacyHyperConnectDir => Path.Combine(LocalRoot, "MiHome.HyperConnect");

    private static string LegacyHyperConnectSettings => Path.Combine(LegacyHyperConnectDir, "settings.json");

    private static string LegacyHistory => Path.Combine(LegacyHyperConnectDir, "device-history.json");

    private static string LegacyCrashLog => Path.Combine(LegacyHyperConnectDir, "crash.log");

    /// <summary>旧 HyperConnect 设置文件的命名风格（camelCase）。</summary>
    private static readonly JsonSerializerOptions LegacyOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// 从 SQLite 读取设置；库里还没有设置时，先导入旧版 <c>settings.json</c>，
    /// 再退回两个旧应用目录的迁移流程。
    /// </summary>
    public static AppSettings Load()
    {
        lock (Gate)
        {
            var document = ReadDocument();
            if (document is not null)
            {
                try
                {
                    var settings = JsonSerializer.Deserialize<AppSettings>(document, Options) ?? new AppSettings();
                    settings.Interconnect ??= new InterconnectSettings();
                    return settings;
                }
                catch (JsonException)
                {
                    // 库里的文档坏了就按默认值起步，下次保存会覆盖
                    return new AppSettings();
                }
            }

            if (File.Exists(UnifiedJsonPath))
            {
                try
                {
                    var json = File.ReadAllText(UnifiedJsonPath);
                    var settings = JsonSerializer.Deserialize<AppSettings>(json, Options) ?? new AppSettings();
                    settings.Interconnect ??= new InterconnectSettings();

                    // 导入成功才删旧文件；失败就留着下次再试
                    if (TrySave(settings))
                    {
                        TryDeleteFile(UnifiedJsonPath);
                    }

                    return settings;
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
                {
                    return new AppSettings();
                }
            }

            return MigrateLegacy();
        }
    }

    /// <summary>
    /// 首次启动的迁移：把 <c>MiHome.NET\desktop</c>（设备控制）与
    /// <c>MiHome.HyperConnect</c>（设备互联）合并成统一目录下的一份设置，
    /// 迁移成功后删除旧文件与空目录；任何一步失败都保留旧文件。
    /// </summary>
    private static AppSettings MigrateLegacy()
    {
        var settings = new AppSettings();
        var migrated = false;

        try
        {
            if (File.Exists(LegacyDesktopSettings))
            {
                var legacy = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(LegacyDesktopSettings), Options);
                if (legacy is not null)
                {
                    settings = legacy;
                    migrated = true;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // 旧设置读不出来就按默认值起步，不阻断启动
        }

        try
        {
            if (File.Exists(LegacyHyperConnectSettings))
            {
                var json = File.ReadAllText(LegacyHyperConnectSettings);
                var legacy = JsonSerializer.Deserialize<InterconnectSettings>(json, LegacyOptions);
                if (legacy is not null)
                {
                    settings.Interconnect = legacy;
                    migrated = true;

                    // 主题原本在互联设置里，合并后统一到 AppSettings.Theme
                    if (settings.Theme is not ("light" or "dark")
                        && ReadLegacyTheme(json) is { } legacyTheme)
                    {
                        settings.Theme = legacyTheme;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // 同上：读不出旧互联设置就保留新默认值
        }

        settings.Interconnect ??= new InterconnectSettings();

        if (!migrated)
        {
            // 全新安装：只清理可能残存的空旧目录，不写设置文件
            TryDeleteEmptyDirectory(LegacyDesktopDir);
            TryDeleteEmptyDirectory(LegacyHyperConnectDir);
            return settings;
        }

        // 落库成功才动旧数据：先搬历史与日志，再删旧文件与空目录
        if (TrySave(settings))
        {
            TryMoveLegacyFile(LegacyHistory, DeviceHistoryPath);
            TryMoveLegacyFile(Path.Combine(LegacyDesktopDir, "app.log"), Path.Combine(DataDirectory, "app.log"));
            CleanupLegacy();
        }

        return settings;
    }

    /// <summary>从旧设置 JSON 里读 <c>themeMode</c>；不合法时返回 <c>null</c>。</summary>
    private static string? ReadLegacyTheme(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("themeMode", out var value)
                && value.GetString() is { } theme
                && theme is "light" or "dark")
            {
                return theme;
            }
        }
        catch (JsonException)
        {
            // 坏文件按无主题处理
        }

        return null;
    }

    /// <summary>搬移旧文件；目标已存在或搬移失败时保留旧文件不动。</summary>
    private static void TryMoveLegacyFile(string source, string target)
    {
        try
        {
            if (!File.Exists(source) || File.Exists(target))
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(source, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 搬不动就留着，下次启动再试
        }
    }

    /// <summary>删除旧设置 / 历史 / 崩溃日志，并回收空目录。</summary>
    private static void CleanupLegacy()
    {
        foreach (var path in new[]
                 {
                     LegacyDesktopSettings,
                     Path.Combine(LegacyDesktopDir, "settings.json.tmp"),
                     LegacyHyperConnectSettings,
                     LegacyHistory,
                     LegacyCrashLog,
                 })
        {
            TryDeleteFile(path);
        }

        TryDeleteEmptyDirectory(LegacyDesktopDir);
        TryDeleteEmptyDirectory(LegacyHyperConnectDir);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 删不掉就留着
        }
    }

    /// <summary>只在目录为空时删除，避免误伤用户其他文件。</summary>
    private static void TryDeleteEmptyDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 目录被占用就留着
        }
    }

    /// <summary>写回设置库；失败时静默丢弃这一次，不让界面崩掉。</summary>
    public static void Save(AppSettings settings) => _ = TrySave(settings);

    /// <summary>写入 SQLite，成功返回 <c>true</c>。</summary>
    private static bool TrySave(AppSettings settings)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(DataDirectory);
                var document = JsonSerializer.Serialize(settings, Options);
                using var database = new SettingsDbContext(DatabasePath);
                database.Database.EnsureCreated();

                var record = database.Settings.FirstOrDefault();
                if (record is null)
                {
                    database.Settings.Add(new SettingsRecord
                    {
                        Document = document,
                        UpdatedAtUtc = DateTime.UtcNow,
                    });
                }
                else
                {
                    record.Document = document;
                    record.UpdatedAtUtc = DateTime.UtcNow;
                }

                database.SaveChanges();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or DbException or InvalidOperationException)
            {
                return false;
            }
        }
    }

    /// <summary>读出设置库里的 JSON 文档；库不存在或读失败时返回 <c>null</c>。</summary>
    private static string? ReadDocument()
    {
        if (!File.Exists(DatabasePath))
        {
            return null;
        }

        try
        {
            using var database = new SettingsDbContext(DatabasePath);
            database.Database.EnsureCreated();
            return database.Settings
                .OrderBy(record => record.Id)
                .Select(record => record.Document)
                .FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or DbException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>本地应用数据根（<c>%LOCALAPPDATA%</c>，取不到时退回程序目录）。</summary>
    private static string ResolveLocalRoot()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrEmpty(root) ? AppContext.BaseDirectory : root;
    }

    /// <summary>统一数据目录：<c>%LOCALAPPDATA%\MiHome.NET</c>（不再有 desktop 子目录）。</summary>
    private static string ResolveDataDirectory()
        => Path.Combine(ResolveLocalRoot(), "MiHome.NET");
}
