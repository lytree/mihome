using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Hosting;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;
using MiHome.Interconnect.Transport;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 原生互联宿主（MiPcContinuity.exe）接入与投屏窗口嵌入策略的测试：
/// 宿主定位三级回落、C# 侧作为 JSON-RPC 服务端的反向调用 / 事件转发、投屏窗口选择。
/// </summary>
public class NativeHostTests
{
    private static readonly string HostExe = Path.Combine("resources", "native-interconnect", "win32", "MiPcContinuity.exe");

    // ---- NativeHostLocator：显式配置 ----

    [Fact]
    public void Locator_UsesConfiguredExecutableFirst()
    {
        var configured = Path.Combine("custom", NativeHostLocator.HostFileName);
        var options = Options(
            configured,
            [configured, Relative(Path.Combine("custom", "HyperConnect", "9.9.9"))],
            appPath: Path.Combine("registry", NativeHostLocator.HostFileName));

        var location = NativeHostLocator.Locate(options);

        Assert.NotNull(location);
        Assert.Equal(configured, location!.Path);
        Assert.Equal("configured", location.Source);
    }

    [Fact]
    public void Locator_ExpandsConfiguredInstallDirectory()
    {
        var configured = Path.Combine("custom", "HyperConnect", "2.0.3.566");
        var options = Options(configured, [Relative(configured)]);

        var location = NativeHostLocator.Locate(options);

        Assert.NotNull(location);
        Assert.Equal(Relative(configured), location!.Path);
        Assert.Equal("configured", location.Source);
    }

    [Fact]
    public void Locator_ExpandsConfiguredNativeInterconnectDirectory()
    {
        var configured = Path.Combine("custom", "native-interconnect");
        var expected = Path.Combine(configured, "win32", NativeHostLocator.HostFileName);
        var options = Options(configured, [expected]);

        var location = NativeHostLocator.Locate(options);

        Assert.NotNull(location);
        Assert.Equal(expected, location!.Path);
    }

    // ---- NativeHostLocator：注册表与目录扫描 ----

    [Fact]
    public void Locator_PrefersAppPathsOverInstallPath()
    {
        var appPath = Path.Combine("mi", "HyperConnect", "2.0.3.566", HostExe);
        var installPath = Path.Combine("mi", "XiaomiPCManager", "6.0.0.39");
        var installVersion = Path.Combine(installPath, "HyperConnect", "2.0.3.566");

        var options = Options(
            configuredPath: null,
            existing: [appPath, Relative(installVersion)],
            enumerate: path => path == Path.Combine(installPath, "HyperConnect") ? [installVersion] : [],
            appPath: appPath,
            installPath: installPath);

        var location = NativeHostLocator.Locate(options);

        Assert.NotNull(location);
        Assert.Equal(appPath, location!.Path);
        Assert.Equal("registry:app-paths", location.Source);
    }

    [Fact]
    public void Locator_FallsBackToPcManagerInstallPathScan()
    {
        var installPath = Path.Combine("mi", "XiaomiPCManager", "6.0.0.39");
        var hyperConnect = Path.Combine(installPath, "HyperConnect");
        var version = Path.Combine(hyperConnect, "2.0.3.566");
        var expected = Relative(version);

        var options = Options(
            configuredPath: null,
            existing: [expected],
            enumerate: path => path == hyperConnect ? [version] : [],
            installPath: installPath);

        var location = NativeHostLocator.Locate(options);

        Assert.NotNull(location);
        Assert.Equal(expected, location!.Path);
        Assert.Equal("registry:install-path", location.Source);
    }

    [Fact]
    public void Locator_ScansProbeRootsAndPicksNewestVersion()
    {
        var root = Path.Combine("mi");
        var hyperConnect = Path.Combine(root, "HyperConnect");
        var older = Path.Combine(hyperConnect, "2.0.2.100");
        var newer = Path.Combine(hyperConnect, "2.0.3.566");

        var options = Options(
            configuredPath: null,
            existing: [Relative(older), Relative(newer)],
            enumerate: path => path == hyperConnect ? [older, newer] : [],
            probeRoots: [root]);

        var location = NativeHostLocator.Locate(options);

        Assert.NotNull(location);
        Assert.Equal(Relative(newer), location!.Path);
        Assert.Equal("scan", location.Source);
    }

    [Fact]
    public void Locator_ReturnsNullWhenNothingFound()
    {
        var options = Options(configuredPath: Path.Combine("custom"), existing: []);

        Assert.Null(NativeHostLocator.Locate(options));
    }

