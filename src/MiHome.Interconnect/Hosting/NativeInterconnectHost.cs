using System.Diagnostics;
using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;
using MiHome.Interconnect.Transport;

namespace MiHome.Interconnect.Hosting;

/// <summary>原生宿主接入配置。</summary>
public sealed record NativeInterconnectHostOptions
{
    /// <summary>显式 exe 路径或安装目录；为空时走自动定位。</summary>
    public string? HostPath { get; init; }

    /// <summary>管道名；默认按 HC 规则 <c>miclaw-interconnect-&lt;md5(用户名)&gt;</c>。</summary>
    public string? PipeName { get; init; }

    public string? UserName { get; init; }

    /// <summary>是否拉起宿主；测试可关掉只等外部连接。</summary>
    public bool AutoLaunch { get; init; } = true;

    public TimeSpan StartTimeout { get; init; } = TimeSpan.FromSeconds(20);

    public string ServerVersion { get; init; } = "0.3.0";

    public Action<string>? Log { get; init; }
}

/// <summary>
/// HC 原生宿主接入：C# 作 JSON-RPC 服务端，拉起 <c>MiPcContinuity.exe</c>，
/// 等原生以 <c>continuity-runtime</c> 完成握手后即可反向调用 <c>interconnect.*</c>。
/// </summary>
public sealed class NativeInterconnectHost : IInterconnectCaller, IAsyncDisposable
{
    /// <summary>本进程拉起过的宿主 pid；进程退出兜底时按 pid 结束，避免残留占住单实例槽位。</summary>
    private static readonly ConcurrentDictionary<int, byte> OwnedHostPids = new();

    private readonly NativeInterconnectHostOptions _options;
    private readonly JsonRpcServerHost _server;
    private Process? _process;

    public NativeInterconnectHost(NativeInterconnectHostOptions? options = null)
        : this(options, null)
    {
    }

    /// <summary>测试注入口（用进程内接入器代替命名管道）。</summary>
    public NativeInterconnectHost(NativeInterconnectHostOptions? options, IRpcAcceptor? acceptor)
    {
        _options = options ?? new NativeInterconnectHostOptions();
        PipeName = _options.PipeName ?? InterconnectProtocol.PipeNameFor(_options.UserName ?? Environment.UserName);

        var serverOptions = new JsonRpcServerOptions
        {
            ServerVersion = _options.ServerVersion,
        };
        _server = new JsonRpcServerHost(acceptor ?? new NamedPipeAcceptor(PipeName), serverOptions);
        _server.Notification += (topic, payload) => Notification?.Invoke(topic, payload);
        _server.ClientConnected += info =>
        {
            if (info.ClientId == InterconnectProtocol.DefaultClientId) Session = info;
            ClientConnected?.Invoke(info);
        };
        _server.ClientDisconnected += info =>
        {
            if (Session == info)
            {
                Session = null;
            }

            ClientDisconnected?.Invoke(info);
        };
        RegisterInboundHandlers();
    }

    public string PipeName { get; }

    public NativeHostLocation? Location { get; private set; }

    public JsonRpcSessionInfo? Session { get; private set; }

    public bool IsConnected => Session is not null;

    public string? LastError { get; private set; }

    public event Action<string, JsonNode?>? Notification;

    public event Action<JsonRpcSessionInfo>? ClientConnected;

    public event Action<JsonRpcSessionInfo>? ClientDisconnected;

    public IReadOnlyList<JsonRpcSessionInfo> Sessions => _server.Sessions;

    public void Handle(string method, Func<JsonObject?, Task<JsonNode?>> handler) => _server.Handle(method, handler);

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _server.StartAsync(cancellationToken).ConfigureAwait(false);

