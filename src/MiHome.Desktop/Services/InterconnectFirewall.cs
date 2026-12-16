using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using MiHome.Interconnect.Hosting;
using MiHome.Interconnect.Xpm;

namespace MiHome.Desktop.Services;

/// <summary>
/// 互联入向防火墙的一次只读快照：哪些互联程序已经有放行规则、哪些被入向「阻止」规则挡住。
/// <para>
/// 读规则走 <c>HNetCfg.FwPolicy2</c>（只读，不需要管理员）；改规则必须提权，见
/// <see cref="InterconnectFirewall.RunElevatedAsync"/>。
/// </para>
/// </summary>
internal sealed record FirewallInboundStatus(
    bool Supported,
    int CurrentProfiles,
    IReadOnlyList<string> Programs,
    IReadOnlyList<string> AllowedPrograms,
    IReadOnlyList<string> BlockedPrograms,
    int OwnedRuleCount,
    string? Error)
{
    /// <summary>读不到防火墙时的占位值（界面按「未知」展示，不会显示成「已放行」）。</summary>
    public static readonly FirewallInboundStatus Unavailable = new(false, 0, [], [], [], 0, null);

    /// <summary>还没有任何入向允许规则覆盖的程序。</summary>
    public IReadOnlyList<string> MissingPrograms => Supported
        ? Programs.Where(program => !AllowedPrograms.Contains(program, StringComparer.OrdinalIgnoreCase)).ToArray()
        : [];

    /// <summary>是否需要补放行规则。</summary>
    public bool NeedsAllow => Supported && MissingPrograms.Count > 0;

    /// <summary>是否有指向互联程序的入向阻止规则（阻止优先于允许，必须删掉）。</summary>
    public bool HasBlocks => BlockedPrograms.Count > 0;

    /// <summary>是否存在由本应用创建的放行规则（决定「撤销放行」是否可点）。</summary>
    public bool HasOwnedRules => OwnedRuleCount > 0;

    /// <summary>给「运行环境」页看的一行状态。</summary>
    public string Detail
    {
        get
        {
            if (Error is { Length: > 0 } error)
            {
                return error;
            }

            if (!Supported)
            {
                return "无法读取 Windows 防火墙状态";
            }

            if (Programs.Count == 0)
            {
                return "未定位到小米电脑管家的互联程序，无法判断放行状态（先确认管家已安装）";
            }

            var parts = new List<string>(3)
            {
                $"生效配置：{InterconnectFirewall.DescribeProfiles(CurrentProfiles)}",
                MissingPrograms.Count == 0
                    ? $"入向放行：{Programs.Count} 个互联程序全部已放行"
                    : $"入向放行：{AllowedPrograms.Count}/{Programs.Count} 已放行，待放行 "
                      + string.Join("、", MissingPrograms.Select(Path.GetFileName)),
            };

            if (BlockedPrograms.Count > 0)
            {
                parts.Add(
                    $"存在入向拦截规则：{string.Join("、", BlockedPrograms.Select(Path.GetFileName))}"
                    + "（拦截优先于放行，入向流量会被直接丢弃）");
            }

            return string.Join("；", parts);
        }
    }
}

/// <summary>一次提权防火墙操作的结果。</summary>
internal sealed record FirewallElevatedOutcome(
    bool Cancelled,
    int ExitCode,
    int Allowed,
    int Unblocked,
    int Revoked,
    string? Error)
{
    public static FirewallElevatedOutcome Failure(string error) => new(false, -1, 0, 0, 0, error);
}

/// <summary>提权进程要执行的防火墙动作。</summary>
internal enum FirewallElevatedAction
{
    /// <summary>给缺失的互联程序补入向放行规则。</summary>
    Allow,

    /// <summary>删除指向互联程序的入向阻止规则。</summary>
    Unblock,

    /// <summary>删除本应用自己创建的放行规则。</summary>
    Revoke,

    /// <summary>一次授权同时做放行与清拦截（「运行环境」页的批量入口）。</summary>
    AllowAndUnblock,
}

