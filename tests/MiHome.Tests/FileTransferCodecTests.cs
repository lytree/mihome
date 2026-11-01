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
/// 文件互传真实编解码测试：JSON 样本全部来自原生 <c>MiPcContinuity.exe</c> 1.2.0.34 的探针实测，
/// 作为黄金向量防止后续改动破坏与真实宿主的兼容性。
/// </summary>
public class FileTransferCodecTests
{
    // ---- DeviceIdCodec：原生按 std::stoul(deviceId, 16) 解析 ----

    [Theory]
    [InlineData("10001", "00010001")]
    [InlineData("00010001", "00010001")]
    [InlineData("C11CDE2B", "c11cde2b")]
    [InlineData(" 0x10001 ", "00010001")]
    [InlineData("f", "0000000f")]
    public void DeviceId_NormalizesHexToEightLowercaseDigits(string raw, string expected)
    {
        Assert.Equal(expected, DeviceIdCodec.Normalize(raw));
    }

    [Theory]
    [InlineData("mock-xiaomi-15")]
    [InlineData("dev-1")]
    [InlineData("100000001")]
    public void DeviceId_LeavesNonNativeIdsUntouched(string raw)
    {
        Assert.Equal(raw, DeviceIdCodec.Normalize(raw));
    }

    [Fact]
    public void DeviceId_HandlesEmptyAndEquivalence()
    {
        Assert.Null(DeviceIdCodec.Normalize(null));
        Assert.Null(DeviceIdCodec.Normalize("  "));

        Assert.True(DeviceIdCodec.AreEquivalent("10001", "00010001"));
        Assert.True(DeviceIdCodec.AreEquivalent("C11CDE2B", "c11cde2b"));
        Assert.False(DeviceIdCodec.AreEquivalent("10001", "10002"));
        Assert.False(DeviceIdCodec.AreEquivalent("mock-xiaomi-15", "00010001"));

        Assert.True(DeviceIdCodec.IsNativeHex("10001"));
        Assert.False(DeviceIdCodec.IsNativeHex("mock-xiaomi-15"));
        Assert.False(DeviceIdCodec.IsNativeHex(null));
    }

    // ---- getFileTransferStatus：真实形状 {count, transfers} ----

    [Fact]
    public void Status_DecodesRealCountAndTransfersShape()
    {
        // 探针原样返回：设备不存在时原生仍会留下一条 failed 传输
        var node = JsonNode.Parse(
            """{"count":1,"transfers":[{"currentSize":0,"deviceId":"00010001","fileCount":1,"fileType":"file","message":"Device not found","operationId":"op-808494902","progress":0.0,"status":"failed","thumbnailData":"","totalSize":0}]}""");

        var status = FileTransferCodec.DecodeStatus(node);

        Assert.NotNull(status);
        Assert.Equal(1, status!.Count);
        var transfer = Assert.Single(status.Transfers!);
        Assert.Equal("op-808494902", transfer.OperationId);
        Assert.Equal("00010001", transfer.DeviceId);
        Assert.Equal("failed", transfer.Status);
        Assert.Equal("file", transfer.FileType);
        Assert.Equal(1, transfer.FileCount);
        Assert.Equal("Device not found", transfer.Message);
        Assert.Equal(0, transfer.Progress);

        Assert.Equal("failed", status.EffectiveStatus);
        Assert.False(status.IsBusyFor("00010001"));
    }

    [Fact]
    public void Status_DecodesEmptyShapeAsIdle()
    {
        var status = FileTransferCodec.DecodeStatus(JsonNode.Parse("""{"count":0,"transfers":[]}"""))!;

        Assert.Equal(0, status.Count);
        Assert.Empty(status.Transfers!);
        Assert.Equal("idle", status.EffectiveStatus);
        Assert.False(status.IsBusyFor(null));
    }

