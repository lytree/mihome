using System.Text.Json.Nodes;

namespace MiHome.Interconnect.SmartShare;

/// <summary>
/// 电脑管家侧的「环境体检」聚合。
/// <para>
/// 小米电脑管家没有 <c>checkEnv</c> 这条 RPC（273 条宿主方法里穷举确认），
/// 它是在自己的 WPF 体检页里拼的。这里在客户端按等价口径拼装：
/// 无线状态走 <c>hwRadio.getState</c>、账号走 <c>miAccount.getLoginStatus</c>、
/// 互联总开关走 <c>featureSettings.getGlobal</c>、修复走 <c>serviceChecker.repairService</c>。
/// </para>
/// </summary>
public static class SmartShareEnvironmentCheck
{
    /// <summary>体检结果：各分项均为真时 <see cref="AllReady"/> 为真。</summary>
    public sealed record Report(
        bool WifiEnabled,
        bool BluetoothEnabled,
        bool AccountLoggedIn,
        bool InterconnectEnabled,
        bool AllReady,
        string Detail)
    {
        /// <summary>一行摘要，给设置页直接显示。</summary>
        public string Summary => AllReady
            ? "环境就绪"
            : string.Join("；", new[]
            {
                WifiEnabled ? null : "Wi-Fi 未开启",
                BluetoothEnabled ? null : "蓝牙未开启",
                AccountLoggedIn ? null : "账号未登录",
                InterconnectEnabled ? null : "设备互联已关闭",
            }.Where(text => text is not null));
    }

    /// <summary>
    /// 逐项体检；单项失败（宿主不支持 / 管道异常）不影响其余分项，失败项按「未就绪」计。
    /// </summary>
    public static async Task<Report> InspectAsync(
        SmartShareGateway gateway,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gateway);

        var wifi = await TryBoolAsync(() => gateway.GetRadioStateAsync(HwRadioType.Wifi, cancellationToken)).ConfigureAwait(false);
        var bluetooth = await TryBoolAsync(() => gateway.GetRadioStateAsync(HwRadioType.Bluetooth, cancellationToken)).ConfigureAwait(false);
        var account = await TryNullableAsync(() => gateway.GetAccountLoginStatusAsync(cancellationToken)).ConfigureAwait(false);
        var interconnect = await TryBoolAsync(() => gateway.GetGlobalFeatureEnabledAsync(cancellationToken)).ConfigureAwait(false);

        var report = new Report(
            wifi ?? false,
            bluetooth ?? false,
            account ?? false,
            interconnect ?? false,
            (wifi ?? false) && (bluetooth ?? false) && (account ?? false) && (interconnect ?? false),
            string.Empty);

        return report with { Detail = report.Summary };
    }

    /// <summary>触发宿主的服务修复（<c>serviceChecker.repairService</c>）。</summary>
    public static Task<bool> RepairAsync(SmartShareGateway gateway, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        return gateway.RepairServiceAsync(cancellationToken);
    }

    private static async Task<bool?> TryBoolAsync(Func<Task<bool>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException or OperationCanceledException)
        {
            return null;
        }
    }

    private static async Task<bool?> TryNullableAsync(Func<Task<bool?>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException or OperationCanceledException)
        {
            return null;
        }
    }
}

/// <summary>电脑管家侧补齐的几个小方法（扫码打开、服务修复）。</summary>
public sealed partial class SmartShareGateway
{
    /// <summary>
    /// 打开扫码添加（<c>shareSearch.open</c>，A 级调用点 <c>SmartShareService.cs:1259</c>）。
    /// 电脑管家侧是**宿主自己弹扫码窗**（依赖 <c>qrencode.dll</c>），没有 sessionId 与状态流，
    /// 因此客户端只能等宿主侧窗口完成后再刷新设备列表。
    /// </summary>
    public Task<bool> OpenShareSearchAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.ShareSearchOpen, null, cancellationToken);

    /// <summary>请求宿主修复互联服务（<c>serviceChecker.repairService</c>，B 级）。</summary>
    public Task<bool> RepairServiceAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.RepairService, null, cancellationToken);
}