/// <summary>
/// 设备互联的 Windows 防火墙入向规则管理。
/// <para>
/// **为什么要它**：互联的入向流量都是「对端连进本机」——手机 / 平板发文件走宿主开的 TCP 端口，
/// 妙享桌面的视频走 UDP（RTP）推给 <c>MiScreenShare.exe</c>。防火墙按**程序**放行入向：
/// 没有放行规则时包会在进入 socket 前被丢，表现为「通道能建立、对方一直等、本机没有任何提示」，
/// 妙享桌面则是「窗口能开、可操作、画面空白」。而一旦存在指向同一程序的入向「阻止」规则，
/// 阻止优先于允许，加放行规则也没用，必须先删掉那条规则。
/// </para>
/// <para>
/// **怎么做**：读 / 判走 <c>HNetCfg.FwPolicy2</c>（只读，普通权限即可）；改规则需要管理员，
/// 用 <c>runas</c> 把 MiHome 自己再拉一份（<c>--elevated-firewall-op …</c>），
/// 只改三件有明确边界的事：补放行、删指向互联程序的阻止规则、删本应用自己建的放行规则，
/// 做完把计数写回结果文件并立刻退出。不碰别人的规则、不改防火墙开关、不用 netsh / PowerShell。
/// </para>
/// <para>
/// 规则只认「程序路径完全相同」：界面上那些不绑程序的规则（商店应用 / 共享 / 端口级）对经典
/// Win32 进程无效，按它们判「已放行」会让界面显示通过、实际流量照样被丢。
/// </para>
/// </summary>
internal static class InterconnectFirewall
{
    /// <summary>本应用创建的放行规则统一用这个名字前缀，撤销时只删自己建的。</summary>
    public const string RuleNamePrefix = "MiHome.NET 互联放行";

    /// <summary>提权进程的识别开关（普通启动时不会出现）。</summary>
    public const string OperationSwitch = "--elevated-firewall-op";

    private const string PolicyProgId = "HNetCfg.FwPolicy2";
    private const string RuleProgId = "HNetCfg.FWRule";
    private const int ActionBlock = 0;
    private const int ActionAllow = 1;
    private const int DirectionInbound = 1;
    private const int ProtocolAny = 256;

    /// <summary>所有配置文件（域 / 专用 / 公用）都生效。</summary>
    private const int AllProfiles = 0x7FFFFFFF;

    private const string ResultOption = "--result";
    private const string ErrorPrefix = "error";
    private const int ErrorCancelled = 1223;

    /// <summary>提权进程只做几次 COM 调用，超过这个时间基本可以认为卡住了。</summary>
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// 需要入向放行的互联程序：管家宿主、投屏渲染、投屏接力、投屏音频，
    /// 以及小米互联服务的原生宿主 + 投屏进程（两套装法共用同一套规则增删逻辑）。
    /// 只在宿主目录里确实存在的才纳入管理，避免对着没装的功能加规则。
    /// </summary>
    public static readonly IReadOnlyList<string> ProgramNames =
    [
        "MiSmartShareHost.exe",
        "MiScreenShare.exe",
        "MiSmartShareHandoff.exe",
        "MiPCAudio.exe",
        NativeHostLocator.ExeName,
    ];

    /// <summary>按宿主目录解析出实际的互联程序路径（未安装时返回空）。</summary>
    public static IReadOnlyList<string> ResolvePrograms(string? hostPath = null)
    {
        var location = string.IsNullOrWhiteSpace(hostPath)
            ? XpmHostLocator.Locate()?.Path ?? NativeHostLocator.Locate()?.Path
            : hostPath;
        var directory = string.IsNullOrWhiteSpace(location) ? null : Path.GetDirectoryName(location);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            return [];
        }

