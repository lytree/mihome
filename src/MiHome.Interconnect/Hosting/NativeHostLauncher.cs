using System.Diagnostics;

namespace MiHome.Interconnect.Hosting;

/// <summary>重启判定上下文（reason: spawn-throw / error / exit / delayed-restart）。</summary>
public sealed record NativeHostFailure(string Reason, int? ExitCode, string? Signal);

/// <summary>原生宿主启动配置。</summary>
public sealed class NativeHostLauncherOptions
{
    /// <summary>原生宿主可执行文件（一般是 micont_service.exe 的桌面侧宿主）。</summary>
    public required string BinaryPath { get; init; }

    public IReadOnlyList<string> Args { get; init; } = [];

    /// <summary>附加环境变量；诊断用的两个键会被原样透传。</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>最多自动重启次数，默认 5（与上游一致）。</summary>
    public int MaxRestarts { get; init; } = 5;

    /// <summary>重启退避序列（毫秒）。</summary>
    public IReadOnlyList<int> RestartDelaysMs { get; init; } = [1_000, 2_000, 5_000, 10_000, 30_000];

    /// <summary>自定义重启判定；默认总是重启。</summary>
    public Func<NativeHostFailure, bool>? ShouldRestart { get; init; }

    /// <summary>子进程异常退出回调（早于重启调度）。</summary>
    public Action<int?>? OnCrash { get; init; }

    /// <summary>日志回调：level + message（stdout/stderr 都会被转发）。</summary>
    public Action<string, string>? Log { get; init; }
}

/// <summary>
/// 原生宿主进程管理（移植自 nativeHostLauncher.ts）：
/// 启动一次、退出后退避重启、最多 5 次；<see cref="StopMonitoring"/> 只停止监控不杀子进程。
/// </summary>
public sealed class NativeHostLauncher
{
    /// <summary>诊断环境变量白名单。</summary>
    public const string SocketEnv = "MICLAW_INTERCONNECT_SOCK";

    public const string NativeHostEnv = "MICLAW_INTERCONNECT_NATIVE_HOST";

    private readonly NativeHostLauncherOptions _options;
    private readonly object _gate = new();

    private Process? _child;
    private int _restartCount;
    private bool _stopped;
    private Timer? _restartTimer;

    public NativeHostLauncher(NativeHostLauncherOptions options)
    {
        _options = options;
    }

    public int? ProcessId
    {
        get
        {
            lock (_gate)
            {
                return _child?.Id;
            }
        }
    }

    public bool IsRunning => ProcessId is not null;

    public int RestartCount
    {
        get
        {
            lock (_gate)
            {
                return _restartCount;
            }
        }
    }

    /// <summary>启动原生宿主；二进制不存在时只告警（不抛异常）。</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_child is not null || _stopped)
            {
                return;
            }

