using System.Text.Json.Nodes;

namespace MiHome.Interconnect.SmartShare;

/// <summary>
/// <c>smartshare.earphone.*</c>（TWS / 双耳流转）与 <c>smartshare.telephoneCooperation.*</c> 补全。
/// 证据：
/// - <c>devices.getTwsSwitch</c>（WebView 读 <c>{on}</c>）、<c>telephoneCooperation.transfer/release</c>
///   的字段来自反编译客户端（A 级）；
/// - <c>enableTws/enableMiPods/disableMiPods/powerSameMode/connectAutoFlow</c> 的键名来自宿主字符串表
///   （B 级）；<c>getCurAnim</c> 返回 <c>{anim}</c>、<c>getSupport</c> 返回 <c>podType/pairedFlow/…</c>
///   同样是宿主字符串表字段。
/// </summary>
public sealed partial class SmartShareGateway
{
    // ---------------------------------------------------------------- 耳机

    /// <summary>TWS 双耳开关（B 级：<c>{enable}</c>）。</summary>
    public Task<bool> EnableEarphoneTwsAsync(bool enable, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.EarphoneEnableTws,
            new JsonObject { ["enable"] = enable },
            cancellationToken);

    /// <summary>TWS 是否开启（A 级：WebView 读 <c>{on}</c>）。</summary>
    public Task<bool> GetEarphoneTwsSwitchAsync(CancellationToken cancellationToken = default)
        => ReadToggleAsync(SmartShareMethods.EarphoneGetTwsSwitch, ["on"], cancellationToken);

    /// <summary>启用小米耳机（B 级：<c>{enable}</c>）。</summary>
    public Task<bool> EnableEarphoneMiPodsAsync(bool enable, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.EarphoneEnableMiPods,
            new JsonObject { ["enable"] = enable },
            cancellationToken);

    /// <summary>停用小米耳机（B 级：<c>{powerSameMode}</c>，宿主字符串表里有该布尔校验）。</summary>
    public Task<bool> DisableEarphoneMiPodsAsync(bool powerSameMode = false, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.EarphoneDisableMiPods,
            new JsonObject { ["powerSameMode"] = powerSameMode },
            cancellationToken);