        return ProgramNames
            .Select(name => Path.Combine(directory, name))
            .Where(File.Exists)
            .ToArray();
    }

    /// <summary>只读检测：当前生效配置下，互联程序哪些已放行、哪些被拦截（不需要管理员）。</summary>
    public static FirewallInboundStatus Check(string? hostPath = null)
    {
        var programs = ResolvePrograms(hostPath);
        if (!OperatingSystem.IsWindows())
        {
            return new FirewallInboundStatus(false, 0, programs, [], [], 0, "非 Windows 平台，无需配置防火墙");
        }

        try
        {
            return CheckCore(programs);
        }
        catch (Exception ex)
        {
            // 自检只是提示，任何异常都不能影响互联本身的流程。
            AppLog.Write($"互联防火墙自检失败：{ex.GetType().Name}: {ex.Message}");
            return new FirewallInboundStatus(false, 0, programs, [], [], 0, $"读取防火墙规则失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 提权（UAC）执行一次防火墙操作：拉第二份 MiHome 去做，结果通过临时文件回传。
    /// 用户取消 UAC 时返回 <see cref="FirewallElevatedOutcome.Cancelled"/>，不抛异常。
    /// </summary>
    public static async Task<FirewallElevatedOutcome> RunElevatedAsync(
        FirewallElevatedAction action,
        CancellationToken cancellationToken = default)
    {
        var executable = Environment.ProcessPath;
        if (string.IsNullOrEmpty(executable) || !File.Exists(executable))
        {
            return FirewallElevatedOutcome.Failure("无法定位 MiHome 可执行文件，不能申请管理员权限");
        }

        var resultPath = Path.Combine(Path.GetTempPath(), $"mihome-firewall-{Guid.NewGuid():N}.txt");
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = AppContext.BaseDirectory,
            Arguments = $"{OperationSwitch} {ActionName(action)} {ResultOption} \"{resultPath}\"",
        };

        AppLog.Write($"互联防火墙提权：{ActionName(action)}（exe={executable}）");

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return FirewallElevatedOutcome.Failure("无法启动提权进程，请手动检查 Windows 防火墙");
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(OperationTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return FirewallElevatedOutcome.Failure(
                    $"提权进程 {OperationTimeout.TotalSeconds:0} 秒内没有返回，请稍后刷新防火墙状态确认");
            }

            return ReadOutcome(resultPath, process.ExitCode);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            AppLog.Write("互联防火墙提权被取消：用户拒绝了 UAC 授权");
            return new FirewallElevatedOutcome(true, 0, 0, 0, 0, null);
        }
        catch (Exception ex)
        {
            AppLog.Error($"拉起防火墙提权进程失败（{ex.GetType().Name}，HResult={ex.HResult}）", ex);
            return FirewallElevatedOutcome.Failure($"提权执行失败：{ex.Message}");
        }
        finally
        {
            TryDelete(resultPath);
        }
    }

    /// <summary>
    /// 提权进程里的入口：命中 <see cref="OperationSwitch"/> 时执行动作并返回退出码，
    /// 否则返回 <c>null</c> 表示这是普通的用户启动。
    /// </summary>
    public static int? TryRunFromCommandLine(IReadOnlyList<string> arguments)
    {
        var index = IndexOf(arguments, OperationSwitch);
        if (index < 0)
        {
            return null;
        }

        var action = index + 1 < arguments.Count ? ParseAction(arguments[index + 1]) : null;
        var resultPath = OptionValue(arguments, ResultOption);
        var lines = new List<string>(3);
        var exitCode = 0;

        try
        {
            if (action is null)
            {
                exitCode = 1;
                lines.Add($"{ErrorPrefix}\t未知的防火墙动作");
            }
            else
            {
                Execute(action.Value, lines);
            }
        }
        catch (Exception ex)
        {
            exitCode = 1;
            lines.Add($"{ErrorPrefix}\t{ex.Message}");
        }
        finally
        {
            if (!string.IsNullOrEmpty(resultPath))
            {
                TryWrite(resultPath, lines);
            }
        }

        return exitCode;
    }

    /// <summary>给用户复制的等价命令（管理员 PowerShell / CMD 均可执行）。</summary>
    public static string BuildManualCommands(string? hostPath = null)
    {
        var programs = ResolvePrograms(hostPath);
        return programs.Count == 0
            ? @"netsh advfirewall firewall add rule name=""MiHome.NET 互联放行"" dir=in action=allow program=""<互联程序.exe>"" enable=yes profile=any"
            : string.Join(
                Environment.NewLine,
                programs.Select(program =>
                    $@"netsh advfirewall firewall add rule name=""{RuleNamePrefix}（{Path.GetFileNameWithoutExtension(program)}）"" "
                    + $@"dir=in action=allow program=""{program}"" enable=yes profile=any"));
    }

    /// <summary>三项操作必须在提权上下文里跑；逐项写回计数，单项失败不打断其余项。</summary>
    private static void Execute(FirewallElevatedAction action, List<string> lines)
    {
        var programs = ResolvePrograms();
        if (programs.Count == 0)
        {
            lines.Add($"{ErrorPrefix}\t未定位到小米电脑管家的互联程序，无法配置防火墙");
            return;
        }

        if (action is FirewallElevatedAction.Allow or FirewallElevatedAction.AllowAndUnblock)
        {
            AddAllowRules(programs, lines);
        }

        if (action is FirewallElevatedAction.Unblock or FirewallElevatedAction.AllowAndUnblock)
        {
            RemoveBlockRules(programs, lines);
        }

        if (action is FirewallElevatedAction.Revoke)
        {
            RevokeAllowRules(lines);
        }
    }

    /// <summary>给还没被允许的程序各补一条入向放行规则（同名旧规则先删后加，保证路径是最新的）。</summary>
    private static void AddAllowRules(IReadOnlyList<string> programs, List<string> lines)
    {
        var missing = Check().MissingPrograms;
        if (missing.Count == 0)
        {
            lines.Add("allow\t0");
            return;
        }

        dynamic policy = CreatePolicy();
        var ruleType = Type.GetTypeFromProgID(RuleProgId)
            ?? throw new InvalidOperationException("系统未提供 HNetCfg.FWRule，无法添加防火墙规则");

        var added = 0;
        foreach (var program in missing)
        {
            var name = $"{RuleNamePrefix}（{Path.GetFileNameWithoutExtension(program)}）";
            TryRemoveRule(policy, name);

            dynamic rule = Activator.CreateInstance(ruleType)!;
            rule.Name = name;
            rule.Description = "小米互联：放行小米电脑管家设备互联的入向流量";
            rule.ApplicationName = program;
            rule.Protocol = ProtocolAny;
            rule.Direction = DirectionInbound;
            rule.Action = ActionAllow;
            rule.Enabled = true;
            rule.Profiles = AllProfiles;
            rule.Grouping = "MiHome.NET";
            rule.EdgeTraversal = false;
            policy.Rules.Add(rule);
            added++;
            AppLog.Write($"互联防火墙：已放行 {program}");
        }

        lines.Add($"allow\t{added}");
    }

    /// <summary>删掉指向互联程序的入向阻止规则（阻止优先于允许，留着的话放行规则不生效）。</summary>
    private static void RemoveBlockRules(IReadOnlyList<string> programs, List<string> lines)
    {
        dynamic policy = CreatePolicy();
        var names = new List<string>(2);
        foreach (dynamic rule in policy.Rules)
        {
            // 动态调用不会给 out 参数做明确赋值，先初始化一次
            RuleView view = default;
            if (!TryReadRule(rule, out view))
            {
                continue;
            }

            if (view.Action == ActionBlock &&
                view.Direction == DirectionInbound &&
                view.Enabled &&
                view.Program is { } program &&
                programs.Contains(program, StringComparer.OrdinalIgnoreCase) &&
                view.Name is { Length: > 0 } name)
            {
                names.Add(name);
            }
        }

        var removed = 0;
        foreach (var name in names)
        {
            if (TryRemoveRule(policy, name))
            {
                removed++;
                AppLog.Write($"互联防火墙：已删除入向拦截规则 {name}");
            }
        }

        lines.Add($"unblock\t{removed}");
    }

    /// <summary>撤销本应用自己建的放行规则（按名字前缀识别，不动用户的规则）。</summary>
    private static void RevokeAllowRules(List<string> lines)
    {
        dynamic policy = CreatePolicy();
        var names = new List<string>(ProgramNames.Count);
        foreach (dynamic rule in policy.Rules)
        {
            // 动态调用不会给 out 参数做明确赋值，先初始化一次
            RuleView view = default;
            if (!TryReadRule(rule, out view))
            {
                continue;
            }

            if (view.Name is { Length: > 0 } name &&
                name.StartsWith(RuleNamePrefix, StringComparison.Ordinal))
            {
                names.Add(name);
            }
        }

        var removed = 0;
        foreach (var name in names)
        {
            if (TryRemoveRule(policy, name))
            {
                removed++;
                AppLog.Write($"互联防火墙：已撤销放行规则 {name}");
            }
        }

        lines.Add($"revoke\t{removed}");
    }

    private static FirewallInboundStatus CheckCore(IReadOnlyList<string> programs)
    {
        dynamic policy = CreatePolicy();
        var currentProfiles = Convert.ToInt32(policy.CurrentProfileTypes, CultureInfo.InvariantCulture);
        var allowed = new List<string>(programs.Count);
        var blocked = new List<string>(programs.Count);
        var owned = 0;

        foreach (dynamic rule in policy.Rules)
        {
            // 动态调用不会给 out 参数做明确赋值，先初始化一次
            RuleView view = default;
            if (!TryReadRule(rule, out view))
            {
                continue;
            }

            if (view.Name is { Length: > 0 } name &&
                name.StartsWith(RuleNamePrefix, StringComparison.Ordinal))
            {
                owned++;
            }

            var program = view.Program;
            if (!view.Enabled ||
                view.Direction != DirectionInbound ||
                (view.Profiles & currentProfiles) == 0 ||
                string.IsNullOrEmpty(program) ||
                !programs.Contains(program, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var target = view.Action switch
            {
                ActionAllow => allowed,
                ActionBlock => blocked,
                _ => null,
            };

            if (target is not null && !target.Contains(program, StringComparer.OrdinalIgnoreCase))
            {
                target.Add(program!);
            }
        }

        return new FirewallInboundStatus(true, currentProfiles, programs, allowed, blocked, owned, null);
    }

    /// <summary>读单条规则的属性；个别规则读不出来（损坏 / 权限不足）时返回 <c>false</c>，跳过即可。</summary>
    private static bool TryReadRule(dynamic rule, out RuleView view)
    {
        view = default;
        try
        {
            view = new RuleView(
                rule.Name as string,
                rule.ApplicationName as string,
                Convert.ToInt32(rule.Direction, CultureInfo.InvariantCulture),
                Convert.ToInt32(rule.Action, CultureInfo.InvariantCulture),
                Convert.ToBoolean(rule.Enabled, CultureInfo.InvariantCulture),
                Convert.ToInt32(rule.Profiles, CultureInfo.InvariantCulture));
            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException
            or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            return false;
        }
    }

    private static dynamic CreatePolicy()
    {
        var policyType = Type.GetTypeFromProgID(PolicyProgId)
            ?? throw new InvalidOperationException("系统未提供 HNetCfg.FwPolicy2（防火墙服务未运行？）");
        return Activator.CreateInstance(policyType)
            ?? throw new InvalidOperationException("无法创建防火墙策略对象");
    }

    private static bool TryRemoveRule(dynamic policy, string name)
    {
        try
        {
            policy.Rules.Remove(name);
            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException
            or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            // 规则本来就不存在（或已被删掉）：不算失败。
            return false;
        }
    }

    internal static string DescribeProfiles(int profiles)
    {
        var names = new List<string>(3);
        if ((profiles & 1) != 0)
        {
            names.Add("域");
        }

        if ((profiles & 2) != 0)
        {
            names.Add("专用");
        }

        if ((profiles & 4) != 0)
        {
            names.Add("公用");
        }

        return names.Count == 0 ? "未知" : string.Join("、", names);
    }

    private static string ActionName(FirewallElevatedAction action) => action switch
    {
        FirewallElevatedAction.Allow => "allow",
        FirewallElevatedAction.Unblock => "unblock",
        FirewallElevatedAction.Revoke => "revoke",
        _ => "allow+unblock",
    };

    private static FirewallElevatedAction? ParseAction(string value) => value.ToLowerInvariant() switch
    {
        "allow" => FirewallElevatedAction.Allow,
        "unblock" => FirewallElevatedAction.Unblock,
        "revoke" => FirewallElevatedAction.Revoke,
        "allow+unblock" or "all" => FirewallElevatedAction.AllowAndUnblock,
        _ => null,
    };

    private static FirewallElevatedOutcome ReadOutcome(string resultPath, int exitCode)
    {
        string[] lines;
        try
        {
            lines = File.Exists(resultPath) ? File.ReadAllLines(resultPath) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return FirewallElevatedOutcome.Failure($"读取提权结果失败：{ex.Message}");
        }

        var allowed = 0;
        var unblocked = 0;
        var revoked = 0;
        string? error = null;

        foreach (var line in lines)
        {
            var separator = line.IndexOf('\t');
            if (separator <= 0)
            {
                continue;
            }

            var key = line[..separator];
            var value = line[(separator + 1)..];
            switch (key)
            {
                case "allow" when int.TryParse(value, out var count):
                    allowed = count;
                    break;
                case "unblock" when int.TryParse(value, out var count):
                    unblocked = count;
                    break;
                case "revoke" when int.TryParse(value, out var count):
                    revoked = count;
                    break;
                case ErrorPrefix:
                    error = value;
                    break;
            }
        }

        return error is not null
            ? new FirewallElevatedOutcome(false, exitCode, allowed, unblocked, revoked, $"提权进程执行失败：{error}")
            : new FirewallElevatedOutcome(false, exitCode, allowed, unblocked, revoked, null);
    }

    private static string? OptionValue(IReadOnlyList<string> arguments, string option)
    {
        var index = IndexOf(arguments, option);
        return index < 0 || index + 1 >= arguments.Count ? null : arguments[index + 1];
    }

    private static int IndexOf(IReadOnlyList<string> arguments, string option)
    {
        for (var i = 0; i < arguments.Count; i++)
        {
            if (string.Equals(arguments[i], option, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static void TryWrite(string path, IEnumerable<string> lines)
    {
        try
        {
            File.WriteAllLines(path, lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 结果回传失败只能靠退出码与刷新后的状态判断，这里不再抛。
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

    /// <summary>单条规则的只读投影（dynamic 属性一次读完，避免反复跨界调用）。</summary>
    private readonly record struct RuleView(
        string? Name,
        string? Program,
        int Direction,
        int Action,
        bool Enabled,
        int Profiles);
}
