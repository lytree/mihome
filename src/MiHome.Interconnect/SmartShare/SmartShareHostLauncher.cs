using System.Diagnostics;

namespace MiHome.Interconnect.SmartShare;

/// <summary>MiSmartShare 宿主启动配置。</summary>
public sealed class SmartShareHostLauncherOptions
{
    /// <summary>宿主可执行文件路径（一般是随包的 <c>smartshare\MiSmartShareHost.exe</c>）。</summary>
    public required string BinaryPath { get; init; }

    /// <summary>附加环境变量。</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>日志回调。</summary>
    public Action<string>? Log { get; init; }
}

/// <summary>
/// 拉起随包的 <c>MiSmartShareHost.exe</c> 并等它的 Thrift 管道出现。
/// <para>
/// 与电脑管家的差别：那边由 <c>XiaomiService.exe</c> 拉起宿主（<c>mi_pc_ui_service_thrift</c>
/// 的 <c>LaunchHosts()</c>），没装电脑管家就没有这条服务；随包宿主让互联能力
/// 在没有电脑管家的机器上也能起来。
/// </para>
/// </summary>
public sealed class SmartShareHostLauncher : IDisposable
{
    private readonly SmartShareHostLauncherOptions _options;
    private readonly object _gate = new();
    private Process? _process;
    private bool _disposed;

    public SmartShareHostLauncher(SmartShareHostLauncherOptions options)
    {
        _options = options;
    }

    /// <summary>宿主可执行文件路径。</summary>
    public string HostPath => _options.BinaryPath;

    /// <summary>宿主进程 id；没起来时为 null。</summary>
    public int? ProcessId
    {
        get
        {
            lock (_gate)
            {
                return _process?.Id;
            }
        }
    }

    /// <summary>宿主是否在运行。</summary>
    public bool IsRunning => ProcessId is not null;

    /// <summary>启动宿主；二进制不存在时只告警（不抛异常）。</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_process is not null || _disposed)
            {
                return;
            }

            if (!File.Exists(_options.BinaryPath))
            {
                _options.Log?.Invoke($"[SmartShareHostLauncher] 宿主文件不存在，跳过：{_options.BinaryPath}");
                return;
            }
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = _options.BinaryPath,
                // 工作目录取宿主所在目录：它按相对路径找 Assets\ 下的图标与配置
                WorkingDirectory = Path.GetDirectoryName(_options.BinaryPath) ?? Environment.CurrentDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            foreach (var (key, value) in _options.Environment)
            {
                startInfo.Environment[key] = value;
            }

            var process = Process.Start(startInfo);
            if (process is null)
            {
                _options.Log?.Invoke("[SmartShareHostLauncher] 启动宿主失败：进程句柄为空");
                return;
            }

            lock (_gate)
            {
                _process = process;
            }

            _options.Log?.Invoke($"[SmartShareHostLauncher] 宿主已启动，pid={process.Id}");
        }
        catch (Exception ex)
        {
            _options.Log?.Invoke($"[SmartShareHostLauncher] 启动宿主异常：{ex.Message}");
        }
    }

    /// <summary>轮询等待目标 Thrift 管道出现（默认 500 ms 一次）。</summary>
    public async Task<bool> WaitForPipeAsync(
        string pipeName,
        int timeoutMs = 10_000,
        CancellationToken cancellationToken = default)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (await UiServiceLauncher.PipeExistsAsync(pipeName).ConfigureAwait(false))
            {
                return true;
            }

            try
            {
                await Task.Delay(SmartShareProtocol.Timeouts.ProbeInterval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>结束宿主进程。</summary>
    public void Stop()
    {
        Process? child;
        lock (_gate)
        {
            child = _process;
            _process = null;
        }

        if (child is null)
        {
            return;
        }

        try
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: false);
            }
        }
        catch (Exception)
        {
            // 已经退出
        }
        finally
        {
            child.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }
}
