using System.Text.Json.Nodes;
using MiHome.Interconnect.SmartShare;
using MiHome.Interconnect.SmartShare.Mock;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 互传（<c>midrop</c>）契约测试：设备/任务/状态/进度负载解析（逐条对齐反编译
/// <c>MiDropProtocol.cs</c>）与门面参数形状（<c>receiveTask</c>/<c>rejectTask</c>/<c>createSendTask</c> 等）。
/// </summary>
public class SmartShareTransferTests
{
    private static async Task<(SmartShareBackend Backend, SmartShareGateway Gateway)> CreateAsync(
        Func<string, JsonNode?, JsonNode?>? handler = null)
    {
        var host = new MockSmartShareHost { Handler = handler };
        var backend = new SmartShareBackend(new SmartShareBackendOptions
        {
            Client = new SmartShareClientOptions { TransportFactory = host.CreateTransportFactory() },
            EnableCallbacks = false,
            ConnectTimeoutMs = 3_000,
        });

        await backend.StartAsync();
        return (backend, new SmartShareGateway(backend));
    }

    [Fact]
    public void ParseDevices_AppliesNativeFieldPriority()
    {
        var payload = (JsonObject)JsonNode.Parse(
            """
            {"devices":[
              {"idhash":"hash-1","deviceId":"dev-1","id":42,"name":"Xiaomi 15","deviceType":1,"sameAccount":true,
               "pinned":true,"busyWithMe":true,"discovered":true,"address":"123","rssi":-40,"canUseWlan":true},
              {"devId":"dev-2","modelName":"Pad 7","id":7,"sameAccount":false,"foundByLyraService":true},
              {"id":9,"modelCode":"dada"}
            ]}
            """)!;

        var devices = MiDropProtocol.ParseDevices(payload);

        Assert.Equal(3, devices.Count);

        var phone = devices[0];
        Assert.Equal("hash-1", phone.IdHash);
        Assert.Equal("dev-1", phone.DeviceId);
        Assert.Equal("Xiaomi 15", phone.Name);
        Assert.Equal(42u, phone.Id);
        Assert.Equal("42", phone.RpcDeviceId);
        Assert.Equal(123L, phone.Address);
        Assert.Equal(-40, phone.Rssi);
        Assert.True(phone.Pinned);
        Assert.True(phone.BusyWithMe);
        Assert.True(phone.Discovered);
        Assert.True(phone.IsSameAccountDevice);

        var pad = devices[1];
        Assert.Equal("dev-2", pad.IdHash);
        Assert.Equal("dev-2", pad.DeviceId);
        Assert.Equal("Pad 7", pad.Name);
        Assert.Equal("Pad 7", pad.ModelName);
        Assert.True(pad.IsSameAccountDevice);   // foundByLyraService 也算同账号（原生计算属性）

        // 只有 id + modelCode 时：deviceId 回退到 id，名字回退到 modelCode
        Assert.Equal("9", devices[2].DeviceId);
        Assert.Equal("dada", devices[2].ModelName);
        Assert.Equal("dada", devices[2].DisplayName);
        Assert.Equal("midrop", devices[2].Source);
    }

    [Fact]
    public void ParseDevices_ReturnsEmptyForMissingArray()
    {
        Assert.Empty(MiDropProtocol.ParseDevices(null));
        Assert.Empty(MiDropProtocol.ParseDevices(new JsonObject { ["statuses"] = new JsonArray() }));
    }

    [Fact]
    public void ParseTask_MapsNestedFilesAndTypeFallsBackToNone()
    {
        var task = MiDropProtocol.ParseTask(JsonNode.Parse(
            """
            {"deviceId":"42","taskId":"7","fileCount":2,"deviceType":1,"deviceName":"Xiaomi 15",
             "filePath":"C:\\Users\\a\\Downloads","nounce":10,"channel":2,"filesTotalSize":"1024",
             "foundByLyraBroadcast":true,"thumbnailPath":"/t.jpg",
             "files":[{"fileName":"a.jpg","isLivePhoto":true},{"fileName":"b.txt"}]}
            """)!);

        Assert.Equal("42", task.DeviceId);
        Assert.Equal(7, task.TaskId);
        Assert.Equal(2, task.FileCount);
        Assert.Equal(10, task.Nounce);
        Assert.Equal(2, task.Channel);
        Assert.Equal(1024L, task.FilesTotalSize);
        Assert.True(task.FoundByLyra);
        Assert.Equal(MiDropTaskType.None, task.TaskType);
        Assert.Equal("/t.jpg", task.ThumbnailPath);
        Assert.Equal(2, task.Files.Count);
        Assert.True(task.Files[0].IsLivePhoto);
        Assert.Equal("b.txt", task.Files[1].FileName);
        Assert.Equal("42/7", task.Key.ToString());
    }

