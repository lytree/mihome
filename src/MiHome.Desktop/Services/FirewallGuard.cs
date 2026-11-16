using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace MiHome.Desktop.Services;

/// <summary>防火墙自检结果：是否有入向「阻止」规则挡掉了妙享桌面的视频流。</summary>
internal sealed record FirewallBlockCheck(bool IsBlocked, IReadOnlyList<string> Programs, int CurrentProfiles)
{
    public static readonly FirewallBlockCheck NotBlocked = new(false, [], 0);

    /// <summary>给界面看的说明（未拦截时为空）。</summary>
    public string Message => IsBlocked
        ? $"Windows 防火墙有入向「阻止」规则指向 {string.Join(" / ", Programs)}（生效配置：{DescribeProfiles(CurrentProfiles)}）。"
          + "妙享桌面窗口能打开、也能操作，但手机画面会一直空白，需要先删掉这条规则。"
        : string.Empty;

    private static string DescribeProfiles(int profiles)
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
}

/// <summary>清理防火墙拦截规则的结果。</summary>
internal sealed record FirewallRepairResult(bool Succeeded, string Message);

/// <summary>
/// 妙享桌面的防火墙自检与修复。
/// <para>
/// 背景：手机的投屏视频走 UDP（RTP）入向推给 <c>MiScreenShare.exe</c>。Windows 防火墙里
/// 一旦存在指向它的入向「阻止」规则（多来自防火墙弹窗被点了「取消」，名字是
/// <c>TCP/UDP Query User{…}</c>），包会在进入 socket 前被丢掉：网卡能看到流量，sink 收不到，
/// 解码器一帧都解不出来，于是「窗口打开、可操作、画面空白」。阻止规则优先于允许规则，
/// 所以必须把阻止规则删掉，加允许规则没用。
/// </para>
/// </summary>
internal static class FirewallGuard
{
    private const string PolicyProgId = "HNetCfg.FwPolicy2";
    private const int ActionBlock = 0;
    private const int DirectionInbound = 1;
    private const string ScreenShareExecutable = "MiScreenShare.exe";

    /// <summary>查当前生效配置下是否有指向 <c>MiScreenShare.exe</c> 的入向阻止规则（只读，不需要管理员）。</summary>
    public static FirewallBlockCheck CheckSharedDesktop()
    {
        try
        {
            var policyType = Type.GetTypeFromProgID(PolicyProgId);
            if (policyType is null)
            {
                return FirewallBlockCheck.NotBlocked;
            }

            dynamic policy = Activator.CreateInstance(policyType)!;
            var currentProfiles = Convert.ToInt32(policy.CurrentProfileTypes, CultureInfo.InvariantCulture);
            var programs = new List<string>(2);
            foreach (var rule in policy.Rules)
            {
                if (!IsActiveBlockRule(rule, currentProfiles))
                {
                    continue;
                }

                var program = (string?)rule.ApplicationName;
                if (string.IsNullOrWhiteSpace(program) ||
                    !program.EndsWith(ScreenShareExecutable, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!programs.Contains(program, StringComparer.OrdinalIgnoreCase))
                {
                    programs.Add(program);
                }
            }

            if (programs.Count == 0)
            {
                return FirewallBlockCheck.NotBlocked;
            }

            AppLog.Write($"妙享桌面防火墙自检：命中入向阻止规则 {string.Join("；", programs)}（配置位 {currentProfiles}）");
            return new FirewallBlockCheck(true, programs, currentProfiles);
        }
        catch (Exception ex)
        {
            // 自检只是提示，任何异常都不能影响妙享桌面本身的流程。
            AppLog.Write($"妙享桌面防火墙自检失败：{ex.GetType().Name}: {ex.Message}");
            return FirewallBlockCheck.NotBlocked;
        }
    }

    /// <summary>
    /// 提权（UAC）删除指向 <c>MiScreenShare.exe</c> 的入向阻止规则。
    /// <para>删规则需要管理员，普通权限下只能给出提示；这里由用户在界面上显式点击触发。</para>
    /// </summary>
    public static async Task<FirewallRepairResult> RemoveBlockRulesAsync()
    {
        const string script = """
            $ErrorActionPreference = 'Stop'
            $removed = 0
            Get-NetFirewallRule -ErrorAction Stop |
                Where-Object { $_.Direction -eq 'Inbound' -and $_.Action -eq 'Block' } |
                ForEach-Object {
                    $app = ($_ | Get-NetFirewallApplicationFilter).Program
                    if ($app -and $app.EndsWith('\MiScreenShare.exe', [System.StringComparison]::OrdinalIgnoreCase)) {
                        Remove-NetFirewallRule -Name $_.Name
                        $removed++
                    }
                }
            Write-Output $removed
            """;

        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var startInfo = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
        };

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return new FirewallRepairResult(false, "无法启动提权进程，请手动检查 Windows 防火墙");
            }

            await process.WaitForExitAsync().ConfigureAwait(false);
            return process.ExitCode == 0
                ? new FirewallRepairResult(true, "已删除防火墙里的拦截规则")
                : new FirewallRepairResult(false, $"清理防火墙规则的提权进程退出码 {process.ExitCode}");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new FirewallRepairResult(false, "已取消管理员授权，防火墙规则未修改");
        }
        catch (Exception ex)
        {
            return new FirewallRepairResult(false, $"清理失败：{ex.Message}");
        }
    }

    private static bool IsActiveBlockRule(dynamic rule, int currentProfiles)
    {
        if (!Convert.ToBoolean(rule.Enabled, CultureInfo.InvariantCulture))
        {
            return false;
        }

        if (Convert.ToInt32(rule.Action, CultureInfo.InvariantCulture) != ActionBlock)
        {
            return false;
        }

        if (Convert.ToInt32(rule.Direction, CultureInfo.InvariantCulture) != DirectionInbound)
        {
            return false;
        }

        var ruleProfiles = Convert.ToInt32(rule.Profiles, CultureInfo.InvariantCulture);
        return (ruleProfiles & currentProfiles) != 0;
    }
}
