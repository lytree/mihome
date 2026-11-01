using System.Text.Json.Nodes;
using MiHome.Interconnect.SmartShare;
using MiHome.Interconnect.SmartShare.Mock;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 剪贴板粘贴链测试：条目解析（<c>thumbnailDataList.list[]</c>，A 级反编译
/// <c>XiaomiClipboard.SmartShareRpcClient</c>）、事件字段（<c>totalSize/currentSize</c> 等）
/// 与门面参数形状（seq/device 双键名、<c>setClipboardData</c> 七字段）。
/// </summary>
public class SmartShareClipboardTests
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
    public void ParseItems_MapsRemoteAndLocalEntries()
    {
        var payload = (JsonObject)JsonNode.Parse(
            """
            {"list":[
              {"seqId":3,"deviceId":"d1","deviceName":"Xiaomi 15","deviceType":1,"source":1,
               "thumbnailData":[
                 {"dataType":3,"fileName":"","transferData":"你好，世界","isCompleteData":true,"dataSize":5},
                 {"dataType":4,"fileName":"","transferData":"<p>hi</p>","isCompleteData":true,"dataSize":12}
               ]},
              {"seqId":9,"deviceId":"","deviceName":"","deviceType":0,"source":0,
               "thumbnailData":[
                 {"dataType":2,"fileName":"report.pdf","transferData":"","isCompleteData":false,"dataSize":2048}
               ]},
              {"seqId":11,"deviceId":"d2","deviceName":"Pad","deviceType":2,"source":1}
            ]}
            """)!;

        var items = ClipboardProtocol.ParseItems(payload);

        Assert.Equal(3, items.Count);

        var remote = items[0];
        Assert.Equal(3, remote.SeqId);
        Assert.Equal("d1", remote.DeviceId);
        Assert.Equal(ClipboardDeviceSource.Phone, remote.DeviceType);
        Assert.Equal(ClipboardItemSource.Remote, remote.Source);
        Assert.Equal(2, remote.Thumbnails.Count);
        Assert.True(remote.HasText);
        Assert.Equal(ClipboardThumbnailType.Text, remote.Primary!.DataType);
        Assert.Equal(5, remote.Primary.DataSize);

        var local = items[1];
        Assert.Equal(ClipboardItemSource.Local, local.Source);
        Assert.Equal(ClipboardDeviceSource.Pc, local.DeviceType);
        Assert.Equal("report.pdf", local.Primary!.FileName);
        Assert.Equal(2048, local.Primary.DataSize);
        Assert.False(local.Primary.IsCompleteData);
        Assert.False(local.HasText);

        // 名称存在时直接用；无缩略图时 Primary 为 null
        Assert.Equal("Pad", items[2].DisplayName);
        Assert.Null(items[2].Primary);
        Assert.False(items[2].HasText);
    }

    [Fact]
    public void ParseItems_AcceptsBareArrayAndEmpty()
    {
        Assert.Empty(ClipboardProtocol.ParseItems(null));
        Assert.Empty(ClipboardProtocol.ParseItems(new JsonObject { ["list"] = new JsonArray() }));

        var bare = (JsonArray)JsonNode.Parse("""[{"seqId":1,"deviceId":"d","source":0}]""")!;
        Assert.Single(ClipboardProtocol.ParseItems(bare));
    }

    [Theory]
    [InlineData(0, ClipboardDeviceSource.Pc)]
    [InlineData(1, ClipboardDeviceSource.Phone)]
    [InlineData(3, ClipboardDeviceSource.Tv)]
    [InlineData(9, ClipboardDeviceSource.Pc)]
    public void ParseDeviceSource_ClampsOutOfRange(int value, ClipboardDeviceSource expected)
        => Assert.Equal(expected, ClipboardProtocol.ParseDeviceSource(value));

    [Theory]
    [InlineData(1, ClipboardThumbnailType.Image)]
    [InlineData(4, ClipboardThumbnailType.Html)]
    [InlineData(0, ClipboardThumbnailType.Text)]
    [InlineData(7, ClipboardThumbnailType.Text)]
    public void ParseThumbnailType_ClampsOutOfRange(int value, ClipboardThumbnailType expected)
        => Assert.Equal(expected, ClipboardProtocol.ParseThumbnailType(value));

    [Fact]
    public void ClipboardEvent_ReadsClipboardProcessFieldNames()
    {
        var evt = (ClipboardSyncEvent)SmartShareEventParser.Parse(
            "smartshare.relayBox.event.clipboardSync.transferProgress",
            (JsonObject)JsonNode.Parse("""{"eventId":7,"totalSize":1000,"currentSize":250}""")!);

        Assert.Equal(7, evt.EventId);
        Assert.Equal(1000L, evt.TotalSize);
        Assert.Equal(250L, evt.CurrentSize);
        Assert.Equal(0.25d, evt.Progress);
    }

    [Fact]
    public void ClipboardEvent_ProgressFallsBackToMainAppFieldNames()
    {
        var evt = (ClipboardSyncEvent)SmartShareEventParser.Parse(
            "smartshare.relayBox.event.clipboardSync.transferProgress",
            (JsonObject)JsonNode.Parse("""{"totalLength":800,"transferredLength":600}""")!);

        Assert.Equal(0.75d, evt.Progress);
    }

    [Fact]
    public void ClipboardEvent_RequestResultKeepsNumericAndStringErrorType()
    {
        var numeric = (ClipboardSyncEvent)SmartShareEventParser.Parse(
            "smartshare.relayBox.event.clipboardSync.requestResult",
            (JsonObject)JsonNode.Parse("""{"deviceId":"d1","errorType":2,"seqId":5}""")!);
        var text = (ClipboardSyncEvent)SmartShareEventParser.Parse(
            "smartshare.relayBox.event.clipboardSync.requestResult",
            (JsonObject)JsonNode.Parse("""{"device_id":"d1","error_type":"timeout","seq_id":5}""")!);

        Assert.Equal(2, numeric.ErrorCode);
        Assert.Equal("2", numeric.ErrorType);
        Assert.Null(text.ErrorCode);
        Assert.Equal("timeout", text.ErrorType);
    }

    [Fact]
    public void ClipboardEvent_ThumbnailListPopulatesItems()
    {
        var evt = (ClipboardSyncEvent)SmartShareEventParser.Parse(
            "smartshare.relayBox.event.clipboardSync.thumbnailDataList",
            (JsonObject)JsonNode.Parse(
                """
                {"list":[{"seqId":1,"deviceId":"d","deviceName":"Phone","deviceType":1,"source":1,
                 "thumbnailData":[{"dataType":3,"transferData":"hello","dataSize":5}]}]}
                """)!);

        Assert.Single(evt.Items);
        Assert.True(evt.Items[0].HasText);
        Assert.Equal("hello", evt.Items[0].Primary!.TransferData);
    }

    [Fact]
    public async Task StartPasteAndCopy_SendDualNamingKeys()
    {
        var calls = new List<(string Method, JsonNode? Parameters)>();
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            calls.Add((method, parameters?.DeepClone()));
            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        calls.Clear();
        Assert.True(await gateway.StartClipboardPasteAsync(5, "d1"));
        Assert.True(await gateway.StartClipboardCopyAsync(6, "d2"));

        var paste = calls[0].Parameters!;
        var copy = calls[1].Parameters!;

        Assert.Equal(SmartShareMethods.ClipboardStartPaste, calls[0].Method);
        Assert.Equal("5", paste["seq_id"]!.ToString());
        Assert.Equal("5", paste["seqId"]!.ToString());
        Assert.Equal("d1", paste["device_id"]!.ToString());
        Assert.Equal("d1", paste["deviceId"]!.ToString());
        Assert.Equal(SmartShareMethods.ClipboardStartCopy, calls[1].Method);
        Assert.Equal("6", copy["seqId"]!.ToString());
    }

    [Fact]
    public async Task ShowClipboardList_SendsOpenFlag()
    {
        JsonNode? captured = null;
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method == SmartShareMethods.ClipboardShowList)
            {
                captured = parameters?.DeepClone();
            }

            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.ShowClipboardListAsync(open: false));
        Assert.False(captured!["open"]!.GetValue<bool>());
    }

    [Fact]
    public async Task SetClipboardData_SendsSevenNativeFields()
    {
        JsonNode? captured = null;
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method == SmartShareMethods.ClipboardSetData)
            {
                captured = parameters?.DeepClone();
            }

            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.SetClipboardDataAsync(
            eventId: 9,
            deviceId: "d1",
            deviceName: "Xiaomi 15",
            fileName: "a.png",
            source: ClipboardItemSource.Remote,
            cutoff: true,
            p2p: false));

        Assert.NotNull(captured);
        Assert.Equal("9", captured!["eventId"]!.ToString());
        Assert.Equal("d1", captured["deviceId"]!.ToString());
        Assert.Equal("Xiaomi 15", captured["deviceName"]!.ToString());
        Assert.Equal("a.png", captured["fileName"]!.ToString());
        Assert.Equal("1", captured["source"]!.ToString());
        Assert.True(captured["cutoff"]!.GetValue<bool>());
        Assert.False(captured["p2p"]!.GetValue<bool>());
    }

    [Fact]
    public async Task DataSyncNotify_SendsActionResultAndDualKeys()
    {
        JsonNode? captured = null;
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            if (method == SmartShareMethods.ClipboardDataSyncNotify)
            {
                captured = parameters?.DeepClone();
            }

            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        Assert.True(await gateway.NotifyClipboardDataSyncAsync(actionResult: 0, errorType: 5, seqId: 7, deviceId: "d1"));

        Assert.Equal("0", captured!["actionResult"]!.ToString());
        Assert.Equal("5", captured["errorType"]!.ToString());
        Assert.Equal("7", captured["seqId"]!.ToString());
        Assert.Equal("7", captured["seq_id"]!.ToString());
        Assert.Equal("d1", captured["deviceId"]!.ToString());
        Assert.Equal("d1", captured["device_id"]!.ToString());
    }

    [Fact]
    public async Task SimpleChainMethods_SendExpectedParameters()
    {
        var calls = new List<(string Method, JsonNode? Parameters)>();
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            calls.Add((method, parameters?.DeepClone()));
            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        calls.Clear();
        Assert.True(await gateway.CancelClipboardPasteAsync());
        Assert.True(await gateway.StopReceiveClipboardFileAsync());
        Assert.True(await gateway.DisableClipboardTipAsync());
        Assert.True(await gateway.ReportClipboardChannelErrorAsync(3));
        Assert.True(await gateway.ShowClipboardConflictTipAsync(4, "d1"));
        Assert.True(await gateway.OpenUrlAsync("https://example.org"));
        Assert.True(await gateway.OpenClipboardRemoteUrlAsync(8, "d1"));
        Assert.True(await gateway.DeleteClipboardItemAsync(9, "d2"));

        Assert.Equal(SmartShareMethods.ClipboardCancelPaste, calls[0].Method);
        Assert.Equal(SmartShareMethods.ClipboardStopReceiveFile, calls[1].Method);
        Assert.Equal(SmartShareMethods.ClipboardDisableTip, calls[2].Method);
        Assert.Equal("3", calls[3].Parameters!["errorCode"]!.ToString());
        Assert.Equal("4", calls[4].Parameters!["eventId"]!.ToString());
        Assert.Equal("https://example.org", calls[5].Parameters!["url"]!.ToString());
        Assert.Equal("8", calls[6].Parameters!["seqId"]!.ToString());
        Assert.Equal("9", calls[7].Parameters!["seqId"]!.ToString());
    }

    [Fact]
    public async Task TrayAndShortcutSettings_ReadBothResultShapes()
    {
        var (backend, gateway) = await CreateAsync((method, _) => method switch
        {
            SmartShareMethods.ClipboardGetTrayIconVisible => new JsonObject { ["visible"] = true },
            SmartShareMethods.ClipboardGetShortcutKey => JsonValue.Create("Ctrl+Shift+V"),
            SmartShareMethods.ClipboardCheckShortcut => new JsonObject { ["available"] = false },
            _ => new JsonObject { ["ok"] = true },
        });
        await using var backendScope = backend;

        Assert.True(await gateway.GetClipboardTrayIconVisibleAsync());
        Assert.Equal("Ctrl+Shift+V", await gateway.GetClipboardShortcutAsync());
        Assert.False(await gateway.CheckClipboardShortcutAsync());
    }

    [Fact]
    public async Task TrayAndShortcutWrites_SendInferredFields()
    {
        var calls = new List<(string Method, JsonNode? Parameters)>();
        var (backend, gateway) = await CreateAsync((method, parameters) =>
        {
            calls.Add((method, parameters?.DeepClone()));
            return new JsonObject { ["ok"] = true };
        });
        await using var backendScope = backend;

        calls.Clear();
        Assert.True(await gateway.SetClipboardTrayIconVisibleAsync(true));
        Assert.True(await gateway.UpdateClipboardShortcutAsync("Alt+V"));
        Assert.True(await gateway.SyncClipboardProgressAsync(1, 200, 400));
        Assert.True(await gateway.UpdateClipboardTransferProgressAsync(2, 500, 1000));
        Assert.True(await gateway.DisableClipboardMessageAsync());

        Assert.Equal("true", calls[0].Parameters!["visible"]!.ToString());
        Assert.Equal("Alt+V", calls[1].Parameters!["shortcutKey"]!.ToString());
        Assert.Equal("200", calls[2].Parameters!["currentSize"]!.ToString());
        Assert.Equal("400", calls[2].Parameters!["totalSize"]!.ToString());
        Assert.Equal("1000", calls[3].Parameters!["totalSize"]!.ToString());
        Assert.Equal(SmartShareMethods.DisableClipboardMessage, calls[4].Method);
    }

    [Fact]
    public void ClipboardItem_PreviewFallsBackToFileNameThenDevice()
    {
        var image = new ClipboardItem
        {
            SeqId = 1,
            DeviceId = "d",
            DeviceName = "Phone",
            DeviceType = ClipboardDeviceSource.Phone,
            Source = ClipboardItemSource.Remote,
            Thumbnails =
            [
                new ClipboardThumbnail(ClipboardThumbnailType.Image, "photo.png", string.Empty, true, 4096),
            ],
        };

        Assert.Equal("photo.png", image.PreviewText);
        Assert.Equal("图片", image.KindText);
        Assert.Equal("4.0 KB", image.SizeText);
        Assert.Equal("Phone · 远端 · 图片 · 4.0 KB", image.MetaText);

        var empty = new ClipboardItem { SeqId = 2, DeviceId = "d", DeviceType = ClipboardDeviceSource.Pc, Source = ClipboardItemSource.Local };
        Assert.Equal("(空条目)", empty.PreviewText);
        Assert.Equal("电脑 · 本机 · 内容", empty.MetaText);
    }

    [Fact]
    public void ClipboardItem_PreviewTruncatesTextPayload()
    {
        var longText = new string('x', 80);
        var item = new ClipboardItem
        {
            SeqId = 3,
            DeviceId = "d",
            DeviceType = ClipboardDeviceSource.Phone,
            Source = ClipboardItemSource.Remote,
            Thumbnails = [new ClipboardThumbnail(ClipboardThumbnailType.Text, string.Empty, longText, true, 80)],
        };

        Assert.Equal(61, item.PreviewText.Length);   // 60 + 省略号
        Assert.True(item.PreviewText.EndsWith('…'));
    }
}
