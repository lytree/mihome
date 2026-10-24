using Xunit;
using MiHome.Central;
using MiHome.Channels;
using MiHome.Scenes;

namespace MiHome.Tests;

public class MijiaSceneServiceTests
{
    [Fact]
    public async Task List_MarksScenesAvailableLocally()
    {
        var cloud = new FakeCatalog()
            .Add("100", "回家")
            .Add("200", "离家");
        var groups = new FakeGroups { Ids = { "100" } };

        var scenes = await new MijiaSceneService(cloud, groups).ListAsync();

        Assert.Equal(2, scenes.Count);
        Assert.True(scenes[0].Local);
        Assert.False(scenes[1].Local);
        Assert.Equal("回家", scenes[0].Name);
    }

    [Fact]
    public async Task List_AppendsLocalOnlyScenes()
    {
        var cloud = new FakeCatalog().Add("100", "回家");
        var groups = new FakeGroups { Ids = { "100", "999" } };

        var scenes = await new MijiaSceneService(cloud, groups).ListAsync();

        Assert.Equal(2, scenes.Count);
        Assert.Equal("999", scenes[1].Id);
        Assert.Null(scenes[1].Name);
        Assert.True(scenes[1].Local);
    }

    [Fact]
    public async Task List_FallsBackToLocalWhenCloudFails()
    {
        var cloud = new FakeCatalog { ListFailure = new MiHomeException("未登录") };
        var groups = new FakeGroups { Ids = { "999" } };
        var logs = new List<string>();

        var service = new MijiaSceneService(cloud, groups) { Log = logs.Add };
        var scenes = await service.ListAsync();

        Assert.Single(scenes);
        Assert.Equal("999", scenes[0].Id);
        Assert.Single(logs);
        Assert.Contains("云端场景列表不可用", logs[0]);
    }

    [Fact]
    public async Task List_PropagatesCloudFailureWithoutLocalScenes()
    {
        var cloud = new FakeCatalog { ListFailure = new MiHomeException("未登录") };

        await Assert.ThrowsAsync<MiHomeException>(
            () => new MijiaSceneService(cloud).ListAsync());
    }

    [Fact]
    public async Task Run_PrefersLocalWhenAvailable()
    {
        var cloud = new FakeCatalog().Add("100", "回家");
        var groups = new FakeGroups { Ids = { "100" } };

        var result = await new MijiaSceneService(cloud, groups).RunAsync("回家");

        Assert.True(result.Success);
        Assert.Equal(ChannelKind.CentralMqtt, result.Channel);
        Assert.Equal("100", result.SceneId);
        Assert.Empty(cloud.RunCalls);
        Assert.Equal(new[] { "100" }, groups.ExecCalls);
    }

    [Fact]
    public async Task Run_FallsBackToCloudWhenLocalFails()
    {
        var cloud = new FakeCatalog().Add("100", "回家");
        var groups = new FakeGroups { Ids = { "100" }, Reply = new MipsReply { Code = -10006, Message = "timeout" } };
        var logs = new List<string>();

        var service = new MijiaSceneService(cloud, groups) { Log = logs.Add };
        var result = await service.RunAsync("回家");

        Assert.True(result.Success);
        Assert.Equal(ChannelKind.CloudHttp, result.Channel);
        Assert.Equal(new[] { "100" }, cloud.RunCalls);
        Assert.Contains("改用云端", Assert.Single(logs));
    }

    [Fact]
    public async Task Run_UsesCloudWhenLocalDisabled()
    {
        var cloud = new FakeCatalog().Add("100", "回家");
        var groups = new FakeGroups { Ids = { "100" } };

        var result = await new MijiaSceneService(cloud, groups)
            .RunAsync("回家", preferLocal: false);

        Assert.True(result.Success);
        Assert.Equal(ChannelKind.CloudHttp, result.Channel);
        Assert.Empty(groups.ExecCalls);
        Assert.Equal(0, groups.ListCalls);
    }

    [Fact]
    public async Task Run_ExecutesByIdWithoutCloudLookup()
    {
        var cloud = new FakeCatalog { ListFailure = new MiHomeException("未登录") };
        var groups = new FakeGroups { Ids = { "100" } };

        var result = await new MijiaSceneService(cloud, groups).RunAsync("100");

        Assert.True(result.Success);
        Assert.Equal(ChannelKind.CentralMqtt, result.Channel);
        Assert.Equal(0, cloud.ListCalls);
    }

    [Fact]
    public async Task Run_ReturnsFailureWhenSceneUnknown()
    {
        var cloud = new FakeCatalog().Add("100", "回家");

        var result = await new MijiaSceneService(cloud).RunAsync("不存在的场景");

        Assert.False(result.Success);
        Assert.Contains("未找到场景", result.Message);
        Assert.Empty(cloud.RunCalls);
    }

