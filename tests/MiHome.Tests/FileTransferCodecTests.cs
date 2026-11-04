using System.Text;
using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Hosting;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;
using MiHome.Interconnect.Transport;
using Xunit;

namespace MiHome.Tests;

public sealed class FileTransferCodecTests
{
    [Fact]
    public void DecodeStatus_RealShape_CountAndTransfers()
    {
        var status = FileTransferCodec.DecodeStatus(new JsonObject
        {
            ["count"] = 2,
            ["transfers"] = new JsonArray
            {
                new JsonObject
                {
                    ["operationId"] = "op-1",
                    ["deviceId"] = "00010001",
                    ["direction"] = "send",
                    ["status"] = "running",
                    ["progress"] = 0.4,
                    ["currentSize"] = 400,
                    ["totalSize"] = 1000,
                    ["fileCount"] = 1,
                    ["fileName"] = "a.txt",
                    ["fileType"] = "file",
                },
                new JsonObject
                {
                    ["operationId"] = "op-2",
                    ["deviceId"] = "00010001",
                    ["status"] = "completed",
                },
            },
        });

        Assert.NotNull(status);
        Assert.Equal(2, status!.Count);
        Assert.Equal(2, status.Transfers.Count);
        Assert.True(status.Running);
        Assert.Equal("running", status.EffectiveStatus);
        Assert.Equal(0.4, status.Transfers[0].Percent);
        Assert.Equal("400 B / 1000 B", status.Transfers[0].SizeText);
    }

    [Fact]
    public void DecodeStatus_LegacyShape_IsReadTolerantly()
    {
        var status = FileTransferCodec.DecodeStatus(new JsonObject
        {
            ["running"] = true,
            ["status"] = "sending",
            ["progress"] = 0.5,
        });

        Assert.NotNull(status);
        Assert.True(status!.Running);
        Assert.Equal("sending", status.Status);
        Assert.Empty(status.Transfers);
        Assert.True(status.IsBusyFor("00010001"));
    }

    [Fact]
    public void IsBusyFor_IgnoresCompletedEntries()
    {
        var status = new FileTransferStatus
        {
            Transfers =
            [
                new FileTransferItem { DeviceId = "00010001", Status = "completed" },
                new FileTransferItem { DeviceId = "00010001", Status = "failed" },
            ],
        };

        Assert.False(status.IsBusyFor("00010001"));
        Assert.False(new FileTransferStatus { Status = "idle" }.IsBusyFor("00010001"));
        Assert.True(new FileTransferStatus { Status = "waiting" }.IsBusyFor("00010001"));
    }

    [Fact]
    public void DecodeProgress_TaskIdIsOperationCandidate_MessageBecomesError()
    {
        var progress = FileTransferCodec.DecodeProgress(new JsonObject
        {
            ["taskId"] = "t-9",
            ["deviceId"] = "00010001",
            ["direction"] = "receive",
            ["status"] = "failed",
            ["message"] = "对端已拒绝",
        });

        Assert.NotNull(progress);
        Assert.Equal("t-9", progress!.OperationId);
        Assert.Equal("t-9", progress.NativeTaskId);
        Assert.Equal("receive", progress.Direction);
        Assert.Equal("对端已拒绝", progress.Error);
        Assert.False(progress.IsActive);
    }

    [Fact]
    public void DecodeArrival_FilesArraySingleObjectAndString()
    {
        var array = FileTransferCodec.DecodeArrival(new JsonObject
        {
            ["operationId"] = "op-1",
            ["files"] = new JsonArray
            {
                new JsonObject { ["fileName"] = "a.txt", ["fileSize"] = 10 },
                new JsonObject { ["name"] = "b.png", ["size"] = 20 },
            },
        });
        Assert.NotNull(array);
        Assert.Equal(2, array!.FileCount);
        Assert.Equal("a.txt、b.png", array.FileNamesText);
        Assert.Equal(20, array.Files[1].FileSize);

        var single = FileTransferCodec.DecodeArrival(new JsonObject
        {
            ["operationId"] = "op-2",
            ["files"] = new JsonObject { ["fileName"] = "c.txt" },
        });
        Assert.Equal(1, single!.FileCount);

        var text = FileTransferCodec.DecodeArrival(new JsonObject
        {
            ["operationId"] = "op-3",
            ["files"] = "d.txt",
        });
        Assert.Equal("d.txt", text!.FileName);
        Assert.Equal(1, text.FileCount);
    }

