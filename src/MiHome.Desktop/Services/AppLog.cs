using Serilog;
using Serilog.Events;

namespace MiHome.Desktop.Services;

/// <summary>
/// 运行日志门面：所有日志统一走 Serilog，控制台与文件双输出，按天滚动落到
/// <c>%LOCALAPPDATA%\MiHome.NET\logs\desktop-.log</c>。
/// </summary>
/// <remarks>
/// 桌面程序崩在 XAML 或 WinRT 里时控制台什么都看不到，所以启动关键路径都记一行；
/// 文件按天滚动、保留最近 7 天、单文件超过 10 MB 再切一个，不会把用户磁盘塞满。
/// <para>
/// 结构化写法优先用 <see cref="Info(string, string, object?[])"/> 这类重载：
/// 模板里的命名占位符会作为属性写进事件（模块 / 操作 / operationId），
/// 不要先把值拼成字符串再传进来。登录 cookie、token、设备密钥一律不写日志。
/// </para>
/// </remarks>
public static class AppLog
{
    private const string OutputTemplate =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] [{module}] {Message:lj}{NewLine}{Exception}";

    private static readonly object Gate = new();
    private static ILogger? _logger;

    /// <summary>日志目录（设置页 / 排障时可直接打开）。</summary>
    public static string LogDirectory { get; } = Path.Combine(SettingsStore.DataDirectory, "logs");

    /// <summary>当前日志文件（按天滚动时文件名带日期后缀）。</summary>
    public static string LogFilePath => Path.Combine(LogDirectory, "desktop-.log");

    private static ILogger Logger
    {
        get
        {
            if (_logger is not null)
            {
                return _logger;
            }

            lock (Gate)
            {
                return _logger ??= CreateLogger();
            }
        }
    }

    /// <summary>写一行信息日志（兼容旧调用：整条消息作为一个属性）。</summary>
    public static void Write(string message) => Logger.Information("{Message}", message);

    /// <summary>写一行警告日志（兼容旧调用）。</summary>
    public static void Warn(string message) => Logger.Warning("{Message}", message);

    /// <summary>记录异常（带堆栈，兼容旧调用）。</summary>
    public static void Error(string context, Exception exception)
        => Logger.Error(exception, "{Context}", context);

    /// <summary>结构化信息日志：<paramref name="operation"/> 作为 <c>operation</c> 属性落盘。</summary>
    public static void Info(string operation, string messageTemplate, params object?[] args)
        => Logger.ForContext("operation", operation).Information(messageTemplate, args);

    /// <summary>
    /// 结构化信息日志：同时带 <c>operation</c> 与 <c>operationId</c> 属性（互传这类有任务 id 的操作）。
    /// <para>
    /// 单独命名而不是重载 <see cref="Info(string, string, object?[])"/>：两者都是「字符串 + 模板 + 参数」，
    /// 重载时编译器会把「模板 + 字符串参数」误判成 operationId 版本，日志内容会被悄悄改写。
    /// </para>
    /// </summary>
    public static void InfoWithId(string operation, string operationId, string messageTemplate, params object?[] args)
        => Logger.ForContext("operation", operation)
            .ForContext("operationId", operationId)
            .Information(messageTemplate, args);

    /// <summary>结构化警告日志。</summary>
    public static void Warn(string operation, string messageTemplate, params object?[] args)
        => Logger.ForContext("operation", operation).Warning(messageTemplate, args);

    /// <summary>结构化错误日志（带异常堆栈）。</summary>
    public static void Error(string operation, Exception exception, string messageTemplate, params object?[] args)
        => Logger.ForContext("operation", operation).Error(exception, messageTemplate, args);

    /// <summary>把缓冲写盘（退出前调用；未初始化时是空操作）。</summary>
    public static void Flush() => Log.CloseAndFlush();

    private static ILogger CreateLogger()
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            var logger = new LoggerConfiguration()
                .MinimumLevel.Debug()
                .Enrich.WithProperty("module", "desktop")
                .WriteTo.Console(outputTemplate: OutputTemplate)
                .WriteTo.File(
                    LogFilePath,
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 7,
                    fileSizeLimitBytes: 10 * 1024 * 1024,
                    rollOnFileSizeLimit: true,
                    // 共享写入：否则目标文件被别的实例（或刚退出的实例残留句柄）占着时，
                    // Serilog 会另起 desktop-20261105_001.log / _002 … 一个接一个，
                    // 一天的日志被拆成好几份，「最新日志」也就无从判断。
                    // 共享模式下多个实例追加同一个当日文件，行内带毫秒时间戳，照样能分辨。
                    shared: true,
                    outputTemplate: OutputTemplate)
                .CreateLogger();

            // 同时挂到 Serilog 静态门面，第三方库若直接用 Log.Information 也会进同一个文件
            Log.Logger = logger;
            Log.Write(LogEventLevel.Information, "日志已启动：{LogDirectory}", LogDirectory);
            return logger;
        }
        catch (Exception ex)
        {
            // 日志初始化失败不能反过来把程序搞崩：退化成无输出
            System.Diagnostics.Debug.WriteLine($"[AppLog] Serilog 初始化失败：{ex.Message}");
            return Serilog.Core.Logger.None;
        }
    }
}
