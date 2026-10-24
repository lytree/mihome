using MiHome.Channels;

namespace MiHome.Scenes;

/// <summary>
/// 场景服务：把「云端场景目录」和「中枢网关本地动作组」合成一个入口。
/// </summary>
/// <remarks>
/// <para>
/// 米家手动场景在云端是 <c>AppSceneService</c> 的 scene，在中枢网关本地是 action group，
/// 两者用同一个 id 关联。因此本地优先执行时，只需要判断这个 id 是否在网关的动作组列表里，
/// 不必理解场景内容。
/// </para>
/// <para>
/// 本地执行失败（网关离线、证书过期、场景只存在于云端）时会自动回退到云端，
/// 回退原因写进 <see cref="Log"/>；两条路都失败时返回 <see cref="SceneRunResult.Success"/> 为
/// <c>false</c> 的结果，而不是抛异常，便于批量执行时继续处理后续场景。
/// </para>
/// </remarks>
public sealed class MijiaSceneService
{
    private readonly IMijiaSceneCatalog _cloud;
    private readonly IMijiaActionGroupEndpoint? _local;

    /// <summary>构造场景服务。</summary>
    /// <param name="cloud">云端场景目录。</param>
    /// <param name="local">中枢网关本地执行端；为 <c>null</c> 时只走云端。</param>
    public MijiaSceneService(IMijiaSceneCatalog cloud, IMijiaActionGroupEndpoint? local = null)
    {
        _cloud = cloud ?? throw new ArgumentNullException(nameof(cloud));
        _local = local;
    }

    /// <summary>诊断日志（回退、跳过等）。</summary>
    public Action<string>? Log { get; set; }

    /// <summary>是否配置了本地执行端。</summary>
    public bool HasLocal => _local is not null;

    /// <summary>
    /// 列出场景，并标注哪些能在本地执行。云端不可用但本地有动作组时，只返回本地的那部分。
    /// </summary>
    public async Task<IReadOnlyList<MijiaScene>> ListAsync(
        string? homeId = null,
        CancellationToken cancellationToken = default)
    {
        var localIds = await GetLocalIdsAsync(cancellationToken).ConfigureAwait(false);

        List<MijiaScene>? cloudScenes = null;
        try
        {
            cloudScenes = (await _cloud.ListAsync(homeId, cancellationToken).ConfigureAwait(false)).ToList();
        }
        catch (MiHomeException ex) when (localIds.Count > 0)
        {
            Log?.Invoke($"云端场景列表不可用（{ex.Message}），只列出本地场景");
        }

        if (cloudScenes is null)
        {
            return localIds
                .OrderBy(id => id, StringComparer.Ordinal)
                .Select(id => new MijiaScene { Id = id, Local = true, HomeId = homeId })
                .ToList();
        }

        var merged = new List<MijiaScene>(cloudScenes.Count + localIds.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var scene in cloudScenes)
        {
            if (!seen.Add(scene.Id))
            {
                continue;
            }

            merged.Add(scene with { Local = localIds.Contains(scene.Id) });
        }

        foreach (var id in localIds.OrderBy(id => id, StringComparer.Ordinal))
        {
            if (seen.Add(id))
            {
                // 本地有、云端目录里没有（共享家庭或被删的场景）：仍然可执行，只是没有名字
                merged.Add(new MijiaScene { Id = id, Local = true, HomeId = homeId });
            }
        }

        return merged;
    }