    [Fact]
    public void Status_KeepsLegacyRunningShape()
    {
        var status = FileTransferCodec.DecodeStatus(JsonNode.Parse("""{"running":true,"status":"running","progress":0.5}"""))!;

        Assert.True(status.Running);
        Assert.Equal("running", status.EffectiveStatus);
        // 旧形状没有设备维度：只要有阻塞状态就整体视为忙
        Assert.True(status.IsBusyFor("dev-1"));
    }

    [Fact]
    public void Status_BusyIsPerDeviceForRealShape()
    {
        var status = FileTransferCodec.DecodeStatus(JsonNode.Parse(
            """{"count":1,"transfers":[{"deviceId":"00010001","status":"running","operationId":"op-1"}]}"""))!;

        Assert.True(status.IsBusyFor("10001"));
        Assert.True(status.IsBusyFor("00010001"));
        Assert.False(status.IsBusyFor("c11cde2b"));
        Assert.True(status.IsBusyFor(null));
    }

    [Fact]
    public void Status_IgnoresNonObjectPayload()
    {
        Assert.Null(FileTransferCodec.DecodeStatus(null));
        Assert.Null(FileTransferCodec.DecodeStatus(JsonNode.Parse("\"idle\"")));
    }

    // ---- transferProgress：真实事件字段 ----

    [Fact]
    public void Progress_DecodesRealFailedEvent()
    {
        var node = JsonNode.Parse(
            """{"currentSize":0,"deviceId":"00010001","direction":"send","error":"Device not found","fileCount":1,"fileName":"probe-single.bin","fileType":"file","operationId":"op-808494902","progress":0.0,"status":"failed","thumbnailData":"","totalSize":0}""");

        var progress = FileTransferCodec.DecodeProgress(node)!;

        Assert.Equal("op-808494902", progress.OperationId);
        Assert.Equal("00010001", progress.DeviceId);
        Assert.Equal("send", progress.Direction);
        Assert.Equal("failed", progress.Status);
        Assert.Equal("Device not found", progress.Error);
        Assert.Equal(1, progress.FileCount);
        Assert.Equal("probe-single.bin", progress.FileName);
        Assert.Equal("file", progress.FileType);
        Assert.Equal(string.Empty, progress.ThumbnailData);
        Assert.Equal(0, progress.CurrentSize);
        Assert.Equal(0, progress.TotalSize);
        Assert.Equal(0, progress.Percent);
        Assert.Equal("probe-single.bin", progress.TitleText);
    }

    [Fact]
    public void Progress_UsesTaskIdAsOperationIdCandidate()
    {
        var progress = FileTransferCodec.DecodeProgress(JsonNode.Parse("""{"taskId":"native-task-1","status":"running"}"""))!;

        Assert.Equal("native-task-1", progress.OperationId);
        Assert.Equal("send", progress.Direction);
    }

    [Fact]
    public void Progress_CopiesMessageIntoError()
    {
        var progress = FileTransferCodec.DecodeProgress(JsonNode.Parse(
            """{"operationId":"op-1","status":"failed","message":"Disk full"}"""))!;

        Assert.Equal("Disk full", progress.Error);
    }

    [Fact]
    public void Progress_NormalizerFillsTotalSizeForNormalizedDeviceId()
    {
        var normalizer = new TransferProgressNormalizer();
        var generation = normalizer.BeginSend("00010001");
        normalizer.RecordSendPreparation(generation, 1024);
        normalizer.RecordSendAccepted(generation, "00010001", "op-accepted");

        // 原生事件里只报 currentSize，并用原生 taskId 而不是回执里的 operationId
        var raw = FileTransferCodec.DecodeProgress(JsonNode.Parse(
            """{"operationId":"native-task-9","deviceId":"00010001","direction":"send","status":"running","currentSize":512,"fileName":"a.bin","fileCount":1}"""))!;

        var normalized = normalizer.Normalize(raw);

        Assert.Equal("op-accepted", normalized.OperationId);
        Assert.Equal("native-task-9", normalized.NativeTaskId);
        Assert.Equal("00010001", normalized.DeviceId);
        Assert.Equal(1024L, normalized.TotalSize);
        Assert.Equal(50.0, normalized.Percent);
        Assert.Equal("a.bin", normalized.FileName);
    }