    [Fact]
    public async Task Run_MatchesNameIgnoringSpacesAndCase()
    {
        var cloud = new FakeCatalog().Add("100", "Good Night");
        var groups = new FakeGroups { Ids = { "100" } };

        var result = await new MijiaSceneService(cloud, groups).RunAsync(" goodnight ");

        Assert.True(result.Success);
        Assert.Equal("100", result.SceneId);
    }

    [Fact]
    public async Task Run_RejectsAmbiguousName()
    {
        var cloud = new FakeCatalog()
            .Add("100", "回家")
            .Add("200", "回家");

        var error = await Assert.ThrowsAsync<MultipleDevicesFoundException>(
            () => new MijiaSceneService(cloud).RunAsync("回家"));

        Assert.Contains("100", error.Message);
        Assert.Contains("200", error.Message);
    }

    [Fact]
    public async Task Run_ReportsCloudFailure()
    {
        var cloud = new FakeCatalog().Add("100", "回家");
        cloud.RunFailure = new MiHomeException("网络异常");

        var result = await new MijiaSceneService(cloud).RunAsync("回家");

        Assert.False(result.Success);
        Assert.Equal(ChannelKind.CloudHttp, result.Channel);
        Assert.Equal("网络异常", result.Message);
    }

    [Fact]
    public async Task Run_SuggestsLocalIdsWhenCloudCatalogUnavailable()
    {
        var cloud = new FakeCatalog { ListFailure = new MiHomeException("未登录") };
        var groups = new FakeGroups { Ids = { "999" } };

        var result = await new MijiaSceneService(cloud, groups).RunAsync("回家");

        Assert.False(result.Success);
        Assert.Contains("无法读取场景目录", result.Message);
        Assert.Contains("999", result.Message);
    }

    [Fact]
    public async Task RunLocal_WithoutEndpoint_IsExplicitFailure()
    {
        var result = await new MijiaSceneService(new FakeCatalog()).RunLocalAsync("100");

        Assert.False(result.Success);
        Assert.Contains("未配置中枢网关本地通道", result.Message);
        Assert.Null(result.Channel);
    }

    [Fact]
    public async Task Run_SurvivesGatewayFailureWhileLookingUpScenes()
    {
        var cloud = new FakeCatalog().Add("100", "回家");
        var groups = new FakeGroups { ListFailure = new ChannelUnavailableException(ChannelKind.CentralMqtt, "网关离线") };
        var logs = new List<string>();

        var service = new MijiaSceneService(cloud, groups) { Log = logs.Add };
        var result = await service.RunAsync("回家");

        Assert.True(result.Success);
        Assert.Equal(ChannelKind.CloudHttp, result.Channel);
        Assert.Contains("中枢网关本地场景不可用", Assert.Single(logs));
    }

    private sealed class FakeCatalog : IMijiaSceneCatalog
    {
        private readonly List<MijiaScene> _scenes = new();

        public Exception? ListFailure { get; set; }

        public Exception? RunFailure { get; set; }

        public bool RunResult { get; set; } = true;

        public int ListCalls { get; private set; }

        public List<string> RunCalls { get; } = new();

        public FakeCatalog Add(string id, string? name)
        {
            _scenes.Add(new MijiaScene { Id = id, Name = name, HomeId = "home-1" });
            return this;
        }

        public async Task<IReadOnlyList<MijiaScene>> ListAsync(
            string? homeId = null,
            CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            ListCalls++;
            if (ListFailure is not null)
            {
                throw ListFailure;
            }

            return _scenes.ToList();
        }

        public async Task<bool> RunAsync(
            string sceneId,
            string? homeId = null,
            CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            RunCalls.Add(sceneId);
            if (RunFailure is not null)
            {
                throw RunFailure;
            }

            return RunResult;
        }
    }

    private sealed class FakeGroups : IMijiaActionGroupEndpoint
    {
        public List<string> Ids { get; } = new();

        public Exception? ListFailure { get; set; }

        public MipsReply Reply { get; set; } = new() { Code = 0 };

        public int ListCalls { get; private set; }

        public List<string> ExecCalls { get; } = new();

        public async Task<IReadOnlyList<string>> GetActionGroupsAsync(CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            ListCalls++;
            if (ListFailure is not null)
            {
                throw ListFailure;
            }

            return Ids.ToList();
        }

        public async Task<MipsReply> ExecActionGroupAsync(
            string actionGroupId,
            CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            ExecCalls.Add(actionGroupId);
            return Reply;
        }
    }
}
