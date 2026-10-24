using MiHome.Cloud;

namespace MiHome.Central;

/// <summary>
/// 中枢网关本地客户端身份。
/// </summary>
/// <remarks>
/// 客户端在局域网里用一个「虚拟 did」标识自己：MQTT 客户端标识、回复主题 <c>{虚拟did}/reply</c>、
/// 以及证书 CN 里的 <c>sha1(did)</c> 都用它。云端按 CN 校验，所以这个值必须跨进程稳定，
/// 否则重启后会与已签发的证书对不上。默认持久化在 <c>auth.json</c> 的扩展字段里。
/// </remarks>
public static class MipsIdentity
{
    /// <summary>凭据文件里保存虚拟 did 的键名。</summary>
    public const string VirtualDidKey = "mips_virtual_did";

    /// <summary>凭据文件里保存家庭 group id 的键名。</summary>
    public const string GroupIdKey = "mips_group_id";

    /// <summary>取（或首次生成）虚拟 did。生成范围为 1 到 <see cref="long.MaxValue"/>。</summary>
    public static string GetOrCreateVirtualDid(string? authFilePath = null, AuthStore? store = null)
    {
        store ??= new AuthStore(authFilePath);
        var auth = store.Load();

        if (auth?.GetExtra(VirtualDidKey) is { Length: > 0 } saved && ulong.TryParse(saved, out _))
        {
            return saved;
        }

        var did = Random.Shared.NextInt64(1, long.MaxValue).ToString(System.Globalization.CultureInfo.InvariantCulture);

        auth ??= new MiAuthData();
        auth.SetExtra(VirtualDidKey, did);
        store.Save(auth);

        return did;
    }

    /// <summary>保存家庭 group id，便于下次直接连网关。</summary>
    public static void SaveGroupId(string groupId, string? authFilePath = null, AuthStore? store = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(groupId);

        store ??= new AuthStore(authFilePath);
        var auth = store.Load() ?? new MiAuthData();
        auth.SetExtra(GroupIdKey, groupId);
        store.Save(auth);
    }

    /// <summary>读取上次使用的家庭 group id。</summary>
    public static string? GetGroupId(string? authFilePath = null, AuthStore? store = null)
        => (store ?? new AuthStore(authFilePath)).Load()?.GetExtra(GroupIdKey);
}