    // ---- transferArrived：宽容解析 ----

    [Fact]
    public void Arrival_DecodesFileArray()
    {
        var arrival = FileTransferCodec.DecodeArrival(JsonNode.Parse(
            """{"operationId":"op-1","deviceId":"00010001","files":[{"fileName":"a.txt","fileSize":10},{"fileName":"b.jpg"}],"fileCount":2}"""))!;

        Assert.Equal("op-1", arrival.OperationId);
        Assert.Equal("00010001", arrival.DeviceId);
        Assert.Equal(2, arrival.FileCount);
        Assert.Equal(2, arrival.Files!.Count);
        Assert.Equal("a.txt", arrival.Files![0].FileName);
        Assert.Equal(10L, arrival.Files[0].FileSize);
        Assert.Equal("a.txt、b.jpg", arrival.FileNamesText);
    }

    [Fact]
    public void Arrival_FallsBackToFileNameAndCount()
    {
        var arrival = FileTransferCodec.DecodeArrival(JsonNode.Parse(
            """{"operationId":"op-2","deviceId":"00010001","fileName":"single.bin"}"""))!;

        Assert.Equal(1, arrival.FileCount);
        Assert.Null(arrival.Files);
        Assert.Equal("single.bin", arrival.FileNamesText);
    }

    [Fact]
    public void Arrival_AcceptsStringAndSingleObjectFiles()
    {
        var stringForm = FileTransferCodec.DecodeArrival(JsonNode.Parse("""{"operationId":"op-3","files":"raw.jpg"}"""))!;
        Assert.Equal(1, stringForm.FileCount);
        Assert.Equal("raw.jpg", Assert.Single(stringForm.Files!).FileName);

        var objectForm = FileTransferCodec.DecodeArrival(JsonNode.Parse("""{"operationId":"op-4","files":{"fileName":"doc.pdf"}}"""))!;
        Assert.Equal(1, objectForm.FileCount);
        Assert.Equal("doc.pdf", Assert.Single(objectForm.Files!).FileName);
    }

    [Fact]
    public void Arrival_RequiresOperationId()
    {
        Assert.Null(FileTransferCodec.DecodeArrival(JsonNode.Parse("""{"deviceId":"00010001","files":[]}""")));
        Assert.Null(FileTransferCodec.DecodeArrival(null));
    }

    [Fact]
    public void Arrival_UsesTaskIdWhenOperationIdMissing()
    {
        var arrival = FileTransferCodec.DecodeArrival(JsonNode.Parse("""{"taskId":"task-7","deviceId":"00010001"}"""))!;

        Assert.Equal("task-7", arrival.OperationId);
        Assert.Equal(0, arrival.FileCount);
    }

    // ---- 热点事件：role + 规则 4 的合成进度 ----

    [Fact]
    public void Hotspot_DecodesRoleAndSuccess()
    {
        var failure = FileTransferCodec.DecodeHotspot(JsonNode.Parse(
            """{"operationId":"op-9","deviceId":"00010001","role":"send","success":false,"error":"hotspot connect failed"}"""))!;

        Assert.Equal("op-9", failure.OperationId);
        Assert.Equal("send", failure.Role);
        Assert.False(failure.Success);
        Assert.Equal("hotspot connect failed", failure.Error);

        var pending = FileTransferCodec.DecodeHotspot(JsonNode.Parse(
            """{"operationId":"op-10","deviceId":"00010001","role":"send"}"""))!;

        Assert.Equal("op-10", pending.OperationId);
        Assert.Null(pending.Success);
    }

