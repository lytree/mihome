using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Xpm;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 电脑管家（XPM）账号态的映射。
/// <para>
/// 用例里的 JSON 取自 2026-11-17 在 6.0.0.39 上的真实返回：
/// <c>miAccount.getLoginStatus</c> 只回 <c>{"ok":true}</c>，
/// uid 在 <c>devicepin.getPinnedDevices</c> 的 <c>currentAccountId</c> 里。
/// </para>
/// </summary>
public sealed class XpmAccountStatusTests
{
    /// <summary>6.0.0.39 实测：登录态方法成功但没有任何登录字段。</summary>
    private const string LoginStatusWithoutFields = """
        {"code":0,"data":{"method":"smartshare.miAccount.getLoginStatus","ok":true},"message":""}
        """;

    /// <summary>6.0.0.39 实测：置顶设备回包带当前账号 uid。</summary>
    private const string PinnedWithoutDevices = """
        {"accounts":[],"currentAccountId":"2218394416","error":"","method":"smartshare.devicepin.getPinnedDevices","ok":true,"version":2}
        """;

    [Fact]
    public async Task AccountStatus_TakesUserIdFromCurrentAccountId()
    {
        var fake = new FakeXpmClient(new Dictionary<string, Func<JsonNode?>>(StringComparer.Ordinal)
        {
            ["smartshare.miAccount.getLoginStatus"] = () => JsonNode.Parse(LoginStatusWithoutFields),
            ["smartshare.devicepin.getPinnedDevices"] = () => JsonNode.Parse(PinnedWithoutDevices),
        });

        var status = await GetAccountStatusAsync(fake);

        Assert.True(status.LoggedIn);
        Assert.Equal("xpm", status.Source);
        Assert.Equal("2218394416", status.UserId);
    }

    [Fact]
    public async Task AccountStatus_MarksNotLoggedInWhenHostRequiresAccount()
    {
        var fake = new FakeXpmClient(new Dictionary<string, Func<JsonNode?>>(StringComparer.Ordinal)
        {
            ["smartshare.miAccount.getLoginStatus"] = () => JsonNode.Parse(LoginStatusWithoutFields),
            ["smartshare.devicepin.getPinnedDevices"] = () =>
                throw new InterconnectException(InterconnectErrors.AccountRequired, "AccountNotReady"),
        });

        var status = await GetAccountStatusAsync(fake);

        Assert.False(status.LoggedIn);
        Assert.False(status.TokenAvailable);
        Assert.Equal(string.Empty, status.UserId);
    }

    [Fact]
    public async Task AccountStatus_ShortCircuitsWhenHostReportsLoggedOut()
    {
        var fake = new FakeXpmClient(new Dictionary<string, Func<JsonNode?>>(StringComparer.Ordinal)
        {
            ["smartshare.miAccount.getLoginStatus"] = () => JsonNode.Parse("""{"loggedIn":false}"""),
            ["smartshare.devicepin.getPinnedDevices"] = () => JsonNode.Parse(PinnedWithoutDevices),
        });

        var status = await GetAccountStatusAsync(fake);

        Assert.False(status.LoggedIn);
        // 明确回了未登录就不用再问 pinned，省一次往返
        Assert.DoesNotContain("smartshare.devicepin.getPinnedDevices", fake.Calls);
    }

    [Fact]
    public async Task ListDevices_ReusesPinnedLookupWhileCacheIsWarm()
    {
        // 没有置顶设备（accounts 为空）时也要吃缓存：否则设备列表每刷新一次就多打一轮
        // getPinnedDevices——界面上传中每秒刷新一次设备列表，等于每秒一次 RPC。
        var fake = new FakeXpmClient(new Dictionary<string, Func<JsonNode?>>(StringComparer.Ordinal)
        {
            ["smartshare.deviceCenter.getDeviceList"] = () => JsonNode.Parse("""{"devices":[]}"""),
            ["smartshare.devicepin.getPinnedDevices"] = () => JsonNode.Parse(PinnedWithoutDevices),
        });

        var caller = new XpmInterconnectCaller(fake);
        await caller.CallAsync(InterconnectMethods.ListDevices, null, null, CancellationToken.None);
        await caller.CallAsync(InterconnectMethods.ListDevices, null, null, CancellationToken.None);

        Assert.Equal(1, fake.Calls.Count(call => call == "smartshare.devicepin.getPinnedDevices"));
    }

