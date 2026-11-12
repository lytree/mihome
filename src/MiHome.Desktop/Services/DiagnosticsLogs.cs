namespace MiHome.Desktop.Services;

/// <summary>诊断页可查看的日志通道。</summary>
public enum DiagnosticLogChannel
{
    /// <summary>我们自己的运行日志：<c>%LOCALAPPDATA%\MiHome.NET\logs\desktop-*.log</c>。</summary>
    Desktop,

    /// <summary>原生宿主 <c>MiPcContinuity.exe</c> 的 stdout / stderr（混在桌面日志里带前缀）。</summary>
    NativeHostStdout,

    /// <summary>互联运行时服务日志：<c>%ProgramData%\MI\Lyra\Log\micont_service_micont_*.log</c>。</summary>
    RuntimeService,

    /// <summary>原生宿主自己的 micont 日志：<c>&lt;宿主目录&gt;\micont\logs\MiPcContinuity_micont_*.log</c>。</summary>
    NativeHostRuntime,
}

/// <summary>一个日志通道的定位与内容。</summary>
public sealed record DiagnosticLogView(
    DiagnosticLogChannel Channel,
    string? FilePath,
    IReadOnlyList<string> Lines,
    bool Truncated)
{
    public string Text => Lines.Count == 0 ? string.Empty : string.Join("\r\n", Lines);
}

/// <summary>
/// 诊断页的日志定位与读取：把「软件日志」和「原生运行时日志」都收敛成一条可读的尾巴。
/// </summary>
/// <remarks>
/// 三条来源各自的坑：桌面日志按天滚动（文件名带日期，不能用固定名）；运行时服务日志在
/// <c>ProgramData</c> 下、单个文件到 5 MB 就换下一个；原生宿主的 adapter 日志（DeviceAdapter /
/// LyraWrapper 那些）写在宿主目录的 <c>micont\logs</c> 里，路径随 HyperConnect 的版本目录而变，
/// 所以要用会话定位到的宿主 exe 反推目录。
/// </remarks>
public static class DiagnosticsLogs
{
    /// <summary>通道的显示名（下拉框用）。</summary>
    public static string DisplayName(DiagnosticLogChannel channel) => channel switch
    {
        DiagnosticLogChannel.Desktop => "软件日志（MiHome.NET）",
        DiagnosticLogChannel.NativeHostStdout => "原生宿主输出（stdout）",
        DiagnosticLogChannel.RuntimeService => "互联运行时（micont_service）",
        DiagnosticLogChannel.NativeHostRuntime => "原生宿主日志（MiPcContinuity）",
        _ => channel.ToString(),
    };

    /// <summary>定位通道当前应读的文件；找不到返回 null。</summary>
    /// <param name="hostExePath">原生宿主 exe 的绝对路径（用于反推 <c>micont\logs</c>）。</param>
    public static string? ResolvePath(DiagnosticLogChannel channel, string? hostExePath) => channel switch
    {
        DiagnosticLogChannel.Desktop or DiagnosticLogChannel.NativeHostStdout =>
            LogTail.NewestFile(AppLog.LogDirectory, "desktop-*.log", "desktop-.log"),
        DiagnosticLogChannel.RuntimeService =>
            LogTail.NewestFile(RuntimeLogDirectory(), "micont_service_micont_*.log"),
        DiagnosticLogChannel.NativeHostRuntime =>
            LogTail.NewestFile(HostLogDirectory(hostExePath), "MiPcContinuity_micont_*.log"),
        _ => null,
    };

    /// <summary>日志目录（「打开目录」按钮用）；未定位到时回退到上级目录。</summary>
    public static string? ResolveDirectory(DiagnosticLogChannel channel, string? hostExePath) => channel switch
    {
        DiagnosticLogChannel.Desktop or DiagnosticLogChannel.NativeHostStdout => AppLog.LogDirectory,
        DiagnosticLogChannel.RuntimeService => RuntimeLogDirectory(),
        DiagnosticLogChannel.NativeHostRuntime => HostLogDirectory(hostExePath),
        _ => null,
    };

    /// <summary>读取通道尾部若干行。</summary>
    public static DiagnosticLogView Read(
        DiagnosticLogChannel channel,
        string? hostExePath,
        int maxLines = LogTail.DefaultMaxLines)
    {
        var path = ResolvePath(channel, hostExePath);
        if (path is null)
        {
            return new DiagnosticLogView(channel, null, [], false);
        }

        // 宿主输出要先把混在桌面日志里的 stdout 行挑出来，所以先多读一些再截断
        var rawLimit = channel == DiagnosticLogChannel.NativeHostStdout ? Math.Max(maxLines * 10, 4000) : maxLines;
        var tail = LogTail.Read(path, rawLimit);

        if (channel != DiagnosticLogChannel.NativeHostStdout)
        {
            return new DiagnosticLogView(channel, path, tail.Lines, tail.Truncated);
        }

        var filtered = tail.Lines
            .Where(IsHostOutputLine)
            .ToList();

        var truncated = tail.Truncated;
        if (filtered.Count > maxLines)
        {
            filtered.RemoveRange(0, filtered.Count - maxLines);
            truncated = true;
        }

        return new DiagnosticLogView(channel, path, filtered, truncated);
    }

    /// <summary>桌面日志里宿主 stdout / stderr 的两种前缀（AppLog 原样转发宿主的每一行）。</summary>
    public static bool IsHostOutputLine(string line)
        => line.Contains("[native-host stdout]", StringComparison.Ordinal) ||
           line.Contains("[native-host stderr]", StringComparison.Ordinal);

    private static string RuntimeLogDirectory()
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "MI",
            "Lyra",
            "Log");

    private static string? HostLogDirectory(string? hostExePath)
    {
        if (string.IsNullOrWhiteSpace(hostExePath))
        {
            return null;
        }

        var directory = Path.GetDirectoryName(hostExePath);
        return string.IsNullOrEmpty(directory) ? null : Path.Combine(directory, "micont", "logs");
    }
}
