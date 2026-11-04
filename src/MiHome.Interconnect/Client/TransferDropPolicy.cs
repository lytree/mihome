namespace MiHome.Interconnect.Client;

/// <summary>拖拽/批量发送前的环境与目标设备快照。</summary>
public sealed record TransferDropContext
{
    public bool IsConnected { get; init; }

    public bool IsSending { get; init; }

    /// <summary>是否已经指定目标（界面选中或调用方显式传入 deviceId）。</summary>
    public bool HasTargetDevice { get; init; }

    /// <summary>目标是否真的存在于当前设备列表。</summary>
    public bool TargetExists { get; init; }

    public bool TargetOnline { get; init; }

    public bool SupportsFileTransfer { get; init; }

    public string? TargetName { get; init; }
}

/// <summary>拖拽被拒绝的环节；顺序即校验顺序。</summary>
public enum TransferDropBlock
{
    None,
    Disconnected,
    Sending,
    Empty,
    NoTargetDevice,
    TargetUnavailable,
    TargetOffline,
    CapabilityUnsupported,
    InvalidPaths,
}

/// <summary>一次拖拽/批量发送的判定结果。</summary>
public sealed record TransferDropPlan(
    TransferDropBlock Block,
    IReadOnlyList<string> Paths,
    IReadOnlyList<string> InvalidPaths,
    string Message)
{
    public bool Accepted => Block == TransferDropBlock.None;
}

/// <summary>
/// 拖拽/批量发送的统一判定策略。点击选择器与拖拽共用这条规则，界面只负责取路径与展示提示。
/// <para>
/// 校验顺序固定为：断连 → 正在发送 → 空列表 → 未选目标 → 目标不在设备列表 → 目标离线 →
/// 能力位不支持 → 路径逐项校验。
/// </para>
/// <para>
/// 混入非法项的策略：<b>整体拒绝</b>。只要有一项是文件夹 / 不存在 / 文件名非法，整批都不发送，
/// 并在提示里列出前 3 项原因。理由：部分发送会让用户无法判断到底哪些文件已经发出，
/// 而重试又可能重复发送；宁可让用户先修正拖入内容再一次性发送。
/// </para>
/// </summary>
public static class TransferDropPolicy
{
    public static TransferDropPlan Evaluate(
        IReadOnlyList<string>? paths,
        TransferDropContext context)
    {
        if (!context.IsConnected)
        {
            return Reject(TransferDropBlock.Disconnected, "原生宿主未连接或已断开，无法发送");
        }

        if (context.IsSending)
        {
            return Reject(TransferDropBlock.Sending, "上一批文件还在发送，请等当前任务结束");
        }

        if (paths is null || paths.Count == 0)
        {
            return Reject(TransferDropBlock.Empty, "没有可发送的文件");
        }

        if (!context.HasTargetDevice)
        {
            return Reject(TransferDropBlock.NoTargetDevice, "请先选择一台目标设备");
        }

        var targetName = string.IsNullOrWhiteSpace(context.TargetName) ? "目标设备" : $"「{context.TargetName}」";

        if (!context.TargetExists)
        {
            return Reject(TransferDropBlock.TargetUnavailable, $"{targetName}不可用（不在当前设备列表）");
        }

        if (!context.TargetOnline)
        {
            return Reject(TransferDropBlock.TargetOffline, $"{targetName}当前离线，无法发送");
        }

        if (!context.SupportsFileTransfer)
        {
            return Reject(TransferDropBlock.CapabilityUnsupported, $"{targetName}不支持小米互传");
        }

        var invalid = new List<(string Path, string Reason)>();
        foreach (var path in paths)
        {
            var problem = TransferPathRules.DescribeProblem(path);
            if (problem is not null)
            {
                invalid.Add((path, problem));
            }
        }

        if (invalid.Count > 0)
        {
            var details = string.Join("；", invalid.Take(3).Select(item =>
            {
                var name = Path.GetFileName(item.Path);
                var display = string.IsNullOrEmpty(name) ? item.Path : name;
                return $"{display}（{item.Reason}）";
            }));
            var suffix = invalid.Count > 3 ? $"；等共 {invalid.Count} 项" : string.Empty;
            return new TransferDropPlan(
                TransferDropBlock.InvalidPaths,
                [],
                invalid.Select(item => item.Path).ToArray(),
                $"有文件无法发送：{details}{suffix}。已整体拒绝，避免只发出一部分文件");
        }

        return new TransferDropPlan(TransferDropBlock.None, paths.ToArray(), [], "可以发送");
    }

    private static TransferDropPlan Reject(TransferDropBlock block, string message)
        => new(block, [], [], message);
}
