using System.Text.Json;

namespace MiHome.Desktop.Services;

/// <summary>应用设置（存在 <c>%LOCALAPPDATA%\MiHome.NET\settings.json</c>）。</summary>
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

    /// <summary>设置文件路径（整份 <see cref="AppSettings"/> 的 JSON）。</summary>
    public static string SettingsPath => Path.Combine(DataDirectory, "settings.json");

    /// <summary>写入时的临时文件，写完再原子替换，避免半份 JSON 落盘。</summary>
    private static string SettingsTempPath => SettingsPath + ".tmp";

    /// <summary>旧版本遗留的本地数据文件（启动时统一清理）。</summary>
    /// <remarks>
    /// <c>settings.db</c>：2026-11-23 起设置改为纯 <see cref="SettingsPath"/>，旧库按用户决策直接删除；
    /// <c>transfers.db</c> / <c>device-icons.json</c>：更早版本的互传历史库与设备图标缓存，代码已无引用。
    /// 两个库可能带 WAL 副本，一并删掉，避免残留。
    /// </remarks>
    private static IEnumerable<string> LegacyDataFiles
    {
        get
        {
            foreach (var name in new[] { "settings.db", "transfers.db", "device-icons.json" })
            {
                var path = Path.Combine(DataDirectory, name);
                yield return path;

                if (name.EndsWith(".db", StringComparison.Ordinal))
                {
                    yield return path + "-wal";
                    yield return path + "-shm";
                }
            }
        }
    }

    private static readonly string LocalRoot = ResolveLocalRoot();

    private static string LegacyDesktopDir => Path.Combine(LocalRoot, "MiHome.NET", "desktop");

    private static string LegacyDesktopSettings => Path.Combine(LegacyDesktopDir, "settings.json");

    /// <summary>
    /// 从 <see cref="SettingsPath"/> 读取设置；文件缺失时先删除旧版本遗留的数据文件，
    /// 再退回旧版桌面端目录的迁移流程。
    /// </summary>
    public static AppSettings Load()
    {
        lock (Gate)
        {
            foreach (var legacy in LegacyDataFiles)
            {
                TryDeleteFile(legacy);
            }

            if (File.Exists(SettingsPath))
            {
                try
                {
                    var json = File.ReadAllText(SettingsPath);
                    var settings = JsonSerializer.Deserialize<AppSettings>(json, Options) ?? new AppSettings();
                    settings.Interconnect ??= new InterconnectSettings();
                    return settings;
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
                {
                    // 文件读不出来或坏了就按默认值起步，下次保存会覆盖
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

        // 落盘成功才动旧数据：先搬日志，再删旧文件与空目录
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

    /// <summary>写回设置文件；失败时静默丢弃这一次，不让界面崩掉。</summary>
    public static void Save(AppSettings settings) => _ = TrySave(settings);

    /// <summary>写入 <see cref="SettingsPath"/>，成功返回 <c>true</c>。</summary>
    private static bool TrySave(AppSettings settings)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(DataDirectory);
                var json = JsonSerializer.Serialize(settings, Options);
                File.WriteAllText(SettingsTempPath, json);
                File.Move(SettingsTempPath, SettingsPath, overwrite: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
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
