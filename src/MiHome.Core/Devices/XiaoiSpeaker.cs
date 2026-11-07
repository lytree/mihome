using MiHome.Cloud.Models;
using MiHome.Spec;

namespace MiHome.Devices;

/// <summary>
/// 小爱音箱：识别设备、定位规格里的语音动作、按动作入参拼装调用参数。
/// </summary>
/// <remarks>
/// <para>小爱音箱的语音能力挂在 <c>intelligent-speaker</c> 服务上，动作短名为
/// <c>execute-text-directive</c>（文本指令）与 <c>play-text</c>（朗读文本）。</para>
/// <para>该服务的动作入参用「属性 iid」下标声明（例如 <c>"in": [1, 2]</c>），
/// 由 <see cref="MiotAction.In"/> 还原成属性短名后，这里再按短名填值，
/// 避免不同型号入参顺序不一致时传错。</para>
/// </remarks>
public static class XiaoiSpeaker
{
    /// <summary>执行自然语言指令的动作短名。</summary>
    public const string DirectiveAction = "execute-text-directive";

    /// <summary>朗读文本的动作短名。</summary>
    public const string PlayTextAction = "play-text";

    /// <summary>语音能力所在的服务短名。</summary>
    public const string ServiceName = "intelligent-speaker";

    private const string SilentParameter = "silent-execution";

    /// <summary>判断设备是不是小爱音箱：优先看型号，其次看规格类型里是否为 speaker 设备。</summary>
    public static bool IsSpeaker(DeviceInfo? info)
    {
        if (info is null)
        {
            return false;
        }

        if (info.Model?.Contains("wifispeaker", StringComparison.OrdinalIgnoreCase) == true)
        {
            return true;
        }

        return info.EffectiveSpecType?.Contains(":device:speaker:", StringComparison.OrdinalIgnoreCase) == true;
    }

    /// <summary>按短名查找语音动作（先定位 <c>intelligent-speaker</c> 服务，再回退到任意同名动作）。</summary>
    public static MiotAction? FindAction(MiotSpec? spec, string actionName)
    {
        if (spec is null)
        {
            return null;
        }

        return spec.GetService(ServiceName)?.GetAction(actionName) ?? spec.GetAction(actionName);
    }

    /// <summary>该规格是否支持发文本指令。</summary>
    public static bool SupportsDirective(MiotSpec? spec) => FindAction(spec, DirectiveAction) is not null;

    /// <summary>该规格是否支持朗读文本。</summary>
    public static bool SupportsPlayText(MiotSpec? spec) => FindAction(spec, PlayTextAction) is not null;

    /// <summary>拼装文本指令入参：<c>[文本, 是否静默]</c>。</summary>
    public static object?[] BuildDirectiveArguments(MiotAction action, string text, bool quiet)
        => BuildArguments(action, text, quiet);

    /// <summary>拼装朗读入参：<c>[文本]</c>。</summary>
    public static object?[] BuildPlayTextArguments(MiotAction action, string text)
        => BuildArguments(action, text, quiet: null);

    /// <summary>型号不支持某个语音动作时的说明（含这台设备实际可用的语音动作）。</summary>
    public static string MissingActionMessage(string deviceName, MiotSpec? spec, string actionName)
    {
        var alternatives = spec?.Actions
            .Where(a => a.Name is DirectiveAction or PlayTextAction)
            .Select(a => a.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? new List<string>();

        var hint = alternatives.Count > 0
            ? $"这台音箱只支持 {string.Join(" / ", alternatives)}"
            : "这台音箱的规格里没有语音控制动作，只能调音量、静音或做播放控制";

        return $"「{deviceName}」不支持 {actionName}：{hint}";
    }

    private static object?[] BuildArguments(MiotAction action, string text, bool? quiet)
    {
        // 入参名已知时按名字填，避免型号间顺序差异；静默位之后的多余参数一律按文本传
        if (action.In.Count > 0)
        {
            var args = new object?[action.In.Count];
            for (var i = 0; i < action.In.Count; i++)
            {
                args[i] = quiet is { } value
                          && string.Equals(action.In[i], SilentParameter, StringComparison.OrdinalIgnoreCase)
                    ? (value ? 1 : 0)
                    : text;
            }

            return args;
        }

        // 规格没声明入参时退回位置约定：先文本，再静默位
        return quiet is { } silent ? new object?[] { text, silent ? 1 : 0 } : new object?[] { text };
    }
}
