using MiHome.Central;
using MiHome.Channels;

namespace MiHome.Scenes;

/// <summary>米家手动场景（对应米家 App 里可以点一下执行的「场景」）。</summary>
public sealed record MijiaScene
{
    /// <summary>场景 id。</summary>
    public required string Id { get; init; }

    /// <summary>场景名称（只在云端目录里有；仅本地可执行时可能为空）。</summary>
    public string? Name { get; init; }

    /// <summary>所属家庭 id。</summary>
    public string? HomeId { get; init; }

    /// <summary>中枢网关本地是否保存了该场景，即断网也能执行。</summary>
    public bool Local { get; init; }

    /// <inheritdoc />
    public override string ToString() => $"{Name ?? "(未命名)"} [{Id}]{(Local ? " 本地" : "")}";
}

/// <summary>场景执行结果。</summary>
public sealed record SceneRunResult
{
    /// <summary>场景 id。</summary>
    public required string SceneId { get; init; }

    /// <summary>场景名称（能解析到时有值）。</summary>
    public string? SceneName { get; init; }

    /// <summary>是否执行成功。</summary>
    public bool Success { get; init; }

    /// <summary>实际使用的通道；<c>null</c> 表示没能发起执行。</summary>
    public ChannelKind? Channel { get; init; }

    /// <summary>失败原因或补充说明。</summary>
    public string? Message { get; init; }
}

/// <summary>云端场景目录：列出场景、按 id 执行。</summary>
public interface IMijiaSceneCatalog
{
    /// <summary>列出场景。<paramref name="homeId"/> 为 <c>null</c> 时汇总所有家庭。</summary>
    Task<IReadOnlyList<MijiaScene>> ListAsync(string? homeId = null, CancellationToken cancellationToken = default);

    /// <summary>在云端执行场景。</summary>
    Task<bool> RunAsync(string sceneId, string? homeId = null, CancellationToken cancellationToken = default);
}

/// <summary>本地场景执行端（中枢网关）。</summary>
public interface IMijiaActionGroupEndpoint
{
    /// <summary>取网关本地保存的场景 id 列表。</summary>
    Task<IReadOnlyList<string>> GetActionGroupsAsync(CancellationToken cancellationToken = default);

    /// <summary>在网关本地执行场景。</summary>
    Task<MipsReply> ExecActionGroupAsync(string actionGroupId, CancellationToken cancellationToken = default);
}

/// <summary>把 <see cref="Cloud.MijiaApiClient"/> 适配成场景目录。</summary>
public sealed class CloudSceneCatalog : IMijiaSceneCatalog
{
    private readonly Cloud.MijiaApiClient _api;

    public CloudSceneCatalog(Cloud.MijiaApiClient api)
        => _api = api ?? throw new ArgumentNullException(nameof(api));

    /// <inheritdoc />
    public async Task<IReadOnlyList<MijiaScene>> ListAsync(
        string? homeId = null,
        CancellationToken cancellationToken = default)
    {
        var scenes = await _api.GetScenesListAsync(homeId, cancellationToken).ConfigureAwait(false);
        return scenes
            .Where(scene => !string.IsNullOrEmpty(scene.SceneId))
            .Select(scene => new MijiaScene
            {
                Id = scene.SceneId!,
                Name = scene.Name,
                HomeId = scene.HomeId ?? homeId,
            })
            .ToList();
    }

    /// <inheritdoc />
    public async Task<bool> RunAsync(
        string sceneId,
        string? homeId = null,
        CancellationToken cancellationToken = default)
    {
        var target = homeId;
        if (string.IsNullOrEmpty(target))
        {
            // 云端执行必须带 home id；未指定时取第一个家庭
            var homes = await _api.GetHomesListAsync(cancellationToken).ConfigureAwait(false);
            target = homes.FirstOrDefault(home => !string.IsNullOrEmpty(home.Id))?.Id;
        }

        if (string.IsNullOrEmpty(target))
        {
            throw new MiHomeException("无法确定家庭 id，请用 --home-id 指定");
        }

        return await _api.RunSceneAsync(sceneId, target, cancellationToken).ConfigureAwait(false);
    }
}
