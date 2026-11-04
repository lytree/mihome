using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;
using Xunit;

namespace MiHome.Tests;

public sealed class InterconnectClientTests
{
    [Fact]
    public async Task SendFileTransfer_BusyDevice_IsRejectedBeforeCallingNative()
    {
        var caller = new FakeCaller
        {
            Responder = (method, _) => method == InterconnectMethods.GetFileTransferStatus
                ? new JsonObject
                {
                    ["transfers"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["operationId"] = "op-1",
                            ["deviceId"] = "00010001",
                            ["status"] = "running",
                        },
                    },
                }
                : null,
        };
        var client = new InterconnectClient(caller);

        using var file = TempFile.Create("busy.txt", "0123456789");
        var receipt = await client.SendFileTransferAsync("10001", [file.Path]);

        Assert.False(receipt.Accepted);
        Assert.Equal("FILE_TRANSFER_DEVICE_BUSY", receipt.Reason);
        Assert.DoesNotContain(caller.Calls, c => c.Method == InterconnectMethods.SendFileTransfer);
    }

    [Fact]
    public async Task SendFileTransfer_Accepted_NormalizesDeviceAndRecordsOperation()
    {
        var caller = new FakeCaller
        {
            Responder = (method, _) => method switch
            {
                InterconnectMethods.GetFileTransferStatus => new JsonObject { ["transfers"] = new JsonArray() },
                InterconnectMethods.SendFileTransfer => new JsonObject
                {
                    ["accepted"] = true,
                    ["operationId"] = "op-42",
                },
                InterconnectMethods.RequestLocationPermission => throw new InterconnectException(
                    InterconnectErrors.MethodNotFound, "not implemented"),
                _ => null,
            },
        };
        var client = new InterconnectClient(caller);

        using var file = TempFile.Create("a.txt", "0123456789");

        TransferProgress? progressEvent = null;
        client.TransferProgressReceived += progress => progressEvent = progress;

        var receipt = await client.SendFileTransferAsync("10001", [file.Path]);

        Assert.True(receipt.Accepted);
        Assert.Equal("op-42", receipt.OperationId);

        var send = Assert.Single(caller.Calls, c => c.Method == InterconnectMethods.SendFileTransfer);
        Assert.Equal("00010001", send.Parameters?["deviceId"]?.GetValue<string>());
        Assert.Equal(file.Path, send.Parameters?["filePaths"]?.AsArray()[0]?.GetValue<string>());

        client.OnNotification(InterconnectEvents.TransferProgress, new JsonObject
        {
            ["taskId"] = "task-1",
            ["deviceId"] = "10001",
            ["direction"] = "send",
            ["status"] = "running",
            ["currentSize"] = 5,
        });

        Assert.NotNull(progressEvent);
        Assert.Equal("00010001", progressEvent!.DeviceId);
        Assert.Equal(10, progressEvent.TotalSize);
        Assert.Equal(0.5, progressEvent.Percent);
    }

    [Fact]
    public async Task SendFileTransfer_InvalidFileName_IsRejectedLocally()
    {
        var caller = new FakeCaller { Responder = (_, _) => null };
        var client = new InterconnectClient(caller);

        var deviceRoot = Path.Combine(Path.GetTempPath(), "mihome-invalid");
        Directory.CreateDirectory(deviceRoot);

        var ex = await Assert.ThrowsAsync<TransferRequestException>(() =>
            client.SendFileTransferAsync("10001", [Path.Combine(deviceRoot, "bad:name.txt")]));
        Assert.Equal("unsupported_filename", ex.Reason);
        Assert.Empty(caller.Calls);

        await Assert.ThrowsAsync<TransferRequestException>(() =>
            client.SendFileTransferAsync("10001", []));
    }

    [Fact]
    public async Task RespondToTransfer_SendsOnlyAcceptField()
    {
        var caller = new FakeCaller
        {
            Responder = (_, _) => new JsonObject { ["accepted"] = true },
        };
        var client = new InterconnectClient(caller);

        await client.RespondToTransferAsync("op-1", accept: false, deviceId: "10001");

        var call = Assert.Single(caller.Calls);
        Assert.Equal(InterconnectMethods.RespondToTransfer, call.Method);
        Assert.Equal("op-1", call.Parameters?["operationId"]?.GetValue<string>());
        Assert.False(call.Parameters?["accept"]?.GetValue<bool>());
        Assert.Equal("00010001", call.Parameters?["deviceId"]?.GetValue<string>());
        Assert.False(call.Parameters!.ContainsKey("accepted"));
    }

    [Fact]
    public async Task Navigation_Back_SendsDownAndUp()
    {
        var caller = new FakeCaller { Responder = (_, _) => new JsonObject { ["accepted"] = true } };
        var client = new InterconnectClient(caller);

        await client.SendBackNavigationAsync();

        var calls = caller.Calls.Where(c => c.Method == InterconnectMethods.SendNavigationCommand).ToArray();
        Assert.Equal(2, calls.Length);
        Assert.True(calls[0].Parameters?["down"]?.GetValue<bool>());
        Assert.False(calls[1].Parameters?["down"]?.GetValue<bool>());
        Assert.Equal("back", calls[0].Parameters?["command"]?.GetValue<string>());
    }

    [Fact]
    public async Task Navigation_Back_IsSkippedWhenHostDoesNotAdvertiseIt()
    {
        var caller = new FakeCaller
        {
            Responder = (method, _) => method == InterconnectMethods.GetPlatformStatus
                ? new JsonObject
                {
                    ["hostVersion"] = "1.0.0.100",
                    ["protocolVersion"] = "1.0.0",
                    ["supportedMethods"] = new JsonArray(
                        InterconnectMethods.Ping,
                        InterconnectMethods.ListDevices,
                        InterconnectMethods.GetFileTransferStatus),
                }
                : null,
        };
        var client = new InterconnectClient(caller);

        await client.GetPlatformStatusAsync();
        var sent = await client.SendBackNavigationAsync();

        Assert.False(sent);
        Assert.DoesNotContain(caller.Calls, c => c.Method == InterconnectMethods.SendNavigationCommand);
    }

    [Fact]
    public async Task PlatformStatus_SupportedMethodsBecomeTheCapabilityBaseline()
    {
        var caller = new FakeCaller
        {
            Responder = (method, _) => method == InterconnectMethods.GetPlatformStatus
                ? new JsonObject
                {
                    ["hostVersion"] = "1.0.0.100",
                    ["supportedMethods"] = new JsonArray(
                        InterconnectMethods.Ping,
                        InterconnectMethods.OpenNativePanel,
                        InterconnectMethods.ListDevices),
                }
                : null,
        };
        var client = new InterconnectClient(caller);

        // 未取到方法集前不拦截。
        Assert.True(client.IsHostImplemented(InterconnectMethods.RequestHotspot));

        var status = await client.GetPlatformStatusAsync();

        Assert.Equal("1.0.0.100", status.HostVersion);
        Assert.Equal(3, status.SupportedMethods.Count);
        Assert.True(client.IsHostImplemented(InterconnectMethods.OpenNativePanel));
        Assert.False(client.IsHostImplemented(InterconnectMethods.RequestHotspot));
        Assert.Equal(3, client.HostImplementedMethods?.Count);
    }

    [Fact]
    public async Task MethodNotFound_IsLearnedIntoTheBaseline()
    {
        var caller = new FakeCaller
        {
            Responder = (method, _) => method == InterconnectMethods.GetPlatformStatus
                ? new JsonObject
                {
                    ["supportedMethods"] = new JsonArray(
                        InterconnectMethods.Ping,
                        InterconnectMethods.GetPrivateNetworkStatus),
                }
                : throw new InterconnectException(
                    InterconnectErrors.MethodNotFound, "Method not found: " + method),
        };
        var client = new InterconnectClient(caller);

        await client.GetPlatformStatusAsync();
        Assert.True(client.IsHostImplemented(InterconnectMethods.GetPrivateNetworkStatus));

        // 第一次按宿主自报去调，端点回 -32601 → 返回 null 并记进基线。
        Assert.Null(await client.GetPrivateNetworkStatusAsync());
        Assert.False(client.IsHostImplemented(InterconnectMethods.GetPrivateNetworkStatus));

        // 第二次不再发往返。
        var callsBefore = caller.Calls.Count(c => c.Method == InterconnectMethods.GetPrivateNetworkStatus);
        Assert.Null(await client.GetPrivateNetworkStatusAsync());
        Assert.Equal(callsBefore, caller.Calls.Count(c => c.Method == InterconnectMethods.GetPrivateNetworkStatus));
    }

    [Fact]
    public async Task OpenNativePanel_SendsPanelAndDeviceId()
    {
        var caller = new FakeCaller
        {
            Responder = (method, _) => method == InterconnectMethods.OpenNativePanel
                ? new JsonObject
                {
                    ["accepted"] = false,
                    ["operationId"] = "open-native-panel-1",
                    ["reason"] = "Unknown panel type: padExtension",
                }
                : null,
        };
        var client = new InterconnectClient(caller);

        var receipt = await client.OpenNativePanelAsync("padExtension", "10001");

        var call = Assert.Single(caller.Calls);
        Assert.Equal(InterconnectMethods.OpenNativePanel, call.Method);
        Assert.Equal("padExtension", call.Parameters?["panel"]?.GetValue<string>());
        Assert.Equal("00010001", call.Parameters?["deviceId"]?.GetValue<string>());
        Assert.False(receipt?.Accepted);
        Assert.Equal("open-native-panel-1", receipt?.OperationId);
    }

    [Fact]
    public void TransferArrived_IsDecodedAndRaised()
    {
        var client = new InterconnectClient(new FakeCaller { Responder = (_, _) => null });
        TransferArrival? arrival = null;
        client.TransferArrived += value => arrival = value;

        client.OnNotification(InterconnectEvents.TransferArrived, new JsonObject
        {
            ["operationId"] = "op-7",
            ["deviceId"] = "10001",
            ["files"] = new JsonArray
            {
                new JsonObject { ["fileName"] = "img.png", ["fileSize"] = 2048 },
            },
        });

        Assert.NotNull(arrival);
        Assert.Equal("op-7", arrival!.OperationId);
        Assert.Equal("img.png", arrival.FileName);
        Assert.Equal(2048, arrival.Files[0].FileSize);
    }

    [Fact]
    public async Task FeatureSetting_IsForwardedAsKeyValue()
    {
        var caller = new FakeCaller { Responder = (_, _) => new JsonObject { ["accepted"] = true } };
        var client = new InterconnectClient(caller);

        await client.SetFeatureSettingAsync("crossDeviceClipboardEnabled", true);

        var call = Assert.Single(caller.Calls);
        Assert.Equal(InterconnectMethods.SetFeatureSetting, call.Method);
        Assert.Equal("crossDeviceClipboardEnabled", call.Parameters?["key"]?.GetValue<string>());
        Assert.True(call.Parameters?["value"]?.GetValue<bool>());
    }

    [Fact]
    public void SumRegularFileSize_RequiresEveryPathToBeRegularFile()
    {
        using var first = TempFile.Create("one.txt", "12345");
        using var second = TempFile.Create("two.txt", "1234567890");
        var directory = Path.GetDirectoryName(second.Path)!;

        Assert.Equal(15, InterconnectClient.SumRegularFileSize([first.Path, second.Path]));
        Assert.Null(InterconnectClient.SumRegularFileSize([first.Path, directory]));
        Assert.Null(InterconnectClient.SumRegularFileSize([first.Path, first.Path + ".missing"]));
    }

    [Fact]
    public async Task SendFileTransfer_MultipleChineseFiles_SendsVerbatimAndSumsTotal()
    {
        var caller = new FakeCaller
        {
            Responder = (method, _) => method switch
            {
                InterconnectMethods.GetFileTransferStatus => new JsonObject { ["transfers"] = new JsonArray() },
                InterconnectMethods.SendFileTransfer => new JsonObject { ["accepted"] = true },
                _ => null,
            },
        };
        var client = new InterconnectClient(caller);

        const string longName =
            "测试文档-2026年11月04日-超长文件名称用于验证中文编码与长度不会被截断-" +
            "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.txt";
        using var first = TempFile.Create(longName, "123");
        using var second = TempFile.Create("报告-第二份.pdf", "456");

        TransferProgress? progressEvent = null;
        client.TransferProgressReceived += progress => progressEvent = progress;

        var receipt = await client.SendFileTransferAsync("10001", [first.Path, second.Path]);

        Assert.True(receipt.Accepted);

        var send = Assert.Single(caller.Calls, c => c.Method == InterconnectMethods.SendFileTransfer);
        var sentPaths = send.Parameters!["filePaths"]!.AsArray()
            .Select(node => node!.GetValue<string>())
            .ToArray();
        Assert.Equal(new[] { first.Path, second.Path }, sentPaths);

        client.OnNotification(InterconnectEvents.TransferProgress, new JsonObject
        {
            ["operationId"] = "op-cn",
            ["deviceId"] = "10001",
            ["direction"] = "send",
            ["status"] = "running",
            ["currentSize"] = 3,
        });

        Assert.NotNull(progressEvent);
        Assert.Equal(6, progressEvent!.TotalSize);
        Assert.Equal(0.5, progressEvent.Percent);
        Assert.Equal("00010001", progressEvent.DeviceId);
    }

    [Fact]
    public async Task SendFileTransfer_RelativePath_IsRejectedLocally()
    {
        var caller = new FakeCaller { Responder = (_, _) => null };
        var client = new InterconnectClient(caller);

        var ex = await Assert.ThrowsAsync<TransferRequestException>(() =>
            client.SendFileTransferAsync("10001", ["a.txt"]));

        Assert.Equal("invalid_file_path", ex.Reason);
        Assert.Empty(caller.Calls);
    }

    [Fact]
    public async Task SendFileTransfer_MethodNotFound_IsNotSwallowed()
    {
        var caller = new FakeCaller
        {
            Responder = (method, _) => method switch
            {
                InterconnectMethods.GetFileTransferStatus => new JsonObject { ["transfers"] = new JsonArray() },
                InterconnectMethods.SendFileTransfer => throw new InterconnectException(
                    InterconnectErrors.MethodNotFound, "interconnect.sendFileTransfer"),
                _ => null,
            },
        };
        var client = new InterconnectClient(caller);

        using var file = TempFile.Create("a.txt", "123");

        var ex = await Assert.ThrowsAsync<InterconnectException>(() =>
            client.SendFileTransferAsync("10001", [file.Path]));

        Assert.Equal(InterconnectErrors.MethodNotFound, ex.Code);
        Assert.Contains(InterconnectMethods.SendFileTransfer, ex.Message);
    }

    [Fact]
    public async Task SendFileTransfer_Folder_IsRejectedLocally()
    {
        var caller = new FakeCaller { Responder = (_, _) => null };
        var client = new InterconnectClient(caller);
        var directory = Path.Combine(
            Path.GetTempPath(),
            "mihome-client-folder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            var ex = await Assert.ThrowsAsync<TransferRequestException>(() =>
                client.SendFileTransferAsync("10001", [directory]));

            Assert.Equal("folder_not_supported", ex.Reason);
            Assert.Empty(caller.Calls);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private sealed class FakeCaller : IInterconnectCaller
    {
        public List<(string Method, JsonObject? Parameters)> Calls { get; } = [];

        public Func<string, JsonObject?, JsonNode?>? Responder { get; set; }

        public Task<JsonNode?> CallAsync(
            string method,
            JsonObject? parameters,
            int? timeoutMs,
            CancellationToken cancellationToken)
        {
            Calls.Add((method, parameters));
            var result = Responder?.Invoke(method, parameters);
            return Task.FromResult(result);
        }
    }

    private sealed class TempFile : IDisposable
    {
        private TempFile(string path)
        {
            Path = path;
        }

        public string Path { get; }

        public static TempFile Create(string name, string content)
        {
            var directory = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "mihome-hc-tests-" + Guid.NewGuid().ToString("n"));
            Directory.CreateDirectory(directory);
            var path = System.IO.Path.Combine(directory, name);
            File.WriteAllText(path, content);
            return new TempFile(path);
        }

        public void Dispose()
        {
            var directory = System.IO.Path.GetDirectoryName(Path);
            if (directory is not null && Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