        if (_options.AutoLaunch)
        {
            Location = NativeHostLocator.Locate(_options.HostPath);
            if (Location is null)
            {
                LastError = "未找到 MiPcContinuity.exe（HyperConnect 原生宿主）";
                throw new InterconnectException(
                    InterconnectErrors.NativeHostNotFound,
                    "未找到 HyperConnect 原生宿主；请安装小米互联服务或指定 MiPcContinuity.exe 路径");
            }

            _options.Log?.Invoke($"定位原生宿主：{Location.Path}（{Location.Source}）");

            // 宿主是全局单实例：先确认槽位空着，否则拉起的那个会 exit 0，再等 20s 只会误报「没握手」。
            await EnsureHostSlotFreeAsync(cancellationToken).ConfigureAwait(false);

            _process = NativeHostLauncher.Start(Location.Path, PipeName, _options.Log);
            OwnedHostPids.TryAdd(_process.Id, 0);
        }

        try
        {
            Session = await WaitForHandshakeAsync(cancellationToken).ConfigureAwait(false);
            LastError = null;
            _options.Log?.Invoke($"原生宿主已握手：{Session.ClientId} ({Session.ClientVersion})");
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.NativeHostBusy)
        {
            KillProcess();
            throw;
        }
        catch (InterconnectException ex)
        {
            // 握手超时基本都是宿主侧状态问题，把可能的原因写进错误里，别只报"20 秒没握手"
            var hint = DescribeHandshakeFailure();
            LastError = ex.Message + hint;
            _options.Log?.Invoke($"握手失败诊断：{hint}");
            KillProcess();
            if (hint.Length == 0)
            {
                throw;
            }

            throw new InterconnectException(ex.Code, ex.Message + hint);
        }
    }

    /// <summary>
    /// 拉起前检查宿主槽位：原生宿主是全局单实例，已被占用时**不要**再去拉起，
    /// 直接把「谁占着、怎么解」写进异常。
    /// </summary>
    private async Task EnsureHostSlotFreeAsync(CancellationToken cancellationToken)
    {
        var running = NativeHostGuard.RunningHosts();
        var officialClientRunning = NativeHostGuard.IsOfficialClientRunning();
        if (running.Count == 0 && !officialClientRunning)
        {
            return;
        }

        // 上一会话自己拉起的残留（Dispose 里已请求结束）：给它一点时间自然退出，
        // 不要一上来就判死刑——刚点「重新连接」时最容易撞上这个窗口。
        if (!officialClientRunning &&
            running.All(host => NativeHostGuard.IsSameExecutable(host.ExecutablePath, Location?.Path)))
        {
            var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(3);
            while (DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(150, cancellationToken).ConfigureAwait(false);
                running = NativeHostGuard.RunningHosts();
                if (running.Count == 0)
                {
                    return;
                }
            }
        }

        var message = NativeHostGuard.DescribeConflict(
                          Location?.Path ?? string.Empty,
                          running,
                          officialClientRunning)
                      ?? "原生宿主 MiPcContinuity.exe 已在运行（全局单实例），无法再拉起一个实例";

        LastError = message;
        _options.Log?.Invoke($"原生宿主被占用：{message}");
        throw new InterconnectException(InterconnectErrors.NativeHostBusy, message);
    }

    /// <summary>
    /// 等握手，同时盯着拉起的宿主是否秒退：单实例被占时原生就是 exit 0 静默退出，
    /// 两条路赛跑能立刻拿到真实原因，又不必为了探测多等一段固定时间。
    /// </summary>
    private async Task<JsonRpcSessionInfo> WaitForHandshakeAsync(CancellationToken cancellationToken)
    {
        var handshake = _server.WaitForHandshakeAsync(
            InterconnectProtocol.DefaultClientId,
            _options.StartTimeout,
            cancellationToken);

        var process = _process;
        if (process is null)
        {
            return await handshake.ConfigureAwait(false);
        }

        using var exitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var exitSignal = CreateExitSignal(process, exitCts.Token);
        var completed = await Task.WhenAny(handshake, exitSignal).ConfigureAwait(false);
        if (completed == exitSignal)
        {
            throw BuildLaunchedProcessExitedException(process);
        }

        return await handshake.ConfigureAwait(false);
    }

    /// <summary>进程退出时完成的信号；取消（非真实退出）时保持未完成，交给调用方丢弃。</summary>
    private static Task CreateExitSignal(Process process, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(
            async () =>
            {
                try
                {
                    await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                    tcs.TrySetResult();
                }
                catch
                {
                    // 取消或进程对象已释放：不算退出。
                }
            },
            CancellationToken.None);
        return tcs.Task;
    }

    private InterconnectException BuildLaunchedProcessExitedException(Process process)
    {
        var exitCode = TryReadExitCode(process);
        var running = NativeHostGuard.RunningHosts(process.Id);
        var conflict = NativeHostGuard.DescribeConflict(
            Location?.Path ?? string.Empty,
            running,
            NativeHostGuard.IsOfficialClientRunning());

        var message = conflict
            ?? $"原生宿主启动后立即退出（exit code {exitCode}），没有留在运行状态；" +
               "通常是缺少同目录依赖、被杀软拦截，或上一次会话异常结束，重启 MiPcContinuityService 后重试。";

        LastError = message;
        _options.Log?.Invoke($"原生宿主秒退：{message}");
        return new InterconnectException(
            conflict is null ? InterconnectErrors.NativeHostNotReady : InterconnectErrors.NativeHostBusy,
            message);
    }

    private static int? TryReadExitCode(Process process)
    {
        try
        {
            return process.ExitCode;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 原生宿主是单实例的：已有一个 <c>MiPcContinuity.exe</c> 在跑时，新拉起的那个会立刻退出；
    /// 上一会话异常结束（强杀 / 崩溃）后，宿主还可能启动成功但不再连回本机管道。
    /// 这两种都不属于"没装 HyperConnect"，要单独说明，否则用户只会看到握手超时。
    /// </summary>
    private string DescribeHandshakeFailure()
    {
        if (!_options.AutoLaunch)
        {
            return string.Empty;
        }

        var launched = _process;
        var exited = launched is { HasExited: true };
        var others = NativeHostGuard.RunningHosts(launched?.Id);

        if (others.Count > 0)
        {
            var conflict = NativeHostGuard.DescribeConflict(
                Location?.Path ?? string.Empty,
                others,
                NativeHostGuard.IsOfficialClientRunning());
            if (conflict is not null)
            {
                return $"（{conflict}）";
            }
        }

        if (exited)
        {
            return "（原生宿主启动后立即退出：系统里已有另一个 MiPcContinuity 实例在运行，" +
                   "结束它或重启 MiPcContinuityService 后重试）";
        }

        return "（宿主已启动但没有连回本机管道；上一会话可能异常结束，" +
               "请重启 MiPcContinuityService 或重启系统后重试）";
    }

    public Task<JsonNode?> CallAsync(
        string method,
        JsonObject? parameters,
        int? timeoutMs,
        CancellationToken cancellationToken)
        => _server.CallAsync(method, parameters, timeoutMs, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        // 先结束自己拉起的宿主：它是全局单实例，留在系统里会让下一次连接拿不到握手槽位；
        // 而且关服务端可能要等连接自然断开，放在后面会拖慢退出甚至来不及执行。
        KillProcess();
        await _server.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// 进程退出兜底：结束本进程拉起过的全部宿主。用于窗口关闭、异常退出等没走到
    /// <see cref="DisposeAsync"/> 的路径，保证 MiPcContinuity 不会残留。
    /// </summary>
    public static void KillOwnedHosts()
    {
        foreach (var pid in OwnedHostPids.Keys)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(3000);
                }
            }
            catch
            {
                // 已退出或无权结束：忽略。
            }
            finally
            {
                OwnedHostPids.TryRemove(pid, out _);
            }
        }
    }

    private void RegisterInboundHandlers()
    {
        // 原生 → 桌面：握手后的 hello/ping 保活；只做回执与转发，不在这里定义新语义。
        _server.Handle(InterconnectMethods.Hello, parameters =>
        {
            var result = new JsonObject
            {
                ["protocolVersion"] = InterconnectProtocol.ProtocolVersion,
                ["hostVersion"] = _options.ServerVersion,
                ["platform"] = OperatingSystem.IsWindows() ? "win32" : "unknown",
                ["capabilities"] = new JsonArray(
                    InterconnectProtocol.HelloCapabilities.Select(c => (JsonNode)c).ToArray()),
                ["helloId"] = parameters?["helloId"]?.DeepClone(),
            };

            Notification?.Invoke(
                "interconnect.helloFromClient",
                new JsonObject { ["clientVersion"] = parameters?["clientVersion"]?.DeepClone() });
            return Task.FromResult<JsonNode?>(result);
        });

        _server.Handle(InterconnectMethods.Ping, parameters => Task.FromResult<JsonNode?>(new JsonObject
        {
            ["ts"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ["clientTs"] = parameters?["clientTs"]?.DeepClone(),
        }));

        _server.Handle(InterconnectMethods.Login, _ =>
        {
            Notification?.Invoke("interconnect.loginRequested", new JsonObject());
            return Task.FromResult<JsonNode?>(new JsonObject { ["accepted"] = true });
        });

        _server.Handle(InterconnectMethods.Logout, _ =>
        {
            Notification?.Invoke("interconnect.logoutRequested", new JsonObject());
            return Task.FromResult<JsonNode?>(new JsonObject { ["accepted"] = true });
        });

        _server.Handle(InterconnectMethods.NotifyAction, parameters =>
        {
            Notification?.Invoke(InterconnectMethods.NotifyAction, parameters?.DeepClone());
            return Task.FromResult<JsonNode?>(new JsonObject { ["accepted"] = true });
        });
    }

    private void KillProcess()
    {
        if (_process is null)
        {
            return;
        }

        var pid = _process.Id;
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(3000);
            }
        }
        catch
        {
            // 宿主已退出或无权结束进程：忽略。
        }
        finally
        {
            _process.Dispose();
            _process = null;
            OwnedHostPids.TryRemove(pid, out _);
        }
    }
}

