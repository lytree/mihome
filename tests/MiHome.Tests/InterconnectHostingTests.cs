using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Hosting;
using MiHome.Interconnect.Mock;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;
using MiHome.Interconnect.Transport;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 互联宿主侧测试：进度归一化、设备历史、Mock 宿主（进程内 JSON-RPC）以及客户端的本地业务规则。
/// </summary>
public class InterconnectHostingTests
{
    // ---- 传输进度归一化（InterconnectService.ts 的 normalizeTransferProgressPayload） ----

    [Fact]
    public void Normalize_FillsSendTotalSizeFromPreparation()
    {
        var normalizer = new TransferProgressNormalizer();
        var generation = normalizer.BeginSend("phone-1");
        normalizer.RecordSendPreparation(generation, 20L * 1024 * 1024);

        var normalized = normalizer.Normalize(new TransferProgress
        {
            OperationId = "op-1",
            Direction = "send",
            Status = "running",
            CurrentSize = 0,
        });

        Assert.Equal("phone-1", normalized.DeviceId);
        Assert.Equal(20L * 1024 * 1024, normalized.TotalSize);
        Assert.Equal(0L, normalized.CurrentSize);
    }

    [Fact]
    public void Normalize_RemapsNativeTaskIdToAcceptedOperationId()
    {
        var normalizer = new TransferProgressNormalizer();
        var generation = normalizer.BeginSend("phone-1");
        normalizer.RecordSendPreparation(generation, 1_000);
        normalizer.RecordSendAccepted(generation, "phone-1", "op-accepted");

        var normalized = normalizer.Normalize(new TransferProgress
        {
            OperationId = "native-task-42",
            Direction = "send",
        });

        Assert.Equal("op-accepted", normalized.OperationId);
        Assert.Equal("native-task-42", normalized.NativeTaskId);
        Assert.Equal("phone-1", normalized.DeviceId);
    }

    [Fact]
    public void Normalize_IgnoresStaleGeneration()
    {
        var normalizer = new TransferProgressNormalizer();
        var first = normalizer.BeginSend("phone-1");
        normalizer.RecordSendPreparation(first, 1_000);

        // 第二次发送开始后，上一代的结果不应该覆盖本次上下文
        var second = normalizer.BeginSend("phone-2");
        normalizer.RecordSendPreparation(first, 2_000);
        normalizer.RecordSendAccepted(first, "phone-1", "op-stale");
        normalizer.RecordSendPreparation(second, 3_000);

        var normalized = normalizer.Normalize(new TransferProgress
        {
            OperationId = "op-next",
            Direction = "send",
        });

        Assert.Equal("phone-2", normalized.DeviceId);
        Assert.Equal(3_000L, normalized.TotalSize);
    }

    [Fact]
    public void Normalize_MapsHotspotOperationIdBothWays()
    {
        var normalizer = new TransferProgressNormalizer();
        var generation = normalizer.BeginSend("phone-1");
        normalizer.RecordSendAccepted(generation, "phone-1", "op-canonical");

        var (canonical, device) = normalizer.NormalizeHotspot("native-hotspot-1", null, "send");
        Assert.Equal("op-canonical", canonical);
        Assert.Equal("phone-1", device);

        // 回执要发回原生侧时翻译回原生 id，返回给 UI 时再翻译回规范 id
        Assert.Equal("native-hotspot-1", normalizer.ToNativeHotspotId("op-canonical"));
        // 没有映射关系时原样返回
        Assert.Equal("op-unknown", normalizer.ToNativeHotspotId("op-unknown"));
    }

    [Fact]
    public void TransferProgress_ComputesPercentAndSizeText()
    {
        Assert.Equal(50.0, new TransferProgress { Progress = 0.5 }.Percent);
        Assert.Equal(50.0, new TransferProgress { Progress = 50 }.Percent);
        Assert.Equal(25.0, new TransferProgress { CurrentSize = 25, TotalSize = 100 }.Percent);
        Assert.Equal(0.0, new TransferProgress().Percent);

        Assert.Equal("0 B / 0 B", new TransferProgress().SizeText);
        Assert.Equal("1 KB / 2 KB", new TransferProgress { CurrentSize = 1024, TotalSize = 2048 }.SizeText);
    }

