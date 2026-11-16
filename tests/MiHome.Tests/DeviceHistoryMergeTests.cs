using MiHome.Interconnect.Client;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 设备列表两处「看不见设备」的回归：
/// <list type="number">
/// <item>原生 <c>listDevices</c> 只回此刻发现到的设备，对端离线时是空数组 —— HC 官方界面会把
/// <c>device-history.json</c> 里的设备补成离线项，我们照同样口径合并。</item>
/// <item>历史文件按 uid 分组，换过账号的机器上混着别人的设备 —— 必须按当前账号选分组。</item>
/// </list>
/// </summary>
public sealed class DeviceHistoryMergeTests
{
    private const string TwoAccountsJson = """
        {
          "version": 2,
          "accounts": {
            "2218394416": [
              {
                "id": "7A6B12A2",
                "name": "lytree",
                "type": "phone",
                "selected": true,
                "history": true,
                "sameAccount": true,
                "modelCode": "24129PN74C",
                "marketName": "Xiaomi 15",
                "lastSeenAt": 1794032058515,
                "capabilities": { "clipboard": true, "fileTransfer": true, "sharedDesktop": true }
              },
              {
                "id": "D367017C",
                "name": "lytree 的 Xiaomi Pad 9 Pro Max",
                "type": "pad",
                "lastSeenAt": 1794031000000,
                "capabilities": { "fileTransfer": true }
              }
            ],
            "9999999999": [
              {
                "id": "AAAA1111",
                "name": "别人的手机",
                "type": "phone",
                "lastSeenAt": 1794030000000
              }
            ]
          }
        }
        """;

    [Fact]
    public void Parse_PicksTheCurrentAccountGroup()
    {
        var devices = DeviceHistoryArchive.Parse(TwoAccountsJson, "2218394416");

        Assert.Equal(2, devices.Count);
        Assert.DoesNotContain(devices, d => d.Id == "AAAA1111");
        Assert.Equal("Xiaomi 15", devices[0].MarketName);
    }

    [Fact]
    public void Parse_UnknownAccount_DoesNotBorrowAnotherAccountsDevices()
    {
        // 有 uid 但文件里没这一组：宁可不补，也不把别人的设备列出来
        Assert.Empty(DeviceHistoryArchive.Parse(TwoAccountsJson, "1234567890"));
    }

    [Fact]
    public void Parse_NoAccountId_UsesSingleAccountFileOnly()
    {
        Assert.Empty(DeviceHistoryArchive.Parse(TwoAccountsJson, accountId: null));

        var single = DeviceHistoryArchive.Parse("""
            { "accounts": { "2218394416": [ { "id": "7A6B12A2", "name": "lytree" } ] } }
            """, accountId: null);

        Assert.Single(single);
        Assert.Equal("7A6B12A2", single[0].Id);
    }

    [Fact]
    public void Parse_HistoryEntriesAreOffline()
    {
        var device = DeviceHistoryArchive.Parse(TwoAccountsJson, "2218394416")[0];

        // 历史里没有 online 字段：合并进列表时必须显式标成离线，否则界面会当成在线设备去发文件
        Assert.False(device.IsOnline);
        Assert.True(device.History);
        Assert.True(device.Capabilities.FileTransfer);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ not json")]
    [InlineData("""{ "accounts": { } }""")]
    [InlineData("""{ "version": 2 }""")]
    public void Parse_BrokenOrEmptyPayload_ReturnsEmpty(string json)
        => Assert.Empty(DeviceHistoryArchive.Parse(json, "2218394416"));

    [Fact]
    public void Merge_NativeWinsAndHistoryFillsTheGap()
    {
        var native = new[] { Device("7A6B12A2", online: true) };
        var history = new[] { Device("7A6B12A2", online: false), Device("D367017C", online: false) };

        var merged = DeviceListMerge.Merge(native, history);

        Assert.Equal(2, merged.Count);
        // 同一个 id 只保留原生那条（它带此刻的能力位与在线态）
        Assert.True(merged[0].IsOnline);
        Assert.False(merged[1].IsOnline);
        Assert.Equal("D367017C", merged[1].Id);
    }

    [Fact]
    public void Merge_TreatsCaseAndShortFormsAsTheSameDevice()
    {
        var native = new[] { Device("7a6b12a2", online: true) };
        var history = new[] { Device("7A6B12A2", online: false), Device("010001", online: false) };

        var merged = DeviceListMerge.Merge(native, history);

        // 小写 / 大写是同一台；"010001" 归一化成 00010001，与本批无关，仍应保留
        Assert.Equal(2, merged.Count);
    }

    [Fact]
    public void Merge_HistoryIsOrderedByLastSeenAndCapped()
    {
        var history = Enumerable.Range(0, 30)
            .Select(i => Device($"DEV{i:D4}", online: false, lastSeenAt: 1_000 + i))
            .ToArray();

        var merged = DeviceListMerge.Merge([], history, historyLimit: 5);

        Assert.Equal(5, merged.Count);
        Assert.Equal("DEV0029", merged[0].Id);
        Assert.Equal("DEV0025", merged[^1].Id);
    }

    [Fact]
    public void Merge_EmptyHistory_ReturnsNativeListAsIs()
    {
        var native = new[] { Device("7A6B12A2", online: true) };

        Assert.Same(native, DeviceListMerge.Merge(native, []));
    }

    private static InterconnectDevice Device(string id, bool online, long? lastSeenAt = null)
        => new() { Id = id, Name = id, Online = online, History = !online, LastSeenAt = lastSeenAt };
}
