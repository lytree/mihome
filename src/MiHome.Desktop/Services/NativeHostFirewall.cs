using System.Diagnostics;
using System.Runtime.Versioning;
using MiHome.Interconnect.Hosting;

namespace MiHome.Desktop.Services;

/// <summary>入站防火墙放行的判定结果。</summary>
public enum InboundFirewallVerdict
{
    /// <summary>无法判定（非 Windows / COM 不可用 / 读取异常）。</summary>
    Unknown,

    /// <summary>已有一条启用中的入站「允许」规则覆盖原生宿主 exe。</summary>
    Allowed,

    /// <summary>没有任何入站「允许」规则覆盖原生宿主 exe，接收会被系统静默丢弃。</summary>
    Blocked,
}

/// <summary>原生宿主 exe 的入站放行状态。</summary>
public sealed record InboundFirewallStatus(InboundFirewallVerdict Verdict, string Detail)
{
    public static InboundFirewallStatus Unknown(string detail) => new(InboundFirewallVerdict.Unknown, detail);

    public bool IsAllowed => Verdict == InboundFirewallVerdict.Allowed;

    public bool IsBlocked => Verdict == InboundFirewallVerdict.Blocked;
}

/// <summary>
/// 原生宿主 <c>MiPcContinuity.exe</c> 的 Windows 防火墙入站放行检查与一键放行。
/// <para>
/// 为什么需要它：手机 / 平板发文件给本机时，走的是「本机开一个 TCP 端口、对端连进来」的通道
/// （通道确认后原生会 <c>NotifyChannelServerCreated port=xxxxx</c>，随后对端连该端口发文件清单）。
/// Windows 防火墙按「程序」放行入站。系统安装的 HyperConnect 一般由官方安装器放行过，
/// 但升级换了版本目录、绿色解压或用户自定义路径时仍可能没有规则，
/// 于是：通道能建立、`getFileTransferStatus` 一直是 0 条、`transferArrived` 永远不来、
/// 对端约 19 秒后放弃并 `channel destroy manually`。发送方向（出站）不受影响。
/// </para>
/// <para>
/// 检查走 <c>HNetCfg.FwPolicy2</c>（只读，不需要管理员）；放行走 <c>netsh</c> 提权（需要 UAC）。
/// </para>
/// </summary>
public static partial class NativeHostFirewall
{
    /// <summary>netsh 规则的显示名；固定名字便于用户与排障时识别。</summary>
    public const string RuleName = "MiHome.NET 互联接收（MiPcContinuity）";

    private const int DirectionInbound = 1;   // NET_FW_RULE_DIRECTION_IN
    private const int ActionAllow = 1;        // NET_FW_ACTION_ALLOW

    /// <summary>检查某条 exe 路径是否已有入站放行；读取失败一律返回 <see cref="InboundFirewallVerdict.Unknown"/>。</summary>
    public static InboundFirewallStatus Check(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return InboundFirewallStatus.Unknown("未定位到原生宿主，跳过防火墙检查");
        }

        if (!OperatingSystem.IsWindows())
        {
            return InboundFirewallStatus.Unknown("非 Windows 平台");
        }