    [Theory]
    [InlineData("null", false)]
    [InlineData("{}", false)]
    [InlineData("{\"loggedIn\":null}", false)]
    [InlineData("{\"loggedIn\":false}", true)]
    [InlineData("{\"loggedIn\":true}", true)]
    public void AccountStatus_DistinguishesUnavailableFromSignedOut(string payload, bool known)
        => Assert.Equal(known, AccountStatus.FromJson(JsonNode.Parse(payload)).HasLoginState);

    [Fact]
    public async Task EmptyTransferList_SkipsProgressQuery()
    {
        var fake = new FakeXpmClient(new()
        {
            ["smartshare.midrop.task.status.get"] = () => JsonNode.Parse("""{"statuses":[]}"""),
        });
        await new XpmInterconnectCaller(fake).CallAsync(
            InterconnectMethods.GetFileTransferStatus, null, null, CancellationToken.None);
        Assert.Single(fake.Calls);
    }

    [Fact]
    public async Task Ping_ProbesHostEvenWithNoDevices()
    {
        var fake = new FakeXpmClient(new()
        {
            ["smartshare.deviceCenter.getDeviceList"] = () => JsonNode.Parse("""{"devices":[]}"""),
        });
        var result = await new XpmInterconnectCaller(fake).CallAsync(
            InterconnectMethods.Ping, new JsonObject { ["clientTs"] = 42 }, null, CancellationToken.None);
        Assert.Equal("smartshare.deviceCenter.getDeviceList", Assert.Single(fake.Calls));
        Assert.Equal(42, result!["clientTs"]!.GetValue<int>());
    }

    [Fact]
    public async Task Ping_PropagatesHostFailure()
    {
        var fake = new FakeXpmClient(new()
        {
            ["smartshare.deviceCenter.getDeviceList"] = () => throw new IOException(),
        });
        await Assert.ThrowsAsync<IOException>(() => new XpmInterconnectCaller(fake)
            .CallAsync(InterconnectMethods.Ping, null, null, CancellationToken.None));
    }

    [Fact]
    public void TaskHistory_BoundsRetainedDirections()
    {
        var caller = new XpmInterconnectCaller(new FakeXpmClient(new()));
        for (var i = 0; i <= 4096; i++)
            caller.RememberEvent(new JsonObject { ["taskId"] = $"task{i}", ["type"] = 1 });
        Assert.Null(caller.DirectionOf("task0"));
        Assert.Equal("receive", caller.DirectionOf("task4096"));
    }

    private static async Task<AccountStatus> GetAccountStatusAsync(IXpmSmartShareClient fake)
    {
        var caller = new XpmInterconnectCaller(fake);
        var payload = await caller.CallAsync(
            InterconnectMethods.GetAccountStatus, null, null, CancellationToken.None);

        return AccountStatus.FromJson(payload);
    }

    private sealed class FakeXpmClient(Dictionary<string, Func<JsonNode?>> handlers) : IXpmSmartShareClient
    {
        public List<string> Calls { get; } = [];

        public Task<JsonNode?> InvokeAsync(
            string method,
            JsonObject? parameters,
            int? timeoutMs,
            CancellationToken cancellationToken)
        {
            Calls.Add(method);

            if (!handlers.TryGetValue(method, out var handler))
            {
                throw new InterconnectException(
                    InterconnectErrors.MethodNotFound, $"{method} 未在测试里登记");
            }

            return Task.FromResult(handler());
        }
    }
}