    [Fact]
    public void ParseTask_NonObjectReturnsEmptyTask()
    {
        var task = MiDropProtocol.ParseTask(JsonValue.Create(1));

        Assert.Equal(0, task.TaskId);
        Assert.Empty(task.Files);
        Assert.Equal(MiDropTaskType.None, task.TaskType);
    }

    [Fact]
    public void ParseStatuses_SkipsInvalidRowsAndFallsBackToTaskType()
    {
        var payload = (JsonObject)JsonNode.Parse(
            """
            {"statuses":[
              {"deviceId":0,"taskId":3,"state":1},
              {"deviceId":42,"taskId":0,"state":1},
              {"deviceId":42,"taskId":5},
              {"deviceId":42,"taskId":6,"state":12,"task":{"taskId":6,"taskType":1,"deviceId":"42"}},
              {"deviceId":"42","taskId":"7","state":"11","type":0}
            ]}
            """)!;

        var statuses = MiDropProtocol.ParseStatuses(payload);

        Assert.Equal(2, statuses.Count);

        Assert.Equal(MiDropTaskState.Done, statuses[0].State);
        Assert.Equal(MiDropTaskType.Receive, statuses[0].TaskType);
        Assert.NotNull(statuses[0].Task);

        Assert.Equal(MiDropTaskState.Rejected, statuses[1].State);
        Assert.Equal(MiDropTaskType.Send, statuses[1].TaskType);
        Assert.Null(statuses[1].Task);
        Assert.Equal("42/7", statuses[1].Key.ToString());
    }

    [Fact]
    public void ParseProgresses_ComputesRatioAndSkipsInvalid()
    {
        var payload = (JsonObject)JsonNode.Parse(
            """
            {"progresses":[
              {"deviceId":0,"taskId":1},
              {"deviceId":42,"taskId":"3","currentProgress":"512","totalProgress":1024,"remainedSeconds":7},
              {"deviceId":42,"taskId":4,"currentProgress":0,"totalProgress":0}
            ]}
            """)!;

        var progresses = MiDropProtocol.ParseProgresses(payload);

        Assert.Equal(2, progresses.Count);
        Assert.Equal(0.5d, progresses[0].Progress);
        Assert.Equal(7, progresses[0].RemainedSeconds);
        Assert.Null(progresses[1].Progress);
    }

    [Theory]
    [InlineData(-2, MiDropTaskState.Unknown)]
    [InlineData(-1, MiDropTaskState.Unknown)]
    [InlineData(0, MiDropTaskState.WaitInQueue)]
    [InlineData(5, MiDropTaskState.FileSending)]
    [InlineData(12, MiDropTaskState.Done)]
    [InlineData(13, MiDropTaskState.Unknown)]
    public void ParseTaskState_ClampsOutOfRange(int value, MiDropTaskState expected)
        => Assert.Equal(expected, MiDropProtocol.ParseTaskState(value));

    [Theory]
    [InlineData(0, MiDropTaskType.Send)]
    [InlineData(1, MiDropTaskType.Receive)]
    [InlineData(2, MiDropTaskType.None)]
    [InlineData(99, MiDropTaskType.None)]
    public void ParseTaskType_MapsNativeValues(int value, MiDropTaskType expected)
        => Assert.Equal(expected, MiDropProtocol.ParseTaskType(value));

    [Theory]
    [InlineData("42", 42u)]
    [InlineData("0x2A", 42u)]
    [InlineData(" 2A ", 42u)]
    public void TryParseRpcDeviceId_AcceptsDecimalAndHex(string value, uint expected)
    {
        Assert.True(MiDropProtocol.TryParseRpcDeviceId(value, out var parsed));
        Assert.Equal(expected, parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("xyz")]
    public void TryParseRpcDeviceId_RejectsGarbage(string value)
    {
        Assert.False(MiDropProtocol.TryParseRpcDeviceId(value, out _));
    }

    [Fact]
    public async Task ReceiveTask_SendsNativeParameterShape()
    {
        JsonNode? captured = null;
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method == SmartShareMethods.ReceiveTask)
            {
                captured = parameters?.DeepClone();
            }

            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.ReceiveTaskAsync(taskId: 7, deviceId: "42", fileCount: 3, nounce: 11, channel: 2));

