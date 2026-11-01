namespace MiHome.Interconnect.Hosting;

/// <summary>一个候选窗口（由平台层枚举得到，纯数据，便于单测选择策略）。</summary>
public sealed record MirrorWindowInfo(
    nint Handle,
    string ProcessName,
    string? Title,
    string? ClassName,
    bool Visible,
    int X,
    int Y,
    int Width,
    int Height)
{
    public long Area => (long)Width * Height;
}

/// <summary>
/// 投屏窗口选择策略：妙享桌面的画面由原生 <c>MiScreenShare.exe</c> 独立窗口渲染，
/// 这里负责在上层枚举到的候选窗口里挑出"真正的投屏窗口"（跳过隐藏窗口、工具窗与其它进程）。
/// </summary>
public static class MirrorWindowSelector
{
    /// <summary>原生投屏进程名（不带 .exe）。</summary>
    public const string DefaultProcessName = "MiScreenShare";

    /// <summary>标题提示词：命中即优先（同一进程可能还有提示/设置类小窗）。</summary>
    private static readonly string[] TitleHints =
        ["妙享", "投屏", "镜像", "screen", "mirror", "cast"];

    public static bool IsMirrorProcess(string? processName)
        => !string.IsNullOrWhiteSpace(processName)
           && processName.Contains(DefaultProcessName, StringComparison.OrdinalIgnoreCase);

    /// <summary>从候选窗口里选一个投屏窗口；没有可用窗口时返回 null。</summary>
    public static MirrorWindowInfo? Select(
        IEnumerable<MirrorWindowInfo>? windows,
        string processName = DefaultProcessName,
        nint excludeHandle = 0)
    {
        if (windows is null)
        {
            return null;
        }

        var candidates = windows
            .Where(window => window.Handle != 0 && window.Handle != excludeHandle)
            .Where(window => window.Visible && window.Width > 0 && window.Height > 0)
            .Where(window => MatchesProcess(window.ProcessName, processName))
            .OrderByDescending(window => TitleMatches(window.Title) ? 1 : 0)
            .ThenByDescending(window => window.Area)
            .ThenBy(window => window.Handle)
            .ToList();

        return candidates.Count == 0 ? null : candidates[0];
    }

    private static bool MatchesProcess(string? candidate, string expected)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        var name = candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? candidate[..^4]
            : candidate;

        return string.Equals(name, expected, StringComparison.OrdinalIgnoreCase)
               || IsMirrorProcess(candidate);
    }

    private static bool TitleMatches(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        return TitleHints.Any(hint => title.Contains(hint, StringComparison.OrdinalIgnoreCase));
    }
}