    [Fact]
    public void Location_ResolvesMirrorExecutableBesideHost()
    {
        var hostPath = Path.Combine("mi", "HyperConnect", "2.0.3.566", HostExe);

        var location = new NativeHostLocation(hostPath, "scan");

        var mirror = location.MirrorExecutablePath;
        Assert.NotNull(mirror);
        Assert.Equal(NativeHostLocator.MirrorFileName, Path.GetFileName(mirror));
        Assert.Equal(Path.GetDirectoryName(hostPath), Path.GetDirectoryName(mirror));
    }

    // ---- NativeInterconnectHost：C# 侧扮演 Electron 主进程 ----

    [Fact]
    public async Task Host_CallsBackIntoNativeClientThroughTypedClient()
    {
        await using var transport = InMemoryTransport.Create();
        var host = new NativeInterconnectHost(new NativeInterconnectHostOptions
        {
            Acceptor = transport.Server,
            LaunchNativeHost = false,
            HandshakeTimeoutMs = 10_000,
        });

        await using var native = CreateNativeClient(transport);
        native.Handle(InterconnectMethods.GetPlatformStatus, _ => Task.FromResult<JsonNode?>(new JsonObject
        {
            ["hostVersion"] = "1.0.0.100",
            ["platform"] = "win32",
        }));

        await using var client = new InterconnectClient(host);
        var connect = client.ConnectAsync();
        await native.ConnectAsync();
        await connect;

        Assert.True(host.IsConnected);
        Assert.Equal(InterconnectProtocol.DefaultClientId, host.ConnectedClientId);

        var status = await client.GetPlatformStatusAsync();

        Assert.NotNull(status);
        Assert.Equal("1.0.0.100", status!.HostVersion);
        Assert.Equal("win32", status.Platform);
    }

    [Fact]
    public async Task Host_ServesDesktopHandshakeAndPingMethods()
    {
        await using var transport = InMemoryTransport.Create();
        await using var host = new NativeInterconnectHost(new NativeInterconnectHostOptions
        {
            Acceptor = transport.Server,
            LaunchNativeHost = false,
            HandshakeTimeoutMs = 10_000,
        });

        await using var native = CreateNativeClient(transport);
        var connect = host.ConnectAsync();
        await native.ConnectAsync();
        await connect;

        var hello = await native.CallAsync(InterconnectMethods.Hello);

        Assert.Equal(InterconnectProtocol.Version, (string?)hello?["protocolVersion"]);
        Assert.Equal("win32", (string?)hello?["platform"]);

        var ping = await native.CallAsync(InterconnectMethods.Ping, new JsonObject { ["clientTs"] = 123 });

        Assert.NotNull(ping);
        Assert.Equal(123, (int?)ping!["clientTs"]);
        Assert.True(ping["ts"]!.GetValue<long>() > 0);
    }

    [Fact]
    public async Task Host_ForwardsNativeEventsToSubscribers()
    {
        await using var transport = InMemoryTransport.Create();
        await using var host = new NativeInterconnectHost(new NativeInterconnectHostOptions
        {
            Acceptor = transport.Server,
            LaunchNativeHost = false,
            HandshakeTimeoutMs = 10_000,
        });

        var received = new TaskCompletionSource<(string Topic, JsonNode? Payload)>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Notification += (topic, payload) =>
        {
            received.TrySetResult((topic, payload));
            return Task.CompletedTask;
        };

        await using var native = CreateNativeClient(transport);
        var connect = host.ConnectAsync();
        await native.ConnectAsync();
        await connect;

        var payload = new JsonObject { ["status"] = "active", ["reason"] = null };
        await native.SendAsync(RpcEnvelope.Event(InterconnectEvents.SharedDesktopStatus, payload));

        var (topic, forwarded) = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(InterconnectEvents.SharedDesktopStatus, topic);
        Assert.Equal("active", (string?)forwarded?["status"]);
    }

    [Fact]
    public async Task Host_EmitsEventsToNativeClient()
    {
        await using var transport = InMemoryTransport.Create();
        await using var host = new NativeInterconnectHost(new NativeInterconnectHostOptions
        {
            Acceptor = transport.Server,
            LaunchNativeHost = false,
            HandshakeTimeoutMs = 10_000,
        });

        var received = new TaskCompletionSource<(string Topic, JsonNode? Payload)>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var native = CreateNativeClient(transport);
        native.Notification += (topic, payload) =>
        {
            received.TrySetResult((topic, payload));
            return Task.CompletedTask;
        };

        var connect = host.ConnectAsync();
        await native.ConnectAsync();
        await connect;

        await host.EmitAsync(InterconnectEvents.DeviceListChanged, new JsonObject { ["count"] = 2 });

        var (topic, payload) = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(InterconnectEvents.DeviceListChanged, topic);
        Assert.Equal(2, (int?)payload?["count"]);
    }

