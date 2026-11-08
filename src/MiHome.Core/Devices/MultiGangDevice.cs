using System.Text.RegularExpressions;
using MiHome.Spec;

namespace MiHome.Devices;

/// <summary>
/// 多键面板的虚拟子设备：米家云端把它派生成多个虚拟设备，
/// did 形如 <c>&lt;父did&gt;.s2</c> / <c>.s3</c> / <c>.s4</c>，后缀的 N 就是这一路在规格里对应的 siid。
/// </summary>
/// <remarks>
/// <para>这类设备的规格里有 <c>on-2</c>(siid 2)、<c>on-3</c>(siid 3)、<c>on-4</c>(siid 4) 多路开关。
/// 只取第一条 <c>on</c> 会让三路虚拟设备全在控制第一路，用户看到的就是「虚拟设备点不动 / 开错灯」。</para>
/// <para>另一条实测事实：云端对子 did 的请求不是快速报错，而是拖到约 6 秒才返回 -704083036，
/// 父 did + 对应 siid 只要几十毫秒。所以读写一律发父 did，不做子 did 试探。</para>
/// </remarks>
public static class MultiGangDevice
{
    /// <summary>虚拟子设备的 did 后缀：<c>&lt;父did&gt;.sN</c>。</summary>
    private static readonly Regex SuffixPattern = new(@"\.s(\d+)$", RegexOptions.CultureInvariant);

    /// <summary>从 did 后缀取出通道号（即该路属性的 siid）；父设备与普通设备返回 <c>null</c>。</summary>
    public static int? ChannelOf(string? did)
    {
        if (string.IsNullOrEmpty(did))
        {
            return null;
        }

        var match = SuffixPattern.Match(did);
        return match.Success && match.Index > 0 && int.TryParse(match.Groups[1].Value, out var gang)
            ? gang
            : null;
    }

    /// <summary>
    /// 父设备 did：<c>123456.s3</c> → <c>123456</c>；不带后缀（含 mac 形式的 <c>blt.3.1fv3…</c>）返回 <c>null</c>。
    /// </summary>
    public static string? ParentOf(string? did)
    {
        if (string.IsNullOrEmpty(did))
        {
            return null;
        }

        var match = SuffixPattern.Match(did);
        return match.Success && match.Index > 0 ? did[..match.Index] : null;
    }

    /// <summary>是否是多键面板派生出来的虚拟子设备。</summary>
    public static bool IsVirtual(string? did) => ChannelOf(did).HasValue;

    /// <summary>这条请求实际该发给谁：虚拟子设备一律发给父设备。</summary>
    public static string TargetOf(string did) => ParentOf(did) ?? did;

    /// <summary>规格里的开关候选（<c>on</c>、<c>on-2</c>、<c>on-3</c>…，按 siid 升序）。</summary>
    public static IReadOnlyList<MiotProperty> PowerCandidates(MiotSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        return spec.Properties
            .Where(IsPowerProperty)
            .OrderBy(p => p.Service.Iid)
            .ThenBy(p => p.Iid)
            .ToList();
    }

    /// <summary>这条属性是不是开关类（可写的布尔 <c>on</c> / <c>on-N</c>）。</summary>
    public static bool IsPowerProperty(MiotProperty property)
    {
        ArgumentNullException.ThrowIfNull(property);
        return property.Writable && property.Format == MiotFormat.Bool && IsPowerName(property.Name);
    }

    /// <summary>
    /// 按虚拟子设备的通道挑选开关属性：先按 siid 精确匹配，对不上时按顺序兜底（s2 → 第 1 路、s3 → 第 2 路…）。
    /// </summary>
    /// <param name="spec">设备规格。</param>
    /// <param name="channel">did 后缀解析出的通道号；父设备传 <c>null</c>。</param>
    public static MiotProperty? FindPowerProperty(MiotSpec spec, int? channel)
    {
        ArgumentNullException.ThrowIfNull(spec);

        var candidates = PowerCandidates(spec);
        if (candidates.Count == 0)
        {
            // 没有 on / on-N 命名的开关，退回第一个可写布尔属性（插座、老设备常见）
            return spec.Properties.FirstOrDefault(p => p.Writable && p.Format == MiotFormat.Bool);
        }

        if (channel is not { } gang)
        {
            return candidates[0];
        }

        var exact = candidates.FirstOrDefault(p => p.Service.Iid == gang);
        if (exact is not null)
        {
            return exact;
        }

        var index = gang - 2;
        return index >= 0 && index < candidates.Count ? candidates[index] : candidates[0];
    }

    private static bool IsPowerName(string name)
    {
        if (string.Equals(name, "on", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // 规格里可能写成 on_2，两种写法都认
        return name.Replace('_', '-').StartsWith("on-", StringComparison.OrdinalIgnoreCase);
    }
}