            if (!File.Exists(_options.BinaryPath))
            {
                Log("warn", $"[NativeHostLauncher] binary missing, skipping: {_options.BinaryPath}");
                return;
            }
        }

        SpawnOnce();
    }

    /// <summary>停止监控并结束子进程。</summary>
    public void Stop()
    {
        Process? child;
        lock (_gate)
        {
            _stopped = true;
            child = DetachChildLocked();
        }

        TerminateQuietly(child);
    }

    /// <summary>停止监控但保留子进程（切换/退出到后台时使用，与上游一致）。</summary>
    public void StopMonitoring(string reason)
    {
        Process? child;
        lock (_gate)
        {
            _stopped = true;
            child = DetachChildLocked();
        }

        Log("info", child is null
            ? $"[NativeHostLauncher] native host monitoring stopped, reason={reason}"
            : $"[NativeHostLauncher] native host monitoring stopped without killing child, pid={child.Id}, reason={reason}");
    }

    private void SpawnOnce()
    {
        var startedAt = Stopwatch.GetTimestamp();
        Process? process;

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = _options.BinaryPath,
                WorkingDirectory = Path.GetDirectoryName(_options.BinaryPath) ?? Environment.CurrentDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            foreach (var arg in _options.Args)
            {
                startInfo.ArgumentList.Add(arg);
            }

            foreach (var (key, value) in _options.Environment)
            {
                startInfo.Environment[key] = value;
            }

            process = Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            // 启动阶段就失败（路径无效 / 权限不足）
            Log("warn", $"[NativeHostLauncher] spawn threw before child process was created: {ex.Message}");
            HandleChildFailure(null, null, startedAt, "spawn-throw");
            return;
        }

        if (process is null)
        {
            HandleChildFailure(null, null, startedAt, "spawn-throw");
            return;
        }

        lock (_gate)
        {
            _child = process;
        }

        Log("info", $"[NativeHostLauncher] native host process created, pid={process.Id}");
        LogEnvironment();

        var failed = false;
        process.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                Log("info", "[native-host stdout] " + e.Data);
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                Log("warn", "[native-host stderr] " + e.Data);
            }
        };
        process.Exited += (_, _) =>
        {
            lock (_gate)
            {
                if (_stopped || failed)
                {
                    return;
                }

                failed = true;
            }

            var exitCode = SafeExitCode(process);
            Log("warn", $"[NativeHostLauncher] child process exited, code={exitCode}");
            HandleChildFailure(exitCode, null, startedAt, "exit");
        };

        process.EnableRaisingEvents = true;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    private void HandleChildFailure(int? exitCode, string? signal, long startedAt, string reason)
    {
        lock (_gate)
        {
            DetachChildLocked();
            if (_stopped)
            {
                return;
            }
        }

        _options.OnCrash?.Invoke(exitCode);

        if (!ShouldRestart(reason, exitCode, signal))
        {
            Log("info", $"[NativeHostLauncher] restart skipped by policy, reason={reason}, code={exitCode}");
            return;
        }

        if (_restartCount >= _options.MaxRestarts)
        {
            Log("error", $"[NativeHostLauncher] giving up after {_options.MaxRestarts} restarts, reason={reason}");
            return;
        }

        var index = Math.Min(_restartCount, Math.Max(0, _options.RestartDelaysMs.Count - 1));
        var delay = _options.RestartDelaysMs.Count == 0 ? 30_000 : _options.RestartDelaysMs[index];
        _restartCount++;

        Log("warn", $"[NativeHostLauncher] scheduling restart in {delay} ms, attempt={_restartCount}, "
            + $"durationMs={Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds:0}");

        lock (_gate)
        {
            _restartTimer?.Dispose();
            _restartTimer = new Timer(_ =>
            {
                if (!ShouldRestart("delayed-restart", exitCode, signal))
                {
                    Log("info", "[NativeHostLauncher] delayed restart skipped by policy");
                    return;
                }

                lock (_gate)
                {
                    if (_stopped)
                    {
                        return;
                    }
                }

                SpawnOnce();
            }, null, delay, Timeout.Infinite);
        }
    }

    private bool ShouldRestart(string reason, int? exitCode, string? signal)
    {
        var policy = _options.ShouldRestart;
        return policy is null || policy(new NativeHostFailure(reason, exitCode, signal));
    }

    private Process? DetachChildLocked()
    {
        var child = _child;
        _child = null;
        if (child is not null)
        {
            try
            {
                child.EnableRaisingEvents = false;
            }
            catch (Exception)
            {
                // 进程已退出
            }
        }

        return child;
    }

    private void LogEnvironment()
    {
        var diagnostic = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [SocketEnv] = _options.Environment.TryGetValue(SocketEnv, out var socket) ? socket : null,
            [NativeHostEnv] = _options.Environment.TryGetValue(NativeHostEnv, out var host) ? host : null,
        };

        Log("info", "[NativeHostLauncher] env " + string.Join(", ", diagnostic.Select(kv => $"{kv.Key}={kv.Value ?? "<unset>"}")));
    }

    private static int? SafeExitCode(Process process)
    {
        try
        {
            return process.ExitCode;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void TerminateQuietly(Process? process)
    {
        if (process is null)
        {
            return;
        }

        try
        {
            process.Kill(entireProcessTree: false);
        }
        catch (Exception)
        {
            // 已经退出
        }

        try
        {
            process.Dispose();
        }
        catch (Exception)
        {
            // 忽略
        }
    }

    private void Log(string level, string message) => _options.Log?.Invoke(level, message);

    /// <summary>释放定时器（不影响子进程，调用方应先 Stop/StopMonitoring）。</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _restartTimer?.Dispose();
            _restartTimer = null;
        }
    }
}
