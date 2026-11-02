using MiHome.Interconnect.SmartShare;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// MiSmartShare 宿主定位与拉起的测试：
/// 随包（发布产物里的 smartshare/）优先、其次已安装的小米电脑管家，多版本取最高版本。
/// </summary>
public class SmartShareHostLocatorTests
{
    [Fact]
    public void Locate_PrefersBundledHost()
    {
        var bundled = Path.Combine("app", SmartShareHostLocator.BundleDirectoryName, SmartShareHostLocator.HostFileName);
        var installed = Path.Combine(
            "mi",
            SmartShareHostLocator.InstalledRelativeDirectory,
            "6.0.0.39",
            SmartShareHostLocator.InstalledShareDirectoryName,
            SmartShareHostLocator.HostFileName);

        var location = SmartShareHostLocator.Locate(
            baseDirectory: "app",
            fileExists: path => path == bundled || path == installed,
            enumerateDirectories: _ => [],
            probeRoots: ["mi"]);

        Assert.NotNull(location);
        Assert.Equal(bundled, location!.Path);
        Assert.Equal(SmartShareHostLocator.BundledSource, location.Source);
    }

    [Fact]
    public void Locate_FallsBackToInstalledPcManager()
    {
        var managerRoot = Path.Combine("mi", SmartShareHostLocator.InstalledRelativeDirectory);
        var version = Path.Combine(managerRoot, "6.0.0.39");
        var installed = Path.Combine(
            version,
            SmartShareHostLocator.InstalledShareDirectoryName,
            SmartShareHostLocator.HostFileName);

        var location = SmartShareHostLocator.Locate(
            baseDirectory: "app",
            fileExists: path => path == installed,
            enumerateDirectories: path => path == managerRoot ? [version] : [],
            probeRoots: ["mi"]);

        Assert.NotNull(location);
        Assert.Equal(installed, location!.Path);
        Assert.Equal(SmartShareHostLocator.InstalledSource, location.Source);
    }

    [Fact]
    public void Locate_PicksNewestInstalledVersion()
    {
        var root = Path.Combine("mi", SmartShareHostLocator.InstalledRelativeDirectory);
        var older = Path.Combine(root, "6.0.0.20");
        var newer = Path.Combine(root, "6.0.0.39");
        var expected = Path.Combine(
            newer,
            SmartShareHostLocator.InstalledShareDirectoryName,
            SmartShareHostLocator.HostFileName);

        var location = SmartShareHostLocator.Locate(
            baseDirectory: "app",
            fileExists: path => path == expected,
            enumerateDirectories: path => path == root ? [older, newer] : [],
            probeRoots: ["mi"]);

        Assert.NotNull(location);
        Assert.Equal(expected, location!.Path);
    }

    [Fact]
    public void Locate_ReturnsNullWhenNothingFound()
    {
        var location = SmartShareHostLocator.Locate(
            baseDirectory: "app",
            fileExists: _ => false,
            enumerateDirectories: _ => [],
            probeRoots: ["mi"]);

        Assert.Null(location);
    }

    [Fact]
    public void Location_ResolvesSiblingExecutablesBesideHost()
    {
        var hostPath = Path.Combine("app", "smartshare", SmartShareHostLocator.HostFileName);

        var location = new SmartShareHostLocation(hostPath, SmartShareHostLocator.BundledSource);

        Assert.Equal("MiSmartShareHandoff.exe", Path.GetFileName(location.HandoffExecutablePath));
        Assert.Equal("MiScreenShare.exe", Path.GetFileName(location.ScreenShareExecutablePath));
        Assert.Equal("MiSmartShareDevice.exe", Path.GetFileName(location.DeviceExecutablePath));
        Assert.Equal(Path.GetDirectoryName(hostPath), Path.GetDirectoryName(location.HandoffExecutablePath));
    }

    [Fact]
    public void Launcher_SkipsStartWhenBinaryMissing()
    {
        var launcher = new SmartShareHostLauncher(new SmartShareHostLauncherOptions
        {
            BinaryPath = Path.Combine("nowhere", SmartShareHostLocator.HostFileName),
        });

        launcher.Start();

        Assert.Null(launcher.ProcessId);
        Assert.False(launcher.IsRunning);
        launcher.Dispose();
    }
}