    [Fact]
    public void Hotspot_ComposesPendingAndFailureProgress()
    {
        var pending = FileTransferCodec.ComposeHotspotPending(new HotspotTransferEvent
        {
            OperationId = "op-9",
            DeviceId = "00010001",
            Role = "send",
        })!;

        Assert.Equal("send", pending.Direction);
        Assert.Equal("running", pending.Status);
        Assert.Equal(0.0, pending.Progress);
        Assert.Equal("00010001", pending.DeviceId);

        var failed = FileTransferCodec.ComposeHotspotFailure(new HotspotTransferEvent
        {
            OperationId = "op-9",
            DeviceId = "00010001",
            Role = "send",
            Success = false,
            Error = "hotspot connect failed",
        })!;

        Assert.Equal("failed", failed.Status);
        Assert.Equal("hotspot connect failed", failed.Error);
        Assert.Equal(0, failed.Percent);
    }

    [Fact]
    public void Hotspot_DoesNotSynthesizeForReceiveRoleOrSuccess()
    {
        Assert.Null(FileTransferCodec.ComposeHotspotPending(new HotspotTransferEvent { OperationId = "op", Role = "receive" }));
        Assert.Null(FileTransferCodec.ComposeHotspotPending(new HotspotTransferEvent { OperationId = "op", DeviceId = "00010001", Role = "receive" }));
        Assert.Null(FileTransferCodec.ComposeHotspotFailure(new HotspotTransferEvent { OperationId = "op", Role = "receive", Success = false }));
        Assert.Null(FileTransferCodec.ComposeHotspotFailure(new HotspotTransferEvent { OperationId = "op", Role = "send", Success = true }));
        Assert.Null(FileTransferCodec.ComposeHotspotFailure(null));
    }

    // ---- 参数构建 ----

    [Fact]
    public void RespondPayload_UsesAcceptField()
    {
        var payload = FileTransferCodec.BuildRespondPayload("op-1", accept: true, deviceId: "00010001");

        Assert.Equal("op-1", payload["operationId"]!.GetValue<string>());
        Assert.True(payload["accept"]!.GetValue<bool>());
        Assert.Equal("00010001", payload["deviceId"]!.GetValue<string>());
        // 原生不认 accepted 这个 key
        Assert.Null(payload["accepted"]);
    }

    [Fact]
    public void RespondPayload_RejectsMissingOperationId()
    {
        var exception = Assert.Throws<InterconnectException>(() => FileTransferCodec.BuildRespondPayload("  ", accept: false));
        Assert.Equal(InterconnectErrors.InvalidParams, exception.Code);
    }

    [Fact]
    public void SendPayload_NormalizesDeviceIdAndKeepsFilePaths()
    {
        var payload = FileTransferCodec.BuildSendPayload("10001", [@"C:\temp\report.pdf"]);

        Assert.Equal("00010001", payload["deviceId"]!.GetValue<string>());
        Assert.Equal(
            @"C:\temp\report.pdf",
            payload["filePaths"]!.AsArray()[0]!.GetValue<string>());
    }

    // ---- 客户端侧的真实链路行为 ----

