using MiHome.Interconnect.Xpm;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 宿主子进程的「分功能放行」策略：设备互联 / 小米互传只留宿主，妙享桌面打开期间才放行媒体类子进程。
/// 判定是纯函数，路径全部取 6.0.0.39 的真实安装布局。
/// </summary>
public sealed class XpmChildProcessPolicyTests
{
    private const string HostDirectory =
        @"C:\Program Files\MI\XiaomiPCManager\6.0.0.39\MiSmartShare";

    [Theory]
    [InlineData("MiSmartShareHandoff", @"C:\Program Files\MI\XiaomiPCManager\6.0.0.39\MiSmartShare\MiSmartShareHandoff.exe")]
    [InlineData("MiScreenShare", @"C:\Program Files\MI\XiaomiPCManager\6.0.0.39\MiSmartShare\MiScreenShare.exe")]
    public void NonCastScenario_TerminatesInstalledMediaChildren(string processName, string executablePath)
    {
        Assert.True(XpmChildProcessPolicy.ShouldTerminate(processName, executablePath, HostDirectory, mediaAllowed: false));
    }

    [Theory]
    [InlineData("MiSmartShareHandoff", @"C:\Program Files\MI\XiaomiPCManager\6.0.0.39\MiSmartShare\MiSmartShareHandoff.exe")]
    [InlineData("MiScreenShare", @"C:\Program Files\MI\XiaomiPCManager\6.0.0.39\MiSmartShare\MiScreenShare.exe")]
    public void CastScenario_KeepsMediaChildren(string processName, string executablePath)
    {
        Assert.False(XpmChildProcessPolicy.ShouldTerminate(processName, executablePath, HostDirectory, mediaAllowed: true));
    }

    [Fact]
    public void AudioHelper_IsNeverTerminated()
    {
        // MiPCAudio 由宿主立即重生，抑制它会变成击杀—重生循环，且不会拉起投屏窗口。
        Assert.False(XpmChildProcessPolicy.ShouldTerminate(
            "MiPCAudio",
            @"C:\Program Files\MI\XiaomiPCManager\6.0.0.39\MiSmartShare\MiPCAudio.exe",
            HostDirectory,
            mediaAllowed: false));
    }

    [Fact]
    public void MediaChildOutsideHostDirectory_IsNotTerminated()
    {
        // 同名但不是电脑管家的进程：路径不在宿主目录，一律不动。
        Assert.False(XpmChildProcessPolicy.ShouldTerminate(
            "MiScreenShare",
            @"D:\OtherApp\MiScreenShare.exe",
            HostDirectory,
            mediaAllowed: false));
    }

    [Fact]
    public void UnknownPath_IsNotTerminated()
    {
        // 取不到 MainModule（权限不足等）时不冒误杀风险。
        Assert.False(XpmChildProcessPolicy.ShouldTerminate(
            "MiPCAudio",
            null,
            HostDirectory,
            mediaAllowed: false));
    }

    [Theory]
    [InlineData("MiSmartShareHost")]
    [InlineData("XiaomiHost")]
    [InlineData("MiSmartShare")]
    public void NonMediaChild_IsNeverTerminated(string processName)
    {
        Assert.False(XpmChildProcessPolicy.ShouldTerminate(
            processName,
            HostDirectory + @"\" + processName + ".exe",
            HostDirectory,
            mediaAllowed: false));
    }

    [Fact]
    public void MatchingIsCaseInsensitive()
    {
        Assert.True(XpmChildProcessPolicy.ShouldTerminate(
            "mismartsharehandoff",
            @"c:\program files\mi\xiaomipcmanager\6.0.0.39\mismartshare\mismartsharehandoff.exe",
            HostDirectory,
            mediaAllowed: false));

        Assert.True(XpmChildProcessPolicy.ShouldTerminate(
            "MiSmartShareHandoff",
            HostDirectory.ToUpperInvariant() + @"\MISCREENSHARE.EXE",
            HostDirectory,
            mediaAllowed: false));
    }

    [Fact]
    public void PolicyDefaultsToSuppressedAndNeverTerminatesWhileAllowed()
    {
        // 用不存在的安装目录：即便本机装了电脑管家并正在投屏，巡检也不会命中任何真实进程。
        var policy = new XpmChildProcessPolicy(@"C:\MiHomeTests\XpmPolicy\MiSmartShareHost.exe");

        Assert.False(policy.MediaAllowed);

        policy.SetMediaAllowed(true);
        Assert.True(policy.MediaAllowed);
        Assert.Equal(0, policy.Enforce());

        policy.SetMediaAllowed(false);
        Assert.False(policy.MediaAllowed);
        Assert.Equal(0, policy.Enforce());
    }
}
