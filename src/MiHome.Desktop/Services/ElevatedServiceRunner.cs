using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MiHome.Desktop.Services;

/// <summary>一次提权批量启停的结果。</summary>
public sealed record ElevatedServiceOutcome(
    bool Cancelled,
    int ExitCode,
    IReadOnlyList<ServiceOperationResult> Results,
    string? Error)
{
    /// <summary>用户取消、提权进程异常或超时：整体不可用。</summary>
    public static ElevatedServiceOutcome Failure(string error, int exitCode = -1)
        => new(false, exitCode, [], error);
}

/// <summary>
/// 服务运行管理的提权通道。
/// <para>
/// **为什么需要**：<c>MAFSvr</c> / <c>DistributedService</c> / <c>handoff_service</c> / <c>dist_service</c>
/// 等都是 SYSTEM 身份的服务，普通权限下 <c>ControlService</c> 会直接返回错误 5（拒绝访问），
/// 界面上只能显示「需要管理员权限才能停止」，用户没有任何下手的地方。
/// </para>
/// <para>
/// **怎么做**：不新开进程、不引第三方，直接用 <c>runas</c> 把 MiHome 自己再拉一份，
/// 命令行带上 <c>--elevated-service-op start|stop --names a,b,c --result &lt;文件&gt;</c>。
/// 那份进程在 <see cref="MiHome.Desktop.App"/> 的 <c>OnLaunched</c> 最前面识别到这个开关，
/// 只做启停、把逐项结果写回文件、立刻退出，不建窗口、不连互联、不碰设置库。
/// 提权用的仍是 <see cref="InterconnectEnvironmentProbe.SetServiceRunning"/> 同一条 SCM 路径，
/// 因此成功 / 失败口径与普通权限下完全一致。
/// </para>
/// <para>
/// 只用于「启停服务」这一件事：不改服务注册、不改启动类型、不删安装目录。
/// </para>
/// </summary>
public static class ElevatedServiceRunner
{
    /// <summary>提权进程的识别开关（普通启动时不会出现）。</summary>
    public const string OperationSwitch = "--elevated-service-op";

    private const string NamesOption = "--names";
    private const string ResultOption = "--result";
    private const string ErrorPrefix = "error";
    private const string SuccessMark = "OK";

    /// <summary>提权进程只做几次 SCM 调用，超过这个时间基本可以认为卡住了。</summary>
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(90);

    private const uint TokenQuery = 0x0008;

    // TOKEN_INFORMATION_CLASS 里 TokenElevation = 20（返回 TOKEN_ELEVATION，DWORD 是否提权）；
    // 18 是 TokenElevationType，标准用户令牌也有非 0 值，不能用它判断提权
    private const int TokenElevation = 20;
    private const int ErrorCancelled = 1223;

