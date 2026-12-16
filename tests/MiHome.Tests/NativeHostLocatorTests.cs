using MiHome.Interconnect.Hosting;
using Xunit;

namespace MiHome.Tests;

public sealed class NativeHostLocatorTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "mihome-hc-" + Guid.NewGuid().ToString("n"));

    public NativeHostLocatorTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch
        {
            // 清理失败不影响结论。
        }
    }

    [Fact]
    public void LocateUnderRoot_PicksHighestVersionUnderHyperConnect()
    {
        CreateHost("2.0.4.577");
        var newest = CreateHost("2.0.5.610");

        var location = NativeHostLocator.LocateUnderRoot(_root, "测试根");

        Assert.NotNull(location);
        Assert.Equal(newest, location!.Path);
        Assert.Equal("2.0.5.610", location.VersionDirectory);
    }

    [Fact]
    public void LocateUnderRoot_SkipsVersionDirectoriesWithoutHost()
    {
        CreateHost("2.0.4.577");
        Directory.CreateDirectory(Path.Combine(_root, "HyperConnect", "2.0.6.700", "resources"));

        var location = NativeHostLocator.LocateUnderRoot(_root, "测试根");

        Assert.NotNull(location);
        Assert.EndsWith(
            Path.Combine("2.0.4.577", "resources", "native-interconnect", "win32", "MiPcContinuity.exe"),
            location!.Path,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Locate_ConfiguredVersionDirectoryResolvesHost()
    {
        var expected = CreateHost("2.0.5.610");
        var versionDirectory = Path.GetDirectoryName(expected) is null
            ? _root
            : Path.Combine(_root, "HyperConnect", "2.0.5.610");

        var location = NativeHostLocator.Locate(versionDirectory);

        Assert.NotNull(location);
        Assert.Equal(expected, location!.Path);
        Assert.Equal("配置", location.Source);
    }

    [Fact]
    public void Locate_ConfiguredNonHostExecutableIsIgnored()
    {
        var other = Path.Combine(_root, "MiScreenShare.exe");
        File.WriteAllBytes(other, []);

        var location = NativeHostLocator.Locate(other);

        // 配置项指向的不是宿主 exe 时不能直接采信；返回的只能是系统里的真实安装（与本次配置无关）。
        Assert.NotEqual(other, location?.Path);
        Assert.NotEqual("配置", location?.Source);
    }

    [Fact]
    public void LocateUnderRoot_MissingRootReturnsNull()
        => Assert.Null(NativeHostLocator.LocateUnderRoot(Path.Combine(_root, "不存在"), "测试根"));

    private string CreateHost(string version)
    {
        var directory = Path.Combine(_root, "HyperConnect", version, "resources", "native-interconnect", "win32");
        Directory.CreateDirectory(directory);
        var exe = Path.Combine(directory, "MiPcContinuity.exe");
        File.WriteAllBytes(exe, []);
        return exe;
    }
}