    [Fact]
    public async Task Client_SendNormalizesHexDeviceIdInRequest()
    {
        await using var transport = InMemoryTransport.Create();
        await using var host = new JsonRpcServerHost(new JsonRpcServerOptions(), transport.Server);
        JsonNode? sent = null;
        host.Handle(InterconnectMethods.GetFileTransferStatus, (_, _) =>
            Task.FromResult<JsonNode?>(JsonNode.Parse("""{"count":0,"transfers":[]}""")));
        host.Handle(InterconnectMethods.SendFileTransfer, (parameters, _) =>
        {
            sent = parameters?.DeepClone();
            return Task.FromResult<JsonNode?>(new JsonObject
            {
                ["accepted"] = false,
                ["operationId"] = "op-1",
                ["reason"] = "Device not found or unavailable",
            });
        });
        await host.StartAsync();

        await using var client = new InterconnectClient(new InterconnectClientOptions
        {
            Connector = transport.Client,
            AutoReconnect = false,
        });
        await client.ConnectAsync();

        var result = await client.SendFileTransferAsync("10001", [@"C:\temp\ok.txt"]);

        Assert.False(result!.Accepted);
        Assert.Equal("Device not found or unavailable", result.Reason);
        Assert.Equal("00010001", sent!["deviceId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Client_ReportsBusyFromRealStatusShapeForSameDeviceOnly()
    {
        await using var transport = InMemoryTransport.Create();
        await using var host = new JsonRpcServerHost(new JsonRpcServerOptions(), transport.Server);
        host.Handle(InterconnectMethods.GetFileTransferStatus, (_, _) =>
            Task.FromResult<JsonNode?>(JsonNode.Parse(
                """{"count":1,"transfers":[{"operationId":"op-1","deviceId":"00010001","status":"running"}]}""")));
        host.Handle(InterconnectMethods.SendFileTransfer, (_, _) =>
            Task.FromResult<JsonNode?>(new JsonObject { ["accepted"] = true, ["operationId"] = "op-2" }));
        await host.StartAsync();

        await using var client = new InterconnectClient(new InterconnectClientOptions
        {
            Connector = transport.Client,
            AutoReconnect = false,
        });
        await client.ConnectAsync();

        var busy = await client.SendFileTransferAsync("10001", [@"C:\temp\ok.txt"]);
        Assert.False(busy!.Accepted);
        Assert.Equal(InterconnectClient.FileTransferDeviceBusy, busy.Reason);

        // 其它设备不受这台设备的进行中传输影响
        var other = await client.SendFileTransferAsync("C11CDE2B", [@"C:\temp\ok.txt"]);
        Assert.True(other!.Accepted);
    }

    [Fact]
    public async Task Client_RespondToTransferSendsAcceptField()
    {
        await using var transport = InMemoryTransport.Create();
        await using var host = new JsonRpcServerHost(new JsonRpcServerOptions(), transport.Server);
        JsonNode? sent = null;
        JsonNode? reply = null;
        host.Handle(InterconnectMethods.RespondToTransfer, (parameters, _) =>
        {
            sent = parameters?.DeepClone();
            reply = parameters?["accept"] is null
                ? new JsonObject { ["accepted"] = false, ["reason"] = "Missing required params: operationId or accept" }
                : new JsonObject { ["accepted"] = true, ["operationId"] = "op-1" };
            return Task.FromResult<JsonNode?>(reply);
        });
        await host.StartAsync();

        await using var client = new InterconnectClient(new InterconnectClientOptions
        {
            Connector = transport.Client,
            AutoReconnect = false,
        });
        await client.ConnectAsync();

        var result = await client.RespondToTransferAsync("op-1", accept: false, deviceId: "00010001");

        Assert.True(result!.Accepted);
        Assert.False(sent!["accept"]!.GetValue<bool>());
        Assert.Null(sent["accepted"]);
    }

    [Fact]
    public async Task Client_TryRefreshDiscoveryToleratesMethodNotFound()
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

        // 原生 1.2.0.34 未实现该方法 → -32601，兼容入口应返回 null 而不是抛异常
        var result = await client.TryRefreshFileTransferDiscoveryAsync();

        Assert.Null(result);
    }

    // ---- Mock 宿主对齐真实行为 ----

    [Fact]
    public async Task Mock_StatusUsesRealShapeAndUnknownDeviceFails()
    {
        await using var mock = new MiHome.Interconnect.Mock.MockInterconnectServer();
        await mock.StartAsync();
        await using var client = mock.CreateClient();
        await client.ConnectAsync();

        var empty = await client.GetFileTransferStatusAsync();
        Assert.Equal(0, empty!.Count);
        Assert.Empty(empty.Transfers!);
        Assert.Equal("idle", empty.EffectiveStatus);

        var result = await client.SendFileTransferAsync("mock-unknown-1", [@"C:\temp\ok.txt"]);

        Assert.False(result!.Accepted);
        Assert.Equal("Device not found or unavailable", result.Reason);

        var status = await client.GetFileTransferStatusAsync();
        Assert.Equal(1, status!.Count);
        Assert.Equal("failed", Assert.Single(status.Transfers!).Status);
    }
}