    [Fact]
    public async Task Host_RejectsReverseCallBeforeHandshake()
    {
        await using var transport = InMemoryTransport.Create();
        await using var host = new NativeInterconnectHost(new NativeInterconnectHostOptions
        {
            Acceptor = transport.Server,
            LaunchNativeHost = false,
            HandshakeTimeoutMs = 500,
        });

        var exception = await Assert.ThrowsAsync<InterconnectException>(
            () => host.CallAsync(InterconnectMethods.GetPlatformStatus));

        Assert.Equal(InterconnectErrors.NativeHostNotReady, exception.Code);
    }

    [Fact]
    public async Task Host_TimesOutWhenNoNativeClientConnects()
    {
        await using var transport = InMemoryTransport.Create();
        await using var host = new NativeInterconnectHost(new NativeInterconnectHostOptions
        {
            Acceptor = transport.Server,
            LaunchNativeHost = false,
            HandshakeTimeoutMs = 300,
        });

        var exception = await Assert.ThrowsAsync<InterconnectException>(() => host.ConnectAsync());

        Assert.Equal(InterconnectErrors.NativeHostNotReady, exception.Code);
        Assert.True(host.IsListening);
        Assert.False(host.IsConnected);
    }

    // ---- MirrorWindowSelector：投屏窗口选择策略 ----

    [Fact]
    public void Selector_PrefersTitleHintOverLargerWindow()
    {
        var overlay = Window(1, "MiScreenShare", "overlay", 800, 600);
        var mirror = Window(2, "MiScreenShare", "妙享桌面", 320, 200);

        var selected = MirrorWindowSelector.Select([overlay, mirror]);

        Assert.Equal(2, selected!.Handle);
    }

    [Fact]
    public void Selector_FallsBackToLargestVisibleWindow()
    {
        var small = Window(3, "MiScreenShare", null, 100, 100);
        var large = Window(4, "MiScreenShare", null, 1024, 768);

        var selected = MirrorWindowSelector.Select([small, large]);

        Assert.Equal(4, selected!.Handle);
    }

    [Fact]
    public void Selector_IgnoresHiddenZeroSizedOtherProcessAndExcludedHandles()
    {
        var hidden = Window(10, "MiScreenShare", "妙享桌面", 800, 600) with { Visible = false };
        var empty = Window(11, "MiScreenShare", "妙享桌面", 0, 0);
        var other = Window(12, "MiPcContinuity", "妙享桌面", 800, 600);
        var excluded = Window(13, "MiScreenShare", "妙享桌面", 800, 600);

        var selected = MirrorWindowSelector.Select([hidden, empty, other, excluded], excludeHandle: 13);

        Assert.Null(selected);
    }

    [Fact]
    public void Selector_AcceptsProcessNameWithExeSuffix()
    {
        var window = Window(20, "MiScreenShare.exe", "投屏", 640, 480);

        var selected = MirrorWindowSelector.Select([window]);

        Assert.Equal(20, selected!.Handle);
    }

    [Fact]
    public void Selector_ReturnsNullForEmptyInput()
    {
        Assert.Null(MirrorWindowSelector.Select(null));
        Assert.Null(MirrorWindowSelector.Select([]));
    }

    [Theory]
    [InlineData("MiScreenShare", true)]
    [InlineData("MiScreenShare.exe", true)]
    [InlineData("MiPcContinuity", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Selector_DetectsMirrorProcess(string? processName, bool expected)
    {
        Assert.Equal(expected, MirrorWindowSelector.IsMirrorProcess(processName));
    }

    // ---- helpers ----

    private static JsonRpcClientLink CreateNativeClient(InMemoryTransport transport)
        => new(
            new JsonRpcClientOptions
            {
                ClientName = InterconnectProtocol.DefaultClientId,
                AutoReconnect = false,
            },
            transport.Client);

    private static string Relative(string directory) => Path.Combine(directory, HostExe);

    private static MirrorWindowInfo Window(nint handle, string processName, string? title, int width, int height)
        => new(handle, processName, title, "MirrorWindowClass", true, 0, 0, width, height);

    private static NativeHostLocateOptions Options(
        string? configuredPath,
        IReadOnlyCollection<string> existing,
        Func<string, IEnumerable<string>>? enumerate = null,
        string? appPath = null,
        string? installPath = null,
        IReadOnlyList<string>? probeRoots = null)
        => new()
        {
            ConfiguredPath = configuredPath,
            FileExists = path => existing.Contains(path, StringComparer.OrdinalIgnoreCase),
            EnumerateDirectories = enumerate ?? (_ => []),
            ReadRegistryDefault = key => key switch
            {
                NativeHostLocator.AppPathsKey => appPath,
                NativeHostLocator.XiaomiPcManagerKey => installPath,
                _ => null,
            },
            ProbeRoots = probeRoots ?? [],
        };
}