    // ---- 设备历史（deviceHistory.ts） ----

    [Fact]
    public void History_UpsertsSelectsAndPersists()
    {
        var path = CreateTempPath();
        try
        {
            var store = new DeviceHistoryStore(path);
            store.Upsert("acct-1", [Phone("a", "Phone A", selected: true), Phone("b", "Pad B")]);

            var devices = store.Get("acct-1");
            Assert.Equal(2, devices.Count);
            Assert.All(devices, d => Assert.True(d.History));
            Assert.Single(devices, d => d.Selected);

            store.Select("acct-1", "b");
            Assert.Equal("b", Assert.Single(store.Get("acct-1"), d => d.Selected).Id);

            // 重新打开读同一份文件（原子写落盘后仍可解析）
            var reopened = new DeviceHistoryStore(path);
            Assert.Equal(2, reopened.Get("acct-1").Count);
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void History_TrimsToMaxDevicesKeepingMostRecent()
    {
        var path = CreateTempPath();
        try
        {
            var store = new DeviceHistoryStore(path, new DeviceHistoryOptions { MaxDevices = 2 });
            var now = DateTimeOffset.UtcNow;

            store.Upsert("acct-1", [Phone("old", "Old")], now.AddHours(-2));
            store.Upsert("acct-1", [Phone("mid", "Mid")], now.AddHours(-1));
            store.Upsert("acct-1", [Phone("new", "New")], now);

            var devices = store.Get("acct-1", now);
            Assert.Equal(new[] { "new", "mid" }, devices.Select(d => d.Id));
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void History_DropsEntriesOutsideRetention()
    {
        var path = CreateTempPath();
        try
        {
            var store = new DeviceHistoryStore(path);
            store.Upsert("acct-1", [Phone("stale", "Stale")], DateTimeOffset.UtcNow.AddHours(-5000));

            Assert.Empty(store.Get("acct-1"));

            var reopened = new DeviceHistoryStore(path);
            Assert.Empty(reopened.Get("acct-1"));
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void History_MigratesIdentityByUniDid()
    {
        var path = CreateTempPath();
        try
        {
            var store = new DeviceHistoryStore(path);
            store.Upsert("acct-1", [Phone("old-id", "Phone", uniDid: "uni-1")]);

            var migrations = store.ReconcileIdentities("acct-1", [Phone("new-id", "Phone", uniDid: "uni-1")]);

            var migration = Assert.Single(migrations);
            Assert.Equal("old-id", migration.FromId);
            Assert.Equal("new-id", migration.ToId);
            Assert.Equal("new-id", Assert.Single(store.Get("acct-1")).Id);
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void History_RebuildsWhenVersionDiffers()
    {
        var path = CreateTempPath();
        try
        {
            // 版本 1 的历史文件整体作废（对应 deviceHistory.ts 的版本守卫）
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(
                path,
                """{"version":1,"accounts":{"acct-1":[{"id":"legacy","name":"Old","type":"phone"}]}}""");

            var store = new DeviceHistoryStore(path);
            Assert.Empty(store.Get("acct-1"));
        }
        finally
        {
            Cleanup(path);
        }
    }

    // ---- Mock 宿主 + 客户端 ----

    [Fact]
    public async Task MockServer_HandshakeAndListsTwoDevices()
    {
        await using var mock = new MockInterconnectServer();
        await mock.StartAsync();
        await using var client = mock.CreateClient();

        await client.ConnectAsync();
        Assert.True(client.IsConnected);

        var devices = await client.ListDevicesAsync();
        Assert.Equal(2, devices.Count);
        Assert.Equal("mock-xiaomi-15", devices[0].Id);
        Assert.Equal("Xiaomi Pad 7", devices[1].DisplayName);

        var platform = await client.GetPlatformStatusAsync();
        Assert.Equal(InterconnectProtocol.Version, platform!.ProtocolVersion);
    }

    [Fact]
    public async Task MockServer_SharedDesktopRoundTripsStatus()
    {
        await using var mock = new MockInterconnectServer();
        await mock.StartAsync();
        await using var client = mock.CreateClient();
        await client.ConnectAsync();

        // 妙享桌面页依赖回读状态刷新 UI：打开 / 激活 / 断开后必须能读到对应状态
        Assert.Equal("closed", (await client.GetSharedDesktopStatusAsync())!.Status);

        var opened = await client.OpenSharedDesktopAsync("mock-xiaomi-15");
        Assert.True(opened!.Accepted);
        Assert.Equal("open", (await client.GetSharedDesktopStatusAsync())!.Status);

        var activated = await client.ActivateSharedDesktopAsync();
        Assert.True(activated!.Accepted);
        Assert.Equal("active", (await client.GetSharedDesktopStatusAsync())!.Status);

        var disconnected = await client.DisconnectSharedDesktopAsync("user");
        Assert.True(disconnected!.Accepted);
        Assert.Equal("closed", (await client.GetSharedDesktopStatusAsync())!.Status);
    }

    [Fact]
    public async Task MockServer_SwitchDevicePushesDeviceListChanged()
    {
        await using var mock = new MockInterconnectServer();
        await mock.StartAsync();
        await using var client = mock.CreateClient();

        var pushed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.EventReceived += (topic, _) =>
        {
            if (topic == InterconnectEvents.DeviceListChanged)
            {
                pushed.TrySetResult(true);
            }
        };

        await client.ConnectAsync();
        var result = await client.SwitchDeviceAsync("mock-pad-7");

        Assert.True(result!.Accepted);
        Assert.True(await pushed.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(mock.Devices.Single(d => d.Id == "mock-pad-7").Selected);
    }

    [Fact]
    public async Task MockServer_AddDeviceQrEmitsWaitingThenCancelled()
    {
        await using var mock = new MockInterconnectServer();
        await mock.StartAsync();
        await using var client = mock.CreateClient();

        var waiting = new TaskCompletionSource<AddDeviceQrStatusEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource<AddDeviceQrStatusEvent>(TaskCreationOptions.RunContinuationsAsynchronously);

        client.EventReceived += (topic, payload) =>
        {
            if (topic != InterconnectEvents.AddDeviceQrStatusChanged || payload is null)
            {
                return;
            }

            var status = payload.Deserialize<AddDeviceQrStatusEvent>(InterconnectJson.Options);
            if (status is null)
            {
                return;
            }

            if (status.Status == "waiting")
            {
                waiting.TrySetResult(status);
            }
            else if (status.Status == "cancelled")
            {
                cancelled.TrySetResult(status);
            }
        };

        await client.ConnectAsync();
        var session = await client.RequestAddDeviceQrAsync();

        Assert.False(string.IsNullOrEmpty(session!.SessionId));
        Assert.StartsWith("mi-connect://add-device", session.Qr.Value);

        var waitingEvent = await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(session.SessionId, waitingEvent.SessionId);

        await client.CancelAddDeviceQrAsync(session.SessionId);
        var cancelledEvent = await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(session.SessionId, cancelledEvent.SessionId);
    }

    [Fact]
    public async Task Client_RejectsEmptyAndUnsupportedFileNames()
    {
        await using var mock = new MockInterconnectServer();
        await mock.StartAsync();
        await using var client = mock.CreateClient();
        await client.ConnectAsync();

        var empty = await Assert.ThrowsAsync<InterconnectException>(
            () => client.SendFileTransferAsync("mock-xiaomi-15", []));
        Assert.Equal(InterconnectErrors.InvalidParams, empty.Code);

        var unsupported = await Assert.ThrowsAsync<InterconnectException>(
            () => client.SendFileTransferAsync("mock-xiaomi-15", [@"C:\temp\bad*name.txt"]));
        Assert.Equal(InterconnectErrors.InvalidParams, unsupported.Code);
        Assert.Equal("unsupported_filename", unsupported.Data!["reason"]!.ToString());
    }

    [Fact]
    public async Task Client_SendFileTransferIsAcceptedByMockHost()
    {
        await using var mock = new MockInterconnectServer();
        await mock.StartAsync();
        await using var client = mock.CreateClient();
        await client.ConnectAsync();

        var result = await client.SendFileTransferAsync("mock-xiaomi-15", [@"C:\temp\report.pdf"]);

        Assert.True(result!.Accepted);
        Assert.StartsWith("mock-send-file-transfer-", result.OperationId);
    }

    [Fact]
    public async Task Client_ReportsDeviceBusyInsteadOfThrowing()
    {
        await using var transport = InMemoryTransport.Create();
        await using var host = new JsonRpcServerHost(new JsonRpcServerOptions(), transport.Server);
        host.Handle(InterconnectMethods.GetFileTransferStatus, (_, _) =>
            Task.FromResult<JsonNode?>(new JsonObject { ["status"] = "running" }));
        host.Handle(InterconnectMethods.SendFileTransfer, (_, _) =>
            Task.FromResult<JsonNode?>(new JsonObject { ["accepted"] = true }));
        await host.StartAsync();

        await using var client = new InterconnectClient(new InterconnectClientOptions
        {
            Connector = transport.Client,
            AutoReconnect = false,
        });
        await client.ConnectAsync();

        var result = await client.SendFileTransferAsync("dev-1", [@"C:\temp\ok.txt"]);

        Assert.False(result!.Accepted);
        Assert.Equal(InterconnectClient.FileTransferDeviceBusy, result.Reason);
    }

    [Fact]
    public async Task Client_UnregisteredMethodSurfacesProtocolError()
    {
        await using var transport = InMemoryTransport.Create();
        await using var host = new JsonRpcServerHost(new JsonRpcServerOptions(), transport.Server);
        await host.StartAsync();

        await using var client = new InterconnectClient(new InterconnectClientOptions
        {
            Connector = transport.Client,
            AutoReconnect = false,
        });
        await client.ConnectAsync();

        var exception = await Assert.ThrowsAsync<InterconnectException>(
            () => client.RawAsync("interconnect.notImplemented"));

        // 服务端的 -32601 Method not found
        Assert.Equal("-32601", exception.Code);
    }

    [Fact]
    public async Task Client_SendNavigationCommandCarriesBackKeyAndDownFlag()
    {
        await using var transport = InMemoryTransport.Create();
        await using var host = new JsonRpcServerHost(new JsonRpcServerOptions(), transport.Server);
        JsonNode? captured = null;
        host.Handle(InterconnectMethods.SendNavigationCommand, (parameters, _) =>
        {
            captured = parameters?.DeepClone();
            return Task.FromResult<JsonNode?>(new JsonObject { ["accepted"] = true });
        });
        await host.StartAsync();

        await using var client = new InterconnectClient(new InterconnectClientOptions
        {
            Connector = transport.Client,
            AutoReconnect = false,
        });
        await client.ConnectAsync();

        var result = await client.SendNavigationCommandAsync("back", down: true);

        Assert.True(result!.Accepted);
        Assert.NotNull(captured);
        Assert.Equal("back", captured!["command"]!.GetValue<string>());
        Assert.True(captured["down"]!.GetValue<bool>());
    }

    private static InterconnectDevice Phone(string id, string name, string? uniDid = null, bool selected = false)
        => new()
        {
            Id = id,
            Name = name,
            Type = "phone",
            Online = true,
            Selected = selected,
            SameAccount = true,
            UniDid = uniDid,
        };

    private static string CreateTempPath()
        => Path.Combine(
            Path.GetTempPath(),
            "mihome-interconnect-tests",
            Guid.NewGuid().ToString("n"),
            "devices.json");

    private static void Cleanup(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (directory is not null && Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
