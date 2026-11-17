using System.Diagnostics;

namespace MiHome.Interconnect.Xpm;

/// <summary>
/// 宿主子进程的「分功能放行」策略：默认只保留 <c>MiSmartShareHost.exe</c>，
/// 投屏类子进程（投屏接力 / 投屏渲染）只在妙享桌面打开期间允许存活。
/// <para>
/// 宿主启动时会自己派生 <c>MiSmartShareHandoff</c>（上一轮投屏接力的残留会话），
/// 而设备互联 / 小米互传用不到它；不治理就会出现「只是打开应用就被手机投屏」。
/// </para>
/// <para>
/// 只结束**安装目录里**的同名进程：路径确认不了的一律不动，避免误杀第三方同名进程。
/// 非 Windows 平台直接视为无需治理（<see cref="MiHome.Interconnect"/> 跨平台可构建）。
/// </para>
/// </summary>
public sealed class XpmChildProcessPolicy
{
    /// <summary>
    /// 媒体类子进程（投屏接力 / 投屏渲染）：非投屏场景不允许存活。
    /// <para>
    /// <c>MiPCAudio</c> 不在名单里：实测宿主会**立即重生**它（2 秒内连杀 5 个仍持续返回），
    /// 抑制它只会变成击杀—重生循环，而它本身不会把手机拉到电脑上投屏。
    /// </para>
    /// </summary>
    public static readonly IReadOnlyList<string> MediaProcessNames =
    [
        "MiSmartShareHandoff",
        "MiScreenShare",
    ];

    private static readonly TimeSpan GuardInterval = TimeSpan.FromSeconds(2);

    private readonly string _hostDirectory;
    private readonly Action<string>? _log;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();
    private Task? _guard;
    private volatile bool _mediaAllowed;

    public XpmChildProcessPolicy(string hostPath, Action<string>? log = null)
    {
        _hostDirectory = Path.GetDirectoryName(NormalizeSeparators(hostPath)) ?? string.Empty;
        _log = log;
    }

    /// <summary>当前是否允许投屏类子进程存活（妙享桌面打开期间为 <c>true</c>）。</summary>
    public bool MediaAllowed => _mediaAllowed;

    /// <summary>
    /// 切换放行状态；转回「不允许」时立即清理一次，不等下一轮巡检。
    /// </summary>
    public void SetMediaAllowed(bool allowed)
    {
        _mediaAllowed = allowed;
        if (!allowed)
        {
            Enforce();
        }
    }

    /// <summary>连上宿主后开始巡检：宿主的子进程是它自己按需派生的，持续兜底才能只留宿主。</summary>
    public void Start()
    {
        if (_guard is not null || _cts.IsCancellationRequested)
        {
            return;
        }

        _guard = Task.Run(() => GuardLoopAsync(_cts.Token));
    }

    public async ValueTask StopAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        if (_guard is { } guard)
        {
            try
            {
                await guard.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    /// <summary>清理一次不允许存活的子进程，返回实际结束的进程数。</summary>
    public int Enforce()
    {
        if (_mediaAllowed || !OperatingSystem.IsWindows() || _hostDirectory.Length == 0)
        {
            return 0;
        }

        lock (_gate)
        {
            var terminated = 0;
            foreach (var name in MediaProcessNames)
            {
                foreach (var process in GetProcessesOrEmpty(name))
                {
                    using (process)
                    {
                        var path = TryGetPath(process);
                        if (!ShouldTerminate(name, path, _hostDirectory, _mediaAllowed))
                        {
                            continue;
                        }

                        try
                        {
                            process.Kill();
                            terminated++;
                            _log?.Invoke($"XPM：投屏未打开，结束宿主子进程 {name}（pid={process.Id}）");
                        }
                        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception
                            or InvalidOperationException or NotSupportedException)
                        {
                            // 进程已自行退出 / 权限不足：下一轮再试，不打断连接。
                        }
                    }
                }
            }

            return terminated;
        }
    }

    /// <summary>
    /// 该进程是否应当被结束：只有「媒体类名字 + 可确认安装在宿主目录下 + 当前不放行」三者同时成立才动手。
    /// <para>路径比较前统一分隔符，让判定在非 Windows 上也能照常跑（单测用）。</para>
    /// </summary>
    public static bool ShouldTerminate(string processName, string? executablePath, string hostDirectory, bool mediaAllowed)
    {
        if (mediaAllowed || hostDirectory.Length == 0)
        {
            return false;
        }

        if (!MediaProcessNames.Contains(processName, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        var directory = Path.GetDirectoryName(NormalizeSeparators(executablePath));
        if (string.IsNullOrEmpty(directory))
        {
            return false;
        }

        return string.Equals(
            Path.TrimEndingDirectorySeparator(directory),
            Path.TrimEndingDirectorySeparator(NormalizeSeparators(hostDirectory)),
            StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeSeparators(string path)
        => path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

    private async Task GuardLoopAsync(CancellationToken cancellationToken)
    {
        Enforce();
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(GuardInterval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            Enforce();
        }
    }

    private static Process[] GetProcessesOrEmpty(string name)
    {
        try
        {
            return Process.GetProcessesByName(name);
        }
        catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException)
        {
            return [];
        }
    }

    private static string? TryGetPath(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception
            or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}