        Assert.NotNull(captured);
        Assert.Equal("7", captured!["taskId"]!.ToString());
        Assert.Equal("42", captured["deviceId"]!.ToString());
        Assert.Equal("3", captured["fileCount"]!.ToString());
        Assert.Equal("11", captured["nounce"]!.ToString());
        Assert.Equal("2", captured["channel"]!.ToString());
    }

    [Fact]
    public async Task RejectTask_SendsTaskAndDevice()
    {
        JsonNode? captured = null;
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method == SmartShareMethods.RejectTask)
            {
                captured = parameters?.DeepClone();
            }

            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.RejectTaskAsync(7, "42"));

        Assert.Equal("7", captured!["taskId"]!.ToString());
        Assert.Equal("42", captured["deviceId"]!.ToString());
    }

    [Fact]
    public async Task CreateSendTask_SendsFilesArrayAndParentDir()
    {
        JsonNode? captured = null;
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method == SmartShareMethods.CreateSendTask)
            {
                captured = parameters?.DeepClone();
            }

            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.CreateSendTaskAsync("42", ["a.jpg", "b.txt"], @"C:\Photos", type: 0));

        Assert.NotNull(captured);
        Assert.Equal(@"C:\Photos", captured!["selectedParentDir"]!.ToString());
        Assert.Equal("0", captured["type"]!.ToString());
        Assert.Equal(2, ((JsonArray)captured["files"]!).Count);
        Assert.Equal("a.jpg", captured["files"]![0]!.ToString());
    }

    [Fact]
    public async Task CreateSendTask_RejectsEmptyFileList()
    {
        var (backend, gateway) = await CreateAsync();
        await using var backendScope = backend;

        await Assert.ThrowsAsync<ArgumentException>(() => gateway.CreateSendTaskAsync("42", []));
    }

    [Fact]
    public async Task CancelTask_SendsAllTaskFlagAndCancelAllSendsNoParameters()
    {
        var calls = new List<(string Method, string? Parameters)>();
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            calls.Add((method, parameters?.ToJsonString()));
            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        calls.Clear();   // 启动期的 smartshare.debug.ping 也会走 handler

        Assert.True(await gateway.CancelTaskAsync("42", 7, allTask: true));
        Assert.True(await gateway.CancelAllTasksAsync());

        Assert.Equal(SmartShareMethods.CancelTask, calls[0].Method);
        Assert.Contains("\"allTask\":true", calls[0].Parameters);
        Assert.Equal(SmartShareMethods.CancelAllTasks, calls[1].Method);
        Assert.Equal("{}", calls[1].Parameters);   // 空参数在信封里是 {}，不是 null
    }

    [Fact]
    public async Task GetTaskStatuses_FiltersByDeviceAndTask()
    {
        var (backend, gateway) = await CreateAsync((method, _) => method == SmartShareMethods.TaskStatusGet
            ? new JsonObject
            {
                ["statuses"] = new JsonArray
                {
                    new JsonObject { ["deviceId"] = 42, ["taskId"] = 7, ["state"] = 12 },
                    new JsonObject { ["deviceId"] = 42, ["taskId"] = 8, ["state"] = 4 },
                    new JsonObject { ["deviceId"] = 43, ["taskId"] = 9, ["state"] = 0 },
                },
            }
            : new JsonObject { ["ok"] = true });
        await using var backendScope = backend;

        var all = await gateway.GetTaskStatusesAsync();
        Assert.Equal(3, all.Count);

        var byTask = await gateway.GetTaskStatusesAsync(taskId: 7);
        Assert.Single(byTask);
        Assert.Equal(MiDropTaskState.Done, byTask[0].State);

        // deviceId 支持十六进制（0x2A == 42）
        var byDevice = await gateway.GetTaskStatusesAsync(deviceId: "0x2A");
        Assert.Equal(2, byDevice.Count);
    }

    [Fact]
    public async Task GetTaskProgresses_ReturnsParsedProgress()
    {
        var (backend, gateway) = await CreateAsync((method, _) => method == SmartShareMethods.TaskProgressGet
            ? new JsonObject
            {
                ["progresses"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["deviceId"] = 42, ["taskId"] = 7,
                        ["currentProgress"] = 400, ["totalProgress"] = 1000, ["remainedSeconds"] = 3,
                    },
                },
            }
            : new JsonObject { ["ok"] = true });
        await using var backendScope = backend;

        var progresses = await gateway.GetTaskProgressesAsync();

        Assert.Single(progresses);
        Assert.Equal(0.4d, progresses[0].Progress);
        Assert.Equal(3, progresses[0].RemainedSeconds);
    }

    [Fact]
    public async Task GetMiDropDevices_ParsesDeviceArray()
    {
        var (backend, gateway) = await CreateAsync((method, _) => method == SmartShareMethods.GetCachedDeviceList
            ? new JsonObject
            {
                ["devices"] = new JsonArray
                {
                    new JsonObject { ["id"] = 42, ["name"] = "Xiaomi 15", ["deviceType"] = 1, ["discovered"] = true },
                },
            }
            : new JsonObject { ["ok"] = true });
        await using var backendScope = backend;

        var devices = await gateway.GetMiDropDevicesAsync();

        Assert.Single(devices);
        Assert.Equal("Xiaomi 15", devices[0].Name);
        Assert.True(devices[0].Discovered);
    }

    [Fact]
    public async Task DeviceNameAndDownloadFolder_ReadBothShapesAndWriteParameters()
    {
        var writes = new List<(string Method, JsonNode? Parameters)>();
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method is SmartShareMethods.SetDeviceName or SmartShareMethods.SetDownloadFolder)
            {
                writes.Add((method, parameters?.DeepClone()));
                return new JsonObject { ["ok"] = true };
            }

            return method switch
            {
                SmartShareMethods.GetDeviceName => JsonValue.Create("My PC"),
                SmartShareMethods.GetDownloadFolder => new JsonObject { ["downloadFolder"] = @"D:\Receive" },
                _ => new JsonObject { ["ok"] = true },
            };
        });
        await using var backendScope = backend;

        Assert.Equal("My PC", await gateway.GetDeviceNameAsync());
        Assert.Equal(@"D:\Receive", await gateway.GetDownloadFolderAsync());

        Assert.True(await gateway.SetDeviceNameAsync("新电脑"));
        Assert.True(await gateway.SetDownloadFolderAsync(@"E:\Mi"));

        Assert.Equal("新电脑", writes[0].Parameters!["deviceName"]!.ToString());
        Assert.Equal(@"E:\Mi", writes[1].Parameters!["downloadFolder"]!.ToString());
    }

    [Fact]
    public async Task IsDeviceSameAccount_ReadsThreeStateToggle()
    {
        var (backend, gateway) = await CreateAsync((method, _) => method == SmartShareMethods.IsDeviceSameAccount
            ? new JsonObject { ["sameAccount"] = false }
            : new JsonObject { ["ok"] = true });
        await using var backendScope = backend;

        Assert.False(await gateway.IsDeviceSameAccountAsync("42"));
    }

    [Fact]
    public async Task IsDeviceSameAccount_ReturnsNullWhenFieldMissing()
    {
        var (backend, gateway) = await CreateAsync();
        await using var backendScope = backend;

        Assert.Null(await gateway.IsDeviceSameAccountAsync("42"));
    }

    [Fact]
    public async Task OpenFolderAndExecuteFile_InvokeWithoutParameters()
    {
        var calls = new List<(string Method, JsonNode? Parameters)>();
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            calls.Add((method, parameters));
            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        calls.Clear();   // 启动期的 smartshare.debug.ping 也会走 handler

        Assert.True(await gateway.OpenDownloadFolderAsync());
        Assert.True(await gateway.OpenMiracastSettingsAsync());
        Assert.True(await gateway.ExecuteLastReceivedFileAsync());
        Assert.True(await gateway.CreateSendTaskFromMenuAsync("42"));

        Assert.Equal(SmartShareMethods.OpenDownloadFolder, calls[0].Method);
        AssertNoParameters(calls[0].Parameters);
        Assert.Equal(SmartShareMethods.OpenMiracastSettings, calls[1].Method);
        AssertNoParameters(calls[1].Parameters);
        Assert.Equal(SmartShareMethods.ExecuteLastReceivedFile, calls[2].Method);
        AssertNoParameters(calls[2].Parameters);
        Assert.Equal(SmartShareMethods.CreateSendTaskFromMenu, calls[3].Method);
        Assert.Equal("42", calls[3].Parameters!["deviceId"]!.ToString());
    }

    /// <summary>空参数在 JSON-RPC 信封里表现为 <c>{}</c>（<see cref="SmartShareEnvelope.Request"/> 会补空对象）。</summary>
    private static void AssertNoParameters(JsonNode? parameters)
        => Assert.Empty(parameters?.AsObject() ?? new JsonObject());

    [Fact]
    public async Task GetDiscoveryStatus_ReadsBareInteger()
    {
        var (backend, gateway) = await CreateAsync((method, _) => method == SmartShareMethods.GetDeviceDiscoveryStatus
            ? JsonValue.Create(1)
            : new JsonObject { ["ok"] = true });
        await using var backendScope = backend;

        Assert.Equal(1, await gateway.GetDiscoveryStatusAsync());
    }
}
