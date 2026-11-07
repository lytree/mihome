using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace MiHome.Mcp.Logging;

/// <summary>
/// CLI / MCP 共用的结构化日志入口：文件 + 控制台双输出。
/// </summary>
/// <remarks>
/// <para>
/// 文件落在应用数据目录的 <c>logs</c> 子目录（默认 <c>%LOCALAPPDATA%\MiHome.NET\logs</c>），
/// 按天滚动、单文件 10 MB 再切、保留 7 份。
/// </para>
/// <para>
/// 控制台输出固定走 <b>stderr</b>：CLI 的 stdout 留给 <c>--json</c> / 表格，MCP 的 stdout
/// 是 JSON-RPC 协议通道，混进一行日志就会让客户端解析失败。
/// </para>
/// <para>
/// 隐私优先：只记录命令名 / 工具名 / 协议方法这类元数据，绝不记录 CLI 参数原文、
/// 登录 cookie、token、设备密钥或报文载荷。
/// </para>
/// </remarks>
public static class AppLog
{
    private const string OutputTemplate =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] [{module}] {Message:lj}{NewLine}{Exception}";

    private static readonly object Gate = new();
    private static ILogger _logger = Logger.None;
    private static bool _configured;

    /// <summary>日志目录（初始化后为实际目标目录）。</summary>
    public static string LogDirectory { get; private set; } = DefaultLogDirectory();

    /// <summary>当前日志文件（按天滚动时文件名带日期后缀）。</summary>
    public static string? LogFilePath { get; private set; }

    /// <summary>
    /// 初始化全局日志（进程入口调用一次；重复调用是空操作）。
    /// </summary>
    /// <param name="module">富化到每条事件的模块名：<c>cli</c> / <c>mcp</c>。</param>
    /// <param name="filePrefix">日志文件名前缀，生成 <c>&lt;prefix&gt;-.log</c>。</param>
    /// <param name="consoleToStandardError">控制台输出到 stderr（CLI / MCP 必须为 true）。</param>
    /// <param name="directory">日志目录；为空时使用应用数据目录。</param>
    public static void Configure(
        string module,
        string filePrefix,
        bool consoleToStandardError = true,
        string? directory = null)
    {
        lock (Gate)
        {
            if (_configured)
            {
                return;
            }

            _configured = true;
            var target = directory ?? DefaultLogDirectory();
            LogDirectory = target;
            LogFilePath = Path.Combine(target, $"{filePrefix}-.log");

            try
            {
                _logger = CreateLogger(module, filePrefix, target, consoleToStandardError);
                // 同时挂到 Serilog 静态门面，第三方库若直接用 Log.Information 也会进同一个文件
                Log.Logger = _logger;
                _logger.ForContext("operation", "logging")
                    .Information("日志已启动：{LogDirectory}，模块 {Module}", target, module);
            }
            catch (Exception ex)
            {
                // 日志初始化失败不能反过来把程序搞崩：退化成无输出
                _logger = Logger.None;
                Console.Error.WriteLine($"[log] Serilog 初始化失败：{ex.Message}");
            }
        }
    }

    /// <summary>结构化信息日志：<paramref name="operation"/> 作为 <c>operation</c> 属性落盘。</summary>
    public static void Info(string operation, string messageTemplate, params object?[] args)
        => _logger.ForContext("operation", operation).Information(messageTemplate, args);

    /// <summary>
    /// 结构化信息日志：同时带 <c>operation</c> 与 <c>operationId</c> 属性。
    /// <para>
    /// 单独命名而不是重载 <see cref="Info(string, string, object?[])"/>：两者都是「字符串 + 模板 + 参数」，
    /// 重载时编译器会把「模板 + 字符串参数」误判成 operationId 版本，日志内容会被悄悄改写。
    /// </para>
    /// </summary>
    public static void InfoWithId(string operation, string operationId, string messageTemplate, params object?[] args)
        => _logger.ForContext("operation", operation)
            .ForContext("operationId", operationId)
            .Information(messageTemplate, args);

    /// <summary>结构化警告日志。</summary>
    public static void Warn(string operation, string messageTemplate, params object?[] args)
        => _logger.ForContext("operation", operation).Warning(messageTemplate, args);

    /// <summary>结构化错误日志（带异常堆栈）。</summary>
    public static void Error(string operation, Exception exception, string messageTemplate, params object?[] args)
        => _logger.ForContext("operation", operation).Error(exception, messageTemplate, args);

    /// <summary>把缓冲写盘（退出前调用；未初始化时是空操作）。</summary>
    public static void Flush() => Log.CloseAndFlush();

    /// <summary>
    /// 组装一个 logger（供入口初始化与测试使用，不改全局状态）。
    /// </summary>
    /// <param name="module">模块名（写入 <c>module</c> 属性）。</param>
    /// <param name="filePrefix">日志文件名前缀。</param>
    /// <param name="directory">日志目录。</param>
    /// <param name="consoleToStandardError">控制台是否走 stderr。</param>
    /// <param name="writeToConsole">是否挂控制台 sink（测试可关掉）。</param>
    public static Logger CreateLogger(
        string module,
        string filePrefix,
        string directory,
        bool consoleToStandardError = true,
        bool writeToConsole = true)
    {
        Directory.CreateDirectory(directory);

        var configuration = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .Enrich.WithProperty("module", module)
            .WriteTo.File(
                Path.Combine(directory, $"{filePrefix}-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                fileSizeLimitBytes: 10 * 1024 * 1024,
                rollOnFileSizeLimit: true,
                // 多个进程（CLI 并行调用 / MCP 客户端拉起多个实例）追加同一个当日文件
                shared: true,
                outputTemplate: OutputTemplate);

        if (writeToConsole)
        {
            configuration = consoleToStandardError
                ? configuration.WriteTo.Console(
                    standardErrorFromLevel: LogEventLevel.Verbose,
                    outputTemplate: OutputTemplate)
                : configuration.WriteTo.Console(outputTemplate: OutputTemplate);
        }

        return configuration.CreateLogger();
    }

    /// <summary>应用数据目录下的 <c>logs</c>（与桌面端共用同一位置）。</summary>
    private static string DefaultLogDirectory()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(root))
        {
            root = AppContext.BaseDirectory;
        }

        return Path.Combine(root, "MiHome.NET", "logs");
    }
}