    /// <summary>清空全部耳机记录（B 级，无参数）。</summary>
    public Task<bool> ClearAllEarphonePodsAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.EarphoneClearAllPods, null, cancellationToken);

    /// <summary>触发耳机自动流转连接（B 级：<c>{localId, enable}</c>）。</summary>
    public Task<bool> ConnectEarphoneAutoFlowAsync(
        int localId,
        bool enable = true,
        CancellationToken cancellationToken = default)
    {
        EnsurePositiveLocalId(localId);
        return InvokeOkAsync(
            SmartShareMethods.EarphoneConnectAutoFlow,
            new JsonObject { ["localId"] = localId, ["enable"] = enable },
            cancellationToken);
    }

    /// <summary>断开远端耳机音频（B 级：<c>{localId}</c>）。</summary>
    public Task<bool> DisconnectEarphoneRemoteAsync(int localId, CancellationToken cancellationToken = default)
    {
        EnsurePositiveLocalId(localId);
        return InvokeOkAsync(
            SmartShareMethods.EarphoneDisconnectRemote,
            new JsonObject { ["localId"] = localId },
            cancellationToken);
    }

    /// <summary>重连耳机（B 级：<c>{localId}</c>）。</summary>
    public Task<bool> ReconnectEarphoneAsync(int localId, CancellationToken cancellationToken = default)
    {
        EnsurePositiveLocalId(localId);
        return InvokeOkAsync(
            SmartShareMethods.EarphoneReconnect,
            new JsonObject { ["localId"] = localId },
            cancellationToken);
    }

    /// <summary>当前动画名（B 级：无参数，返回 <c>{anim}</c>）。</summary>
    public async Task<string?> GetEarphoneCurrentAnimationAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.EarphoneGetCurAnim, null, cancellationToken).ConfigureAwait(false);
        return ReadTextOrField(result, "anim");
    }

    /// <summary>TWS 开启提示是否展示（B 级：返回 <c>{on}</c>/<c>{show}</c>/<c>{tip}</c>）。</summary>
    public Task<bool> IsEarphoneTwsTipVisibleAsync(CancellationToken cancellationToken = default)
        => ReadToggleAsync(SmartShareMethods.EarphoneIsShowTip2TwsOn, ["on", "show", "tip"], cancellationToken);

    /// <summary>
    /// 耳机设备能力（B 级）。返回体字段取自宿主字符串表：
    /// <c>podType / pairedFlow / unpairedFlow / showBattery / enableAnti / enableTransparent / wearType</c>。
    /// </summary>
    public async Task<EarphoneDeviceSupport> GetEarphoneSupportAsync(
        int localId,
        CancellationToken cancellationToken = default)
    {
        EnsurePositiveLocalId(localId);
        var result = await _backend.InvokeAsync(
            SmartShareMethods.EarphoneGetSupport,
            new JsonObject { ["localId"] = localId },
            cancellationToken).ConfigureAwait(false);

        var payload = SmartShareJson.Unwrap(result) as JsonObject ?? new JsonObject();
        return new EarphoneDeviceSupport(
            SmartShareJson.ReadInt(payload, 0, "podType"),
            ReadBool(payload, "pairedFlow"),
            ReadBool(payload, "unpairedFlow"),
            ReadBool(payload, "showBattery"),
            ReadBool(payload, "enableAnti"),
            ReadBool(payload, "enableTransparent"),
            SmartShareJson.ReadInt(payload, 0, "wearType"));
    }

    // ---------------------------------------------------------------- 通话协作（续）

    /// <summary>手机来电在电脑上响铃（A 级：<c>{deviceId,address,deviceName}</c>）。</summary>
    public Task<bool> RingTelephoneAsync(
        string deviceId,
        string address,
        string deviceName,
        CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.TelephoneRing,
            CreateTelephoneDataParameters(deviceId, address, deviceName),
            cancellationToken);

    /// <summary>
    /// 通话转移到电脑（A 级：<c>{deviceId,address,deviceName,connectTimeMillis,connectDurationMillis}</c>）。
    /// 参数逐条对齐反编译 <c>TransferTelephoneAsync</c>。
    /// </summary>
    public Task<bool> TransferTelephoneAsync(
        string deviceId,
        string address,
        string deviceName,
        ulong connectTimeMillis = 0,
        uint connectDurationMillis = 0,
        CancellationToken cancellationToken = default)
    {
        var parameters = CreateTelephoneDataParameters(deviceId, address, deviceName);
        parameters["connectTimeMillis"] = connectTimeMillis;
        parameters["connectDurationMillis"] = connectDurationMillis;

        return InvokeOkAsync(SmartShareMethods.TelephoneTransfer, parameters, cancellationToken);
    }

    /// <summary>释放通话（A 级：<c>{deviceId,address,releaseType}</c>）。</summary>
    public Task<bool> ReleaseTelephoneAsync(
        string deviceId,
        string address,
        int releaseType,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.TelephoneRelease,
            new JsonObject
            {
                ["deviceId"] = deviceId,
                ["address"] = address ?? string.Empty,
                ["releaseType"] = releaseType,
            },
            cancellationToken);
    }

    // ---------------------------------------------------------------- 内部

    private static JsonObject CreateTelephoneDataParameters(string deviceId, string address, string deviceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return new JsonObject
        {
            ["deviceId"] = deviceId,
            ["address"] = address ?? string.Empty,
            ["deviceName"] = deviceName ?? string.Empty,
        };
    }

    private static bool ReadBool(JsonObject payload, string name)
        => SmartShareJson.TryReadBooleanNode(payload[name], out var value) && value;
}