    [Fact]
    public void Hotspot_CompositionRules()
    {
        var confirm = new HotspotTransferEvent
        {
            OperationId = "native-1",
            DeviceId = "00010001",
            Role = "send",
        };

        var pending = FileTransferCodec.ComposeHotspotPending(confirm);
        Assert.NotNull(pending);
        Assert.Equal("running", pending!.Status);
        Assert.Equal(0, pending.Percent);

        // 非 send 角色不合成占位。
        Assert.Null(FileTransferCodec.ComposeHotspotPending(new HotspotTransferEvent
        {
            OperationId = "native-2",
            Role = "receive",
        }));

        var failure = FileTransferCodec.ComposeHotspotFailure(new HotspotTransferEvent
        {
            OperationId = "native-3",
            DeviceId = "00010001",
            Role = "send",
            Success = false,
            Error = "热点连接失败",
        });
        Assert.NotNull(failure);
        Assert.Equal("failed", failure!.Status);
        Assert.Equal("热点连接失败", failure.Error);
    }

    [Fact]
    public void BuildRespondPayload_UsesAcceptNotAccepted()
    {
        var payload = FileTransferCodec.BuildRespondPayload("op-1", accept: true, deviceId: "10001");

        Assert.Equal("op-1", payload["operationId"]!.GetValue<string>());
        Assert.True(payload["accept"]!.GetValue<bool>());
        Assert.Equal("00010001", payload["deviceId"]!.GetValue<string>());
        Assert.False(payload.ContainsKey("accepted"));
    }

    [Fact]
    public void BuildSendPayload_NormalizesHexDeviceId()
    {
        var payload = FileTransferCodec.BuildSendPayload("10001", ["C:\\temp\\a.txt"]);

        Assert.Equal("00010001", payload["deviceId"]!.GetValue<string>());
        var files = payload["filePaths"] as JsonArray;
        Assert.NotNull(files);
        Assert.Equal("C:\\temp\\a.txt", files![0]!.GetValue<string>());
    }

    [Fact]
    public void BuildSendPayload_RejectsMissingDevice()
    {
        Assert.Throws<InterconnectException>(
            () => FileTransferCodec.BuildSendPayload(" ", ["a.txt"]));
    }

    [Fact]
    public void Normalizer_BackfillsDeviceAndTotalSizeForSendProgress()
    {
        var normalizer = new TransferProgressNormalizer();
        var generation = normalizer.BeginSend("00010001");
        normalizer.RecordSendPreparation(generation, 1000);
        normalizer.RecordSendAccepted(generation, "00010001", "op-1");

        var progress = normalizer.Normalize(new TransferProgress
        {
            OperationId = "task-1",
            NativeTaskId = "task-1",
            Direction = "send",
            Status = "running",
            CurrentSize = 500,
        });

        Assert.Equal("00010001", progress.DeviceId);
        Assert.Equal(1000, progress.TotalSize);
        Assert.Equal(0.5, progress.Percent);
    }