        try
        {
            return CheckCore(exePath);
        }
        catch (Exception ex)
        {
            return InboundFirewallStatus.Unknown($"读取防火墙规则失败：{ex.Message}");
        }
    }

    [SupportedOSPlatform("windows")]
    private static InboundFirewallStatus CheckCore(string exePath)
    {
        var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2", throwOnError: false);
        if (type is null || Activator.CreateInstance(type) is not { } policy)
        {
            return InboundFirewallStatus.Unknown("系统未提供 HNetCfg.FwPolicy2（防火墙服务未运行？）");
        }

        dynamic rules = ((dynamic)policy).Rules;
        var matched = new List<string>();
        var otherHostRules = new List<string>();

        foreach (dynamic rule in rules)
        {
            try
            {
                if ((int)rule.Direction != DirectionInbound || (int)rule.Action != ActionAllow || !(bool)rule.Enabled)
                {
                    continue;
                }

                // 只认「程序路径完全相同」的规则：界面上那些没绑程序的规则（Microsoft Store / Game Bar /
                // 文件和打印机共享 / UWP 包规则）都是 AppContainer 或端口级，对经典 Win32 进程无效，
                // 按它们判"已放行"会让启动检测直接跳过、于是永远不弹 UAC（2026-11-07 实际踩到）。
                var program = rule.ApplicationName as string;
                if (string.IsNullOrEmpty(program))
                {
                    continue;
                }

                if (string.Equals(program, exePath, StringComparison.OrdinalIgnoreCase))
                {
                    matched.Add(rule.Name as string ?? "(未命名规则)");
                }
                else if (IsHostExecutable(program))
                {
                    // 系统里为**别的** MiPcContinuity.exe（比如官方安装版）放行过：对当前这份不生效，
                    // 但值得写进状态里 —— 用户在设置页一眼能看出"放行过，只是放错了那份"。
                    otherHostRules.Add(program);
                }
            }
            catch
            {
                // 个别规则属性不可读（系统内置规则偶尔如此）：跳过，不影响其余判定。
            }
        }

        if (matched.Count > 0)
        {
            return new InboundFirewallStatus(
                InboundFirewallVerdict.Allowed,
                $"已放行（规则：{string.Join("、", matched.Distinct(StringComparer.OrdinalIgnoreCase))}）");
        }

        var hint = otherHostRules.Count == 0
            ? string.Empty
            : $"；注意已为另一份 MiPcContinuity.exe 放行（{string.Join("、", otherHostRules.Distinct(StringComparer.OrdinalIgnoreCase))}），" +
              "防火墙按路径匹配，这份仍需单独放行";

        return new InboundFirewallStatus(
            InboundFirewallVerdict.Blocked,
            "未放行：手机 / 平板发来的文件连接会被 Windows 防火墙静默丢弃" + hint);
    }

    /// <summary>该路径是否也是原生宿主（用于识别"放行了另一份 MiPcContinuity.exe"）。</summary>
    private static bool IsHostExecutable(string program)
        => string.Equals(Path.GetFileName(program), NativeHostLocator.ExeName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 提权添加一条入站放行规则（固定名字 + 任意配置文件）。返回是否已受理；
    /// <paramref name="message"/> 给出可直接复制的 netsh 命令或失败原因。
    /// </summary>
    public static bool TryAllowElevated(string? exePath, out string message)
        => TryAllow(exePath, out message, out _);

    /// <summary>
    /// 添加放行规则；<paramref name="userCanceled"/> 区分"用户点了 UAC 的否"（不该再自动弹）
    /// 与"规则没加上"（下次启动还可以再试）。
    /// </summary>
    public static bool TryAllow(string? exePath, out string message, out bool userCanceled)
    {
        message = string.Empty;
        userCanceled = false;

        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            message = "未找到原生宿主 exe，无法放行";
            return false;
        }

        if (!OperatingSystem.IsWindows())
        {
            message = "非 Windows 平台，无需放行";
            return false;
        }

        var arguments =
            "advfirewall firewall add rule " +
            $"name=\"{RuleName}\" " +
            "dir=in action=allow " +
            $"program=\"{exePath}\" " +
            "enable=yes profile=any";

        // 已经是管理员时直接跑，不弹 UAC（绿色包 / 调试时被提权启动的情况）。
        var alreadyElevated = IsElevated();

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "netsh.exe"),
                Arguments = arguments,
                // UseShellExecute 必须为 true 才会走 ShellExecute，`Verb="runas"` 才会被认；
                // 关掉它会静默降权执行，netsh 直接以 exit 1（请求的操作需要提升）失败、UAC 一次都不弹。
                UseShellExecute = true,
                Verb = alreadyElevated ? string.Empty : "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                message = BuildManualCommand(exePath);
                return false;
            }

            if (!process.WaitForExit(20_000))
            {
                message = "放行命令超时未返回，请手动执行：" + BuildManualCommand(exePath);
                return false;
            }

            if (process.ExitCode != 0)
            {
                message = $"放行失败（netsh exit {process.ExitCode}），请手动执行：" + BuildManualCommand(exePath);
                return false;
            }

            message = "已添加防火墙入站放行规则";
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // ERROR_CANCELLED：用户点了 UAC 的「否」。
            userCanceled = true;
            message = "已取消提权；可手动执行：" + BuildManualCommand(exePath);
            return false;
        }
        catch (Exception ex)
        {
            message = $"放行未完成：{ex.Message}。可手动执行：" + BuildManualCommand(exePath);
            return false;
        }
    }

    /// <summary>当前进程是否已提权（提权时加规则不必再弹 UAC）。</summary>
    internal static bool IsElevated()
    {
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(identity);
            return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }


    /// <summary>给用户复制的等价命令（管理员 PowerShell / CMD 均可执行）。</summary>
    public static string BuildManualCommand(string exePath)
        => $"netsh advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow program=\"{exePath}\" enable=yes profile=any";
}