    /// <summary>当前进程是否已带管理员令牌（已提权时不必再走 UAC）。</summary>
    public static bool IsElevated()
    {
        IntPtr token = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out token))
            {
                return false;
            }

            return GetTokenInformation(token, TokenElevation, out var elevated, sizeof(int), out _)
                && elevated != 0;
        }
        finally
        {
            if (token != IntPtr.Zero)
            {
                CloseHandle(token);
            }
        }
    }

    /// <summary>
    /// 申请管理员权限，对 <paramref name="names"/> 逐个执行启动 / 停止。
    /// 用户取消 UAC 时返回 <see cref="ElevatedServiceOutcome.Cancelled"/>，不抛异常。
    /// </summary>
    public static async Task<ElevatedServiceOutcome> RunAsync(
        IReadOnlyList<string> names,
        bool start,
        CancellationToken cancellationToken = default)
    {
        var targets = names.Where(IsValidServiceName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (targets.Length == 0)
        {
            return ElevatedServiceOutcome.Failure("没有需要提权处理的服务");
        }

        var executable = Environment.ProcessPath;
        if (string.IsNullOrEmpty(executable) || !File.Exists(executable))
        {
            return ElevatedServiceOutcome.Failure("无法定位 MiHome 可执行文件，不能申请管理员权限");
        }

        // 提权进程跑在另一个安全上下文里，结果只能通过文件回传（WinExe 没有可重定向的标准输出）
        var resultPath = Path.Combine(
            Path.GetTempPath(), $"mihome-service-{Guid.NewGuid():N}.txt");

        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = AppContext.BaseDirectory,
            Arguments =
                $"{OperationSwitch} {(start ? "start" : "stop")} "
                + $"{NamesOption} \"{string.Join(',', targets)}\" "
                + $"{ResultOption} \"{resultPath}\"",
        };

        AppLog.Write($"提权启停服务：{(start ? "启动" : "停止")} {string.Join(", ", targets)}（exe={executable}）");

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                AppLog.Warn("提权进程没有启动：Process.Start 返回 null");
                return ElevatedServiceOutcome.Failure("无法启动提权进程");
            }

            AppLog.Write($"提权进程已拉起：PID {process.Id}");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(OperationTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                AppLog.Warn($"提权进程 {process.Id} 超时未退出");
                return ElevatedServiceOutcome.Failure(
                    $"提权进程 {OperationTimeout.TotalSeconds:0} 秒内没有返回，请稍后刷新环境确认服务状态");
            }

            AppLog.Write($"提权进程已退出：PID {process.Id}，退出码 {process.ExitCode}");
            return ReadOutcome(resultPath, targets, process.ExitCode);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            AppLog.Write("提权被取消：用户拒绝了 UAC 授权");
            return new ElevatedServiceOutcome(true, 0, [], null);
        }
        catch (Exception ex)
        {
            AppLog.Error($"拉起提权进程失败（{ex.GetType().Name}，HResult={ex.HResult}）", ex);
            return ElevatedServiceOutcome.Failure($"提权执行失败：{ex.Message}");
        }
        finally
        {
            TryDelete(resultPath);
        }
    }

    /// <summary>
    /// 提权进程里的入口：命中 <see cref="OperationSwitch"/> 时执行启停并返回退出码，
    /// 否则返回 <c>null</c> 表示这是普通的用户启动。
    /// </summary>
    public static int? TryRunFromCommandLine(IReadOnlyList<string> arguments)
    {
        var index = IndexOfSwitch(arguments);
        if (index < 0)
        {
            return null;
        }

        // 开关后面紧跟动作词（start / stop），再往后才是 --names / --result
        var actionIndex = index + 1;
        var start = actionIndex >= arguments.Count
            || !string.Equals(arguments[actionIndex], "stop", StringComparison.OrdinalIgnoreCase);
        var names = (OptionValue(arguments, NamesOption) ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(IsValidServiceName)
            .ToArray();
        var resultPath = OptionValue(arguments, ResultOption);

        var lines = new List<string>();
        var exitCode = 0;
        try
        {
            foreach (var name in names)
            {
                var result = InterconnectEnvironmentProbe.SetServiceRunning(name, start);
                lines.Add(result.Success
                    ? $"{name}\t{SuccessMark}"
                    : $"{name}\t{result.Message ?? "未知错误"}");
            }
        }
        catch (Exception ex)
        {
            exitCode = 1;
            lines.Add($"{ErrorPrefix}\t{ex.Message}");
        }
        finally
        {
            if (resultPath is { Length: > 0 })
            {
                TryWrite(resultPath, lines);
            }
        }

        return exitCode;
    }

    private static ElevatedServiceOutcome ReadOutcome(string resultPath, string[] targets, int exitCode)
    {
        string[] lines;
        try
        {
            lines = File.Exists(resultPath) ? File.ReadAllLines(resultPath) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ElevatedServiceOutcome.Failure($"读取提权结果失败：{ex.Message}", exitCode);
        }

        var reported = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        string? error = null;
        foreach (var line in lines)
        {
            var separator = line.IndexOf('\t');
            if (separator <= 0)
            {
                continue;
            }

            var name = line[..separator];
            var detail = line[(separator + 1)..];
            if (string.Equals(name, ErrorPrefix, StringComparison.OrdinalIgnoreCase))
            {
                error = detail;
                continue;
            }

            reported[name] = detail == SuccessMark ? null : detail;
        }

        if (error is not null)
        {
            return ElevatedServiceOutcome.Failure($"提权进程执行失败：{error}", exitCode);
        }

        var results = targets
            .Select(name => reported.TryGetValue(name, out var detail)
                ? detail is null
                    ? ServiceOperationResult.Ok(name)
                    : new ServiceOperationResult(name, false, false, detail)
                : ServiceOperationResult.Failed(
                    name, $"{name}：提权进程没有返回结果（退出码 {exitCode}）"))
            .ToArray();

        return new ElevatedServiceOutcome(false, exitCode, results, null);
    }

    private static int IndexOfSwitch(IReadOnlyList<string> arguments)
    {
        for (var i = 0; i < arguments.Count; i++)
        {
            if (string.Equals(arguments[i], OperationSwitch, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>取 <c>--name value</c> / <c>--name=value</c> 两种写法的值。</summary>
    private static string? OptionValue(IReadOnlyList<string> arguments, string option)
    {
        var index = IndexOf(arguments, option);
        return index < 0 ? null : OptionValue(arguments, index);
    }

    private static string? OptionValue(IReadOnlyList<string> arguments, int index)
    {
        if (index < 0 || index + 1 >= arguments.Count)
        {
            return null;
        }

        var inline = arguments[index];
        var separator = inline.IndexOf('=');
        return separator > 0 ? inline[(separator + 1)..] : arguments[index + 1];
    }

    private static int IndexOf(IReadOnlyList<string> arguments, string option)
    {
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (string.Equals(argument, option, StringComparison.OrdinalIgnoreCase)
                || argument.StartsWith(option + "=", StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>服务名只允许常规字符：拼进命令行前先挡掉引号与空白。</summary>
    private static bool IsValidServiceName(string name)
        => name.Length > 0
            && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');

    private static void TryWrite(string path, IEnumerable<string> lines)
    {
        try
        {
            File.WriteAllLines(path, lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 结果回传失败只能靠退出码与刷新后的环境状态判断，这里不再抛。
        }
    }

    private static void TryDelete(string path)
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
            // 临时文件删不掉不影响结果
        }
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(
        IntPtr token, int informationClass, out int buffer, int bufferLength, out int returnLength);
}