/// <summary>按 HC 参数拉起原生宿主（<c>--socket</c> + 环境变量）。</summary>
public static class NativeHostLauncher
{
    public static Process Start(string executablePath, string pipeName, Action<string>? log = null)
    {
        // 逆向记录的实际参数是 --socket <\\.\pipe\...> + MICLAW_INTERCONNECT_sock。
        // 注意：2.0.5.610 的宿主**不读**这两个参数，只会去连固定的
        // \\.\pipe\miclaw-interconnect-generic-<md5(用户名)>（本端 PipeNameFor 默认就是它）；
        // 参数照传只为兼容 2.0.3.x 一类旧宿主。
        var socketPath = pipeName.StartsWith(@"\\.\pipe\", StringComparison.OrdinalIgnoreCase)
            ? pipeName
            : @"\\.\pipe\" + pipeName;

        // 有日志通道时才重定向：原生宿主的 stdout/stderr 里带 [FileAdapter] 之类的排障原文。
        // 没有日志通道就不重定向，否则读不完的管道缓冲区会把原生宿主写阻塞。
        var redirect = log is not null;

        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(executablePath) ?? string.Empty,
            RedirectStandardOutput = redirect,
            RedirectStandardError = redirect,
        };
        startInfo.ArgumentList.Add("--socket");
        startInfo.ArgumentList.Add(socketPath);
        startInfo.Environment["MICLAW_INTERCONNECT_sock"] = socketPath;
        startInfo.Environment["MICLAW_INTERCONNECT_SOCK"] = socketPath;
        startInfo.Environment["MICLAW_INTERCONNECT_NATIVE_HOST"] = "1";

        var process = Process.Start(startInfo) ??
            throw new InterconnectException(
                InterconnectErrors.NativeHostNotReady,
                "无法启动原生互联宿主进程");

        if (redirect)
        {
            Forward(process, log!);
        }

        log?.Invoke($"已拉起原生宿主 pid={process.Id} socket={socketPath}");
        return process;
    }

    /// <summary>
    /// 把原生宿主的 stdout/stderr 逐行转发到 <paramref name="log"/>。
    /// 必须用异步事件读取，读线程在管道关闭前一直挂着，不会和 <see cref="Process.Dispose"/> 抢锁。
    /// </summary>
    private static void Forward(Process process, Action<string> log)
    {
        process.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                log($"[native-host stdout] {e.Data}");
            }
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                log($"[native-host stderr] {e.Data}");
            }
        };

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }
}