    [Fact]
    public void BuildSendPayload_MultiFilePreservesOrder()
    {
        var paths = new[] { "C:\\temp\\1.txt", "C:\\temp\\2.txt", "C:\\temp\\3.txt" };
        var payload = FileTransferCodec.BuildSendPayload("00010001", paths);

        var files = payload["filePaths"] as JsonArray;
        Assert.NotNull(files);
        Assert.Equal(paths, files!.Select(node => node!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task BuildSendPayload_ChineseLongFileName_RoundTripsThroughFrame()
    {
        const string name =
            "测试文档-2026年11月04日-超长文件名称用于验证中文编码与长度不会被截断-" +
            "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.txt";
        var path = "C:\\temp\\" + name;
        var payload = FileTransferCodec.BuildSendPayload("10001", [path]);

        var frame = JsonRpcFraming.EncodeRequest(
            "golden-cn",
            InterconnectMethods.SendFileTransfer,
            payload);
        var (server, client) = InMemoryDuplexStream.CreatePair();
        await JsonRpcFraming.WriteFrameAsync(client, frame, CancellationToken.None);

        var raw = await JsonRpcFraming.ReadFrameAsync(server, CancellationToken.None);
        var decoded = JsonRpcFraming.Decode(raw!);

        Assert.Equal("00010001", decoded.Params!["deviceId"]!.GetValue<string>());
        Assert.Equal(path, decoded.Params!["filePaths"]![0]!.GetValue<string>());
    }

    [Fact]
    public void DecodeProgress_RealNativeFailureShape()
    {
        var progress = FileTransferCodec.DecodeProgress(new JsonObject
        {
            ["operationId"] = "f6a3c0f0-1d2e-4b7a-9c11-001122334455",
            ["deviceId"] = "10001",
            ["direction"] = "send",
            ["status"] = "failed",
            ["progress"] = 0,
            ["currentSize"] = 0,
            ["totalSize"] = 123456789,
            ["fileCount"] = 3,
            ["fileName"] = "季度报告.pdf",
            ["fileType"] = "pdf",
            ["thumbnailData"] = "data:image/png;base64,AAAA",
            ["message"] = "Device not found or unavailable",
            ["error"] = "device_offline",
        });

        Assert.NotNull(progress);
        Assert.Equal("failed", progress!.Status);
        Assert.Equal("device_offline", progress.Error);
        Assert.Equal("Device not found or unavailable", progress.Message);
        Assert.Equal("季度报告.pdf", progress.FileName);
        Assert.Equal(3, progress.FileCount);
        Assert.Equal("data:image/png;base64,AAAA", progress.ThumbnailData);
        Assert.Equal(0, progress.Percent);
        Assert.False(progress.IsActive);
    }

    [Fact]
    public void DecodeProgress_HugeSizes_ClampWithoutOverflow()
    {
        var progress = FileTransferCodec.DecodeProgress(new JsonObject
        {
            ["operationId"] = "op-huge",
            ["direction"] = "SEND",
            ["status"] = "TRANSFERRING",
            ["progress"] = 1.7,
            ["currentSize"] = 9_000_000_000L,
            ["totalSize"] = 6_000_000_000L,
        });

        Assert.NotNull(progress);
        Assert.Equal("send", progress!.Direction);
        Assert.Equal("transferring", progress.Status);
        Assert.True(progress.IsActive);
        Assert.Equal(1d, progress.Percent);

        // 进度字段缺失时按 current/total 回落，同样夹在 0..1。
        var fromSizes = TransferCodecProbe(9_000_000_000L, 6_000_000_000L);
        Assert.Equal(1d, fromSizes);
    }

    [Fact]
    public void DecodeStatus_UppercaseStatus_IsNormalizedAndNotBusy()
    {
        var status = FileTransferCodec.DecodeStatus(new JsonObject
        {
            ["count"] = 1,
            ["transfers"] = new JsonArray
            {
                new JsonObject
                {
                    ["operationId"] = "op-done",
                    ["deviceId"] = "00010001",
                    ["direction"] = "Send",
                    ["status"] = "COMPLETED",
                },
            },
        });

        Assert.NotNull(status);
        Assert.Equal("completed", status!.Transfers[0].Status);
        Assert.Equal("send", status.Transfers[0].Direction);
        Assert.False(status.IsBusyFor("00010001"));
    }

    [Fact]
    public void Normalizer_BackfillsFileNameAndCountFromSendPreparation()
    {
        var normalizer = new TransferProgressNormalizer();
        var generation = normalizer.BeginSend("00010001");
        normalizer.RecordSendPreparation(
            generation,
            6,
            ["C:\\temp\\季度报告-第二份.pdf", "C:\\temp\\b.txt"]);

        var item = normalizer.NormalizeItem(new FileTransferItem
        {
            OperationId = "op-1",
            DeviceId = "10001",
            Direction = "Send",
            Status = "COMPLETED",
        });

        Assert.Equal("00010001", item.DeviceId);
        Assert.Equal("季度报告-第二份.pdf", item.FileName);
        Assert.Equal(2, item.FileCount);
    }

    private static double TransferCodecProbe(long current, long total)
        => FileTransferCodec.DecodeProgress(new JsonObject
        {
            ["operationId"] = "op-sizes",
            ["direction"] = "send",
            ["status"] = "running",
            ["currentSize"] = current,
            ["totalSize"] = total,
        })!.Percent;
}
