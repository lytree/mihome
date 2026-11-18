using System.Data.Common;
using System.Text.Json;

namespace MiHome.Desktop.Services;

/// <summary>应用设置（存在 <c>%LOCALAPPDATA%\MiHome.NET\settings.db</c> 的 <c>app_settings</c> 表里）。</summary>
/// <remarks>
/// 桌面端只承载设备互联，因此这里只剩外壳设置（外观 / 托盘 / 更新 / 窗口）与互联节；
/// 米家设备控制相关的开关随产品线一起移出为 <c>MiHome.Core</c> SDK 的事。
/// </remarks>
public sealed class AppSettings
{
    /// <summary>主题：<c>system</c> / <c>light</c> / <c>dark</c>。</summary>
    public string Theme { get; set; } = "system";

    /// <summary>开机自启动（写 HKCU Run）。</summary>
    public bool AutoStart { get; set; }

    /// <summary>强调色（<c>#RRGGBB</c>）；空表示跟随系统。</summary>
    public string? AccentColor { get; set; }

    /// <summary>启动时检查 GitHub Releases 新版本。</summary>
    public bool CheckUpdatesOnStartup { get; set; } = true;

    /// <summary>关闭窗口时最小化到托盘而不是退出。</summary>
    public bool MinimizeToTray { get; set; } = true;

    /// <summary>点最小化按钮时也收进托盘（而不是留在任务栏）。</summary>
    public bool MinimizeToTrayOnMinimize { get; set; } = true;

    /// <summary>
    /// 启动时以管理员权限运行：拉起一份提权实例后退出当前进程（见 <see cref="ElevatedRelaunch"/>）。
    /// 打开后防火墙规则与 SYSTEM 服务都不再逐项弹 UAC；代价是从资源管理器拖文件进窗口会被
    /// UIPI 拦掉、登录时若同时开了自启会弹一次 UAC。
    /// </summary>
    public bool RunElevated { get; set; }

    /// <summary>启动时直接以托盘图标后台运行，不弹主窗口。</summary>
    public bool StartMinimizedToTray { get; set; }

    /// <summary>是否已经提示过「关窗后程序仍在托盘运行」（只提示一次，避免每次关窗都弹）。</summary>
    public bool TrayHintShown { get; set; }

    /// <summary>窗口宽度。</summary>
    public double WindowWidth { get; set; } = 1160;

    /// <summary>窗口高度。</summary>
    public double WindowHeight { get; set; } = 756;

    /// <summary>设备互联设置（嵌套节）。</summary>
    public InterconnectSettings Interconnect { get; set; } = new();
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

    /// <summary>统一数据目录。</summary>
    public static string DataDirectory { get; } = ResolveDataDirectory();

    /// <summary>设置库路径（EF Core + SQLite）。</summary>
    public static string DatabasePath => Path.Combine(DataDirectory, "settings.db");

    /// <summary>旧版统一设置文件（仅用于首次导入到 <see cref="DatabasePath"/>）。</summary>
    private static string UnifiedJsonPath => Path.Combine(DataDirectory, "settings.json");

    private static readonly string LocalRoot = ResolveLocalRoot();

    private static string LegacyDesktopDir => Path.Combine(LocalRoot, "MiHome.NET", "desktop");

    private static string LegacyDesktopSettings => Path.Combine(LegacyDesktopDir, "settings.json");

    /// <summary>
    /// 从 SQLite 读取设置；库里还没有设置时，先导入旧版 <c>settings.json</c>，
    /// 再退回旧版桌面端目录的迁移流程。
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
    /// 首次启动的迁移：把旧版 <c>MiHome.NET\desktop</c> 的设置导入统一目录，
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

        settings.Interconnect ??= new InterconnectSettings();

        if (!migrated)
        {
            // 全新安装：只清理可能残存的空旧目录，不写设置文件
            TryDeleteEmptyDirectory(LegacyDesktopDir);
            return settings;
        }

        // 落库成功才动旧数据：先搬日志，再删旧文件与空目录
        if (TrySave(settings))
        {
            TryMoveLegacyFile(Path.Combine(LegacyDesktopDir, "app.log"), Path.Combine(DataDirectory, "app.log"));
            CleanupLegacy();
        }

        return settings;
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

    /// <summary>删除旧设置文件并回收空目录。</summary>
    private static void CleanupLegacy()
    {
        foreach (var path in new[]
                 {
                     LegacyDesktopSettings,
                     Path.Combine(LegacyDesktopDir, "settings.json.tmp"),
                 })
        {
            TryDeleteFile(path);
        }

        TryDeleteEmptyDirectory(LegacyDesktopDir);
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