    /// <summary>
    /// 执行场景。<paramref name="scene"/> 可以是场景 id，也可以是场景名称（忽略空白与大小写）。
    /// </summary>
    /// <param name="scene">场景 id 或名称。</param>
    /// <param name="homeId">家庭 id；为 <c>null</c> 时用场景自带的，或云端默认家庭。</param>
    /// <param name="preferLocal">是否优先走中枢网关本地。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task<SceneRunResult> RunAsync(
        string scene,
        string? homeId = null,
        bool preferLocal = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scene);

        var key = scene.Trim();
        var localIds = preferLocal
            ? await GetLocalIdsAsync(cancellationToken).ConfigureAwait(false)
            : new HashSet<string>(StringComparer.Ordinal);

        // 直接用 id 且本地有 → 不必打扰云端
        if (localIds.Contains(key))
        {
            var direct = await RunLocalAsync(key, null, cancellationToken).ConfigureAwait(false);
            if (direct.Success)
            {
                return direct;
            }

            Log?.Invoke($"本地执行失败（{direct.Message}），改用云端");
        }

        IReadOnlyList<MijiaScene> scenes;
        try
        {
            scenes = await _cloud.ListAsync(homeId, cancellationToken).ConfigureAwait(false);
        }
        catch (MiHomeException ex)
        {
            return new SceneRunResult
            {
                SceneId = key,
                Success = false,
                Message = localIds.Count == 0
                    ? $"无法读取场景目录：{ex.Message}"
                    : $"无法读取场景目录：{ex.Message}"
                      + $"（本地可直接执行的场景 id：{string.Join(", ", localIds.OrderBy(id => id, StringComparer.Ordinal))}）",
            };
        }

        var target = Match(scenes, key);
        if (target is null)
        {
            return new SceneRunResult
            {
                SceneId = key,
                Success = false,
                Message = $"未找到场景「{scene}」",
            };
        }

        if (preferLocal && (target.Local || localIds.Contains(target.Id)) && _local is not null)
        {
            var local = await RunLocalAsync(target.Id, target.Name, cancellationToken).ConfigureAwait(false);
            if (local.Success)
            {
                return local;
            }

            Log?.Invoke($"本地执行失败（{local.Message}），改用云端");
        }

        return await RunCloudAsync(target, homeId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>直接按动作组 id 在本地执行，不做任何回退。</summary>
    public async Task<SceneRunResult> RunLocalAsync(
        string actionGroupId,
        string? name = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionGroupId);

        if (_local is null)
        {
            return new SceneRunResult
            {
                SceneId = actionGroupId,
                SceneName = name,
                Success = false,
                Message = "未配置中枢网关本地通道",
            };
        }

        try
        {
            var reply = await _local.ExecActionGroupAsync(actionGroupId, cancellationToken).ConfigureAwait(false);
            return new SceneRunResult
            {
                SceneId = actionGroupId,
                SceneName = name,
                Success = reply.IsSuccess,
                Channel = ChannelKind.CentralMqtt,
                Message = reply.Message,
            };
        }
        catch (Exception ex) when (ex is MiHomeException or IOException)
        {
            return new SceneRunResult
            {
                SceneId = actionGroupId,
                SceneName = name,
                Success = false,
                Channel = ChannelKind.CentralMqtt,
                Message = ex.Message,
            };
        }
    }

    /// <summary>取本地可执行的场景 id（网关不可用时返回空集合）。</summary>
    public async Task<IReadOnlyList<string>> GetLocalActionGroupsAsync(CancellationToken cancellationToken = default)
        => (await GetLocalIdsAsync(cancellationToken).ConfigureAwait(false))
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();

    private async Task<SceneRunResult> RunCloudAsync(
        MijiaScene scene,
        string? homeId,
        CancellationToken cancellationToken)
    {
        try
        {
            var ok = await _cloud
                .RunAsync(scene.Id, scene.HomeId ?? homeId, cancellationToken)
                .ConfigureAwait(false);

            return new SceneRunResult
            {
                SceneId = scene.Id,
                SceneName = scene.Name,
                Success = ok,
                Channel = ChannelKind.CloudHttp,
                Message = ok ? null : "云端未确认执行成功",
            };
        }
        catch (MiHomeException ex)
        {
            return new SceneRunResult
            {
                SceneId = scene.Id,
                SceneName = scene.Name,
                Success = false,
                Channel = ChannelKind.CloudHttp,
                Message = ex.Message,
            };
        }
    }

    private async Task<HashSet<string>> GetLocalIdsAsync(CancellationToken cancellationToken)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (_local is null)
        {
            return ids;
        }

        try
        {
            foreach (var id in await _local.GetActionGroupsAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    ids.Add(id);
                }
            }
        }
        catch (Exception ex) when (ex is MiHomeException or IOException or System.Net.Sockets.SocketException)
        {
            Log?.Invoke($"中枢网关本地场景不可用：{ex.Message}");
        }

        return ids;
    }

    private static MijiaScene? Match(IReadOnlyList<MijiaScene> scenes, string key)
    {
        var byId = scenes.FirstOrDefault(scene => string.Equals(scene.Id, key, StringComparison.Ordinal));
        if (byId is not null)
        {
            return byId;
        }

        var normalized = Normalize(key);
        var byName = scenes
            .Where(scene => scene.Name is not null && Normalize(scene.Name) == normalized)
            .ToList();

        return byName.Count switch
        {
            0 => null,
            1 => byName[0],
            _ => throw new MultipleDevicesFoundException(
                $"有 {byName.Count} 个场景都叫「{key}」，请改用场景 id：{string.Join(", ", byName.Select(s => s.Id))}"),
        };
    }

    private static string Normalize(string text)
        => new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToLowerInvariant();
}
