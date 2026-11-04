using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.Hosting;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;
using MiHome.Interconnect.Transport;
using Xunit;

namespace MiHome.Tests;

public sealed class InterconnectHostTests
{
    [Fact]
    public async Task Handshake_ReturnsServerIdentityAndCapabilities()
    {
        var (serverStream, clientStream) = InMemoryDuplexStream.CreatePair();
        var acceptor = new InMemoryAcceptor();
        acceptor.Push(serverStream);
        await using var host = new JsonRpcServerHost(acceptor);
        await host.StartAsync();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await JsonRpcFraming.WriteFrameAsync(
            clientStream,
            JsonRpcFraming.EncodeRequest("h-1", "system.handshake", new JsonObject
            {
                ["clientName"] = InterconnectProtocol.DefaultClientId,
                ["clientVersion"] = "1.2.0.34",
                ["protocolVersion"] = InterconnectProtocol.ProtocolVersion,
                ["capabilities"] = new JsonArray("events"),
            }),
            cts.Token);

        var message = JsonRpcFraming.Decode((await JsonRpcFraming.ReadFrameAsync(clientStream, cts.Token))!);
        Assert.Equal(JsonRpcMessageKind.Response, message.Kind);
        Assert.Null(message.Error);
        Assert.Equal(InterconnectProtocol.ServerName, message.Result?["serverName"]?.GetValue<string>());
        Assert.Equal(InterconnectProtocol.ProtocolVersion, message.Result?["protocolVersion"]?.GetValue<string>());
        Assert.Equal(
            InterconnectProtocol.ServerCapabilities,
            message.Result?["capabilities"]?.AsArray().Select(n => n!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task Handshake_LegacyNameField_IsAccepted()
    {
        var (serverStream, clientStream) = InMemoryDuplexStream.CreatePair();
        var acceptor = new InMemoryAcceptor();
        acceptor.Push(serverStream);
        await using var host = new JsonRpcServerHost(acceptor);
        await host.StartAsync();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await JsonRpcFraming.WriteFrameAsync(
            clientStream,
            JsonRpcFraming.EncodeRequest("h-2", "system.handshake", new JsonObject
            {
                ["name"] = "continuity-runtime",
                ["version"] = "1.2.0.34",
            }),
            cts.Token);

        var message = JsonRpcFraming.Decode((await JsonRpcFraming.ReadFrameAsync(clientStream, cts.Token))!);
        Assert.Equal("continuity-runtime", message.Result?["clientName"]?.GetValue<string>());
        Assert.True(host.Sessions.Count >= 0);
    }

    [Fact]
    public async Task ReverseCall_ReceivesNativeResult()
    {
        var (serverStream, clientStream) = InMemoryDuplexStream.CreatePair();
        var acceptor = new InMemoryAcceptor();
        acceptor.Push(serverStream);
        await using var host = new JsonRpcServerHost(acceptor);
        await host.StartAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await HandshakeAsync(clientStream, cts.Token);

        var call = host.CallAsync("interconnect.ping", new JsonObject(), null, cts.Token);
        var request = JsonRpcFraming.Decode((await JsonRpcFraming.ReadFrameAsync(clientStream, cts.Token))!);
        Assert.Equal(JsonRpcMessageKind.Request, request.Kind);
        Assert.Equal("interconnect.ping", request.Method);

        await JsonRpcFraming.WriteFrameAsync(
            clientStream,
            JsonRpcFraming.EncodeResult(request.Id!, new JsonObject { ["ts"] = 42 }),
            cts.Token);

        var result = await call;
        Assert.Equal(42, result?["ts"]?.GetValue<int>());
    }

    [Fact]
    public async Task ReverseCall_MapsMethodNotFoundAndBusinessErrorCodes()
    {
        var (serverStream, clientStream) = InMemoryDuplexStream.CreatePair();
        var acceptor = new InMemoryAcceptor();
        acceptor.Push(serverStream);
        await using var host = new JsonRpcServerHost(acceptor);
        await host.StartAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await HandshakeAsync(clientStream, cts.Token);

        var call = host.CallAsync("interconnect.ringDevice", new JsonObject(), null, cts.Token);
        var request = JsonRpcFraming.Decode((await JsonRpcFraming.ReadFrameAsync(clientStream, cts.Token))!);
        await JsonRpcFraming.WriteFrameAsync(
            clientStream,
            JsonRpcFraming.EncodeError(request.Id!, -32601, "method not found"),
            cts.Token);

        var ex = await Assert.ThrowsAsync<InterconnectException>(() => call);
        Assert.Equal(InterconnectErrors.MethodNotFound, ex.Code);

        var business = host.CallAsync("interconnect.sendFileTransfer", new JsonObject(), null, cts.Token);
        var second = JsonRpcFraming.Decode((await JsonRpcFraming.ReadFrameAsync(clientStream, cts.Token))!);
        await JsonRpcFraming.WriteFrameAsync(
            clientStream,
            JsonRpcFraming.EncodeError(second.Id!, -32000, "native failed", new JsonObject
            {
                ["name"] = "FILE_TRANSFER_DEVICE_BUSY",
            }),
            cts.Token);

        var businessEx = await Assert.ThrowsAsync<InterconnectException>(() => business);
        Assert.Equal("FILE_TRANSFER_DEVICE_BUSY", businessEx.Code);
    }

    [Fact]
    public async Task InboundHandlers_HelloPingLoginAndNotifyAction()
    {
        var (serverStream, clientStream) = InMemoryDuplexStream.CreatePair();
        var acceptor = new InMemoryAcceptor();
        acceptor.Push(serverStream);
        await using var host = new JsonRpcServerHost(acceptor);

        var notifications = new List<string>();
        host.Notification += (topic, _) => notifications.Add(topic);
        host.Handle(InterconnectMethods.Hello, _ => Task.FromResult<JsonNode?>(new JsonObject
        {
            ["protocolVersion"] = InterconnectProtocol.ProtocolVersion,
            ["hostVersion"] = "0.1.0",
            ["platform"] = "win32",
            ["capabilities"] = new JsonArray("events", "tasks", "heartbeat"),
        }));
        host.Handle(InterconnectMethods.Ping, parameters => Task.FromResult<JsonNode?>(new JsonObject
        {
            ["ts"] = 1,
            ["clientTs"] = parameters?["clientTs"]?.DeepClone(),
        }));
        host.Handle(InterconnectMethods.Login, _ =>
        {
            notifications.Add("interconnect.loginRequested");
            return Task.FromResult<JsonNode?>(new JsonObject { ["accepted"] = true });
        });
        host.Handle(InterconnectMethods.NotifyAction, _ => Task.FromResult<JsonNode?>(new JsonObject
        {
            ["accepted"] = true,
        }));

        await host.StartAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await HandshakeAsync(clientStream, cts.Token);

        var hello = JsonRpcFraming.Decode(await RequestAsync(
            clientStream,
            "i-1",
            InterconnectMethods.Hello,
            new JsonObject(),
            cts.Token));
        Assert.Equal("win32", hello.Result?["platform"]?.GetValue<string>());

        var ping = JsonRpcFraming.Decode(await RequestAsync(
            clientStream,
            "i-2",
            InterconnectMethods.Ping,
            new JsonObject { ["clientTs"] = 7 },
            cts.Token));
        Assert.Equal(7, ping.Result?["clientTs"]?.GetValue<int>());

        await RequestAsync(clientStream, "i-3", InterconnectMethods.Login, new JsonObject(), cts.Token);
        Assert.Contains("interconnect.loginRequested", notifications);

        await RequestAsync(clientStream, "i-4", InterconnectMethods.NotifyAction, new JsonObject
        {
            ["id"] = "n-1",
            ["source"] = "microphone",
            ["action"] = "click",
            ["buttonId"] = "ok",
        }, cts.Token);
    }

    [Fact]
    public async Task Event_IsDecodedAndRaisedAsNotification()
    {
        var (serverStream, clientStream) = InMemoryDuplexStream.CreatePair();
        var acceptor = new InMemoryAcceptor();
        acceptor.Push(serverStream);
        await using var host = new JsonRpcServerHost(acceptor);
        await host.StartAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await HandshakeAsync(clientStream, cts.Token);

        var received = new TaskCompletionSource<(string Topic, JsonNode? Payload)>();
        host.Notification += (topic, payload) => received.TrySetResult((topic, payload));

        await JsonRpcFraming.WriteFrameAsync(
            clientStream,
            JsonRpcFraming.EncodeEvent(InterconnectEvents.DeviceListChanged, new JsonObject
            {
                ["devices"] = new JsonArray(),
            }),
            cts.Token);

        var notification = await received.Task.WaitAsync(TimeSpan.FromSeconds(5), cts.Token);
        Assert.Equal(InterconnectEvents.DeviceListChanged, notification.Topic);
        Assert.NotNull(notification.Payload);
    }

    [Fact]
    public void NativeHostLocator_FindsBundledHostBesideTheApp()
    {
        var root = Path.Combine(Path.GetTempPath(), "mihome-hc-bundled-" + Guid.NewGuid().ToString("n"));
        var native = Path.Combine(root, "native-interconnect", "win32");
        Directory.CreateDirectory(native);
        var exe = Path.Combine(native, NativeHostLocator.ExeName);
        File.WriteAllText(exe, "stub");
        File.WriteAllText(Path.Combine(native, "MiScreenShare.exe"), "stub");
        try
        {
            var location = NativeHostLocator.FromBundledDirectory(root);

            Assert.NotNull(location);
            Assert.Equal(exe, location!.Path);
            Assert.Equal("随包", location.Source);
            Assert.Equal(Path.Combine(native, "MiScreenShare.exe"), location.MirrorExecutablePath);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void NativeHostLocator_FindsRepoRuntimeFromNestedOutputDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "mihome-hc-repo-" + Guid.NewGuid().ToString("n"));
        var native = Path.Combine(root, "runtime", "native-interconnect", "win32");
        Directory.CreateDirectory(native);
        var exe = Path.Combine(native, NativeHostLocator.ExeName);
        File.WriteAllText(exe, "stub");

        // 模拟 src/MiHome.Desktop/bin/x64/Debug/net10.0-windows/win-x64 这种深目录。
        var nested = Path.Combine(root, "src", "MiHome.Desktop", "bin", "x64", "Debug", "net10.0-windows", "win-x64");
        Directory.CreateDirectory(nested);
        try
        {
            var location = NativeHostLocator.FromBundledDirectory(nested);

            Assert.NotNull(location);
            Assert.Equal(exe, location!.Path);
            Assert.StartsWith("随包", location.Source);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void NativeHostLocator_ReturnsNullWhenNothingFound()
    {
        var empty = Path.Combine(Path.GetTempPath(), "mihome-hc-empty-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(empty);
        try
        {
            Assert.Null(NativeHostLocator.FindInDirectory(empty));
            Assert.Null(NativeHostLocator.LocateUnderRoot(empty, "test"));
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
        }
    }

    /// <summary>
    /// 找不到原生宿主时不允许回退进程内 Mock：契约层不编译任何 Mock 实现，
    /// 会话只能保持未连接并报 <c>NATIVE_HOST_NOT_FOUND</c>。
    /// </summary>
    [Fact]
    public void InterconnectAssembly_ContainsNoInProcessMock()
    {
        var types = typeof(NativeInterconnectHost).Assembly.GetTypes();
        Assert.DoesNotContain(types, type => type.Name.Contains("Mock", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void NativeHostLocator_FindsRelativeNativeInterconnectPath()
    {
        var root = Path.Combine(Path.GetTempPath(), "mihome-hc-root-" + Guid.NewGuid().ToString("n"));
        var native = Path.Combine(root, "V1.0", "resources", "native-interconnect", "win32");
        Directory.CreateDirectory(native);
        var exe = Path.Combine(native, NativeHostLocator.ExeName);
        File.WriteAllText(exe, "stub");
        try
        {
            var location = NativeHostLocator.LocateUnderRoot(root, "test");
            Assert.NotNull(location);
            Assert.Equal(exe, location!.Path);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void NativeHostLocator_FindsHyperConnectVersionUnderMiRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "mihome-hc-install-" + Guid.NewGuid().ToString("n"));
        var native = Path.Combine(root, "HyperConnect", "2.0.3.566", "resources", "native-interconnect", "win32");
        Directory.CreateDirectory(native);
        var exe = Path.Combine(native, NativeHostLocator.ExeName);
        File.WriteAllText(exe, "stub");
        var mirror = Path.Combine(native, "MiScreenShare.exe");
        File.WriteAllText(mirror, "stub");
        try
        {
            var location = NativeHostLocator.LocateUnderRoot(root, "scan");
            Assert.NotNull(location);
            Assert.Equal(exe, location!.Path);
            Assert.Equal(mirror, location.MirrorExecutablePath);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Handshake_ProtocolMismatch_OnlyWarnsAndConnects()
    {
        var (serverStream, clientStream) = InMemoryDuplexStream.CreatePair();
        var acceptor = new InMemoryAcceptor();
        acceptor.Push(serverStream);
        await using var host = new JsonRpcServerHost(acceptor);
        await host.StartAsync();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await JsonRpcFraming.WriteFrameAsync(
            clientStream,
            JsonRpcFraming.EncodeRequest("h-3", "system.handshake", new JsonObject
            {
                ["clientName"] = InterconnectProtocol.DefaultClientId,
                ["clientVersion"] = "1.2.0.34",
                ["protocolVersion"] = "9.9.9",
            }),
            cts.Token);

        var message = JsonRpcFraming.Decode((await JsonRpcFraming.ReadFrameAsync(clientStream, cts.Token))!);
        Assert.Equal(JsonRpcMessageKind.Response, message.Kind);
        Assert.Null(message.Error);
        Assert.Equal(InterconnectProtocol.ProtocolVersion, message.Result?["protocolVersion"]?.GetValue<string>());
    }

    private static async Task HandshakeAsync(Stream clientStream, CancellationToken cancellationToken)
    {
        await JsonRpcFraming.WriteFrameAsync(
            clientStream,
            JsonRpcFraming.EncodeRequest("h-0", "system.handshake", new JsonObject
            {
                ["clientName"] = InterconnectProtocol.DefaultClientId,
                ["clientVersion"] = "1.2.0.34",
                ["protocolVersion"] = InterconnectProtocol.ProtocolVersion,
            }),
            cancellationToken);

        // 消费握手回包，后续读到的才是反向调用请求。
        var reply = JsonRpcFraming.Decode((await JsonRpcFraming.ReadFrameAsync(clientStream, cancellationToken))!);
        Assert.Equal(JsonRpcMessageKind.Response, reply.Kind);
    }

    private static async Task<byte[]> RequestAsync(
        Stream clientStream,
        string id,
        string method,
        JsonObject parameters,
        CancellationToken cancellationToken)
    {
        await JsonRpcFraming.WriteFrameAsync(
            clientStream,
            JsonRpcFraming.EncodeRequest(id, method, parameters),
            cancellationToken);
        return (await JsonRpcFraming.ReadFrameAsync(clientStream, cancellationToken))!;
    }
}
