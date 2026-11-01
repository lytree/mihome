using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;
using MiHome.Interconnect.Transport;

namespace MiHome.Interconnect.Client;

/// <summary>客户端门面配置。</summary>
public sealed class InterconnectClientOptions
{
    /// <summary>命名管道名；默认按当前用户名推导。</summary>
    public string PipeName { get; init; } = InterconnectEndpoint.GetDefaultPipeName();

    /// <summary>作为客户端向原生宿主握手时使用的名字。</summary>
    public string ClientName { get; init; } = "miclaw-desktop-main";

    public string ClientVersion { get; init; } = "0.1.0";

    public bool AutoReconnect { get; init; } = true;

    /// <summary>不走真实管道时的自定义连接器（测试 / Mock 用）。</summary>
    public IRpcConnector? Connector { get; init; }
}

/// <summary>
/// 互联客户端门面（移植自 packages/interconnect/src/InterconnectService.ts 的方法实现）：
/// 一个类型化的 <see cref="JsonRpcClientLink"/>，负责参数拼装、结果解析与本地校验。
/// </summary>
public sealed class InterconnectClient : IAsyncDisposable
{
    /// <summary>文件名里的非法字符集合（上游 ete 正则 / tte 列表）。</summary>
    public const string UnsupportedFileNameCharacters = "\" * / : < > ? \\ |";

    public const string FileTransferDeviceBusy = "FILE_TRANSFER_DEVICE_BUSY";

    private static readonly char[] InvalidFileNameChars = ['"', '*', '/', ':', '<', '>', '?', '\\', '|'];

    private readonly IInterconnectChannel _channel;
    private readonly Hosting.TransferProgressNormalizer _progress;

    public InterconnectClient(InterconnectClientOptions? options = null, Hosting.TransferProgressNormalizer? progress = null)
        : this(CreateChannel(options ?? new InterconnectClientOptions()), progress)
    {
    }

    /// <summary>用任意通道构造（真实原生宿主方向由 <see cref="Hosting.NativeInterconnectHost"/> 提供）。</summary>
    public InterconnectClient(IInterconnectChannel channel, Hosting.TransferProgressNormalizer? progress = null)
    {
        _channel = channel;
        _progress = progress ?? new Hosting.TransferProgressNormalizer();
        _channel.Notification += DispatchNotificationAsync;
    }

    private static IInterconnectChannel CreateChannel(InterconnectClientOptions options)
        => new JsonRpcClientChannel(new JsonRpcClientLink(
            new JsonRpcClientOptions
            {
                ClientName = options.ClientName,
                ClientVersion = options.ClientVersion,
                AutoReconnect = options.AutoReconnect,
            },
            options.Connector ?? new NamedPipeConnector(options.PipeName)));

    public bool IsConnected => _channel.IsConnected;

    /// <summary>连接状态变化（true=已握手可用）。</summary>
    public event Action<bool>? ConnectionChanged
    {
        add => _channel.ConnectionChanged += value;
        remove => _channel.ConnectionChanged -= value;
    }

    /// <summary>原生宿主推送的所有事件（topic + payload）。</summary>
    public event Action<string, JsonNode?>? EventReceived;

    public Task ConnectAsync(CancellationToken cancellationToken = default) => _channel.ConnectAsync(cancellationToken);

    // ---- 平台 / 账号 ----

    public async Task<PlatformStatus?> GetPlatformStatusAsync(CancellationToken cancellationToken = default)
        => Parse<PlatformStatus>(await RawAsync(InterconnectMethods.GetPlatformStatus, null, cancellationToken).ConfigureAwait(false));

    public async Task<AccountStatus?> GetAccountStatusAsync(CancellationToken cancellationToken = default)
        => Parse<AccountStatus>(await RawAsync(InterconnectMethods.GetAccountStatus, null, cancellationToken).ConfigureAwait(false));

    public Task<JsonNode?> SyncAccountAsync(JsonNode? payload = null, CancellationToken cancellationToken = default)
        => RawAsync(InterconnectMethods.SyncAccount, payload ?? new JsonObject(), cancellationToken);

    public async Task<OperationResult?> LoginAsync(CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(InterconnectMethods.Login, null, cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> LogoutAsync(CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(InterconnectMethods.Logout, null, cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> AcceptPrivacyConsentAsync(JsonObject? payload = null, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(InterconnectMethods.AcceptPrivacyConsent, payload ?? new JsonObject(), cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> WithdrawPrivacyConsentAsync(JsonObject? payload = null, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(InterconnectMethods.WithdrawPrivacyConsent, payload ?? new JsonObject(), cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> PingAsync(CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(InterconnectMethods.Ping, null, cancellationToken).ConfigureAwait(false));

    public Task<JsonNode?> HelloAsync(CancellationToken cancellationToken = default)
        => RawAsync(InterconnectMethods.Hello, null, cancellationToken);

    // ---- 设备 ----

    public async Task<IReadOnlyList<InterconnectDevice>> ListDevicesAsync(CancellationToken cancellationToken = default)
    {
        var result = await RawAsync(InterconnectMethods.ListDevices, null, cancellationToken).ConfigureAwait(false);
        var devices = result?["devices"];
        if (devices is null)
        {
            return [];
        }

        return devices.Deserialize<List<InterconnectDevice>>(InterconnectJson.Options) ?? [];
    }

    public async Task<OperationResult?> SwitchDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(
            InterconnectMethods.SwitchDevice,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> RemoveDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(
            InterconnectMethods.RemoveDevice,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken).ConfigureAwait(false));

    public async Task<AddDeviceQrSession?> RequestAddDeviceQrAsync(JsonObject? payload = null, CancellationToken cancellationToken = default)
        => Parse<AddDeviceQrSession>(await RawAsync(
            InterconnectMethods.RequestAddDeviceQr,
            payload ?? new JsonObject(),
            cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> CancelAddDeviceQrAsync(string sessionId, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(
            InterconnectMethods.CancelAddDeviceQr,
            new JsonObject { ["sessionId"] = sessionId },
            cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> RingDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(
            InterconnectMethods.RingDevice,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> StopRingAsync(string deviceId, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(
            InterconnectMethods.StopRing,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// 刷新文件传输设备发现。原生 1.2.0.34 **没有实现**这个方法（返回 -32601），
    /// 兼容入口见 <see cref="TryRefreshFileTransferDiscoveryAsync"/>。
    /// </summary>
    public async Task<OperationResult?> RefreshFileTransferDiscoveryAsync(CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(InterconnectMethods.RefreshFileTransferDiscovery, null, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// 刷新设备发现；宿主未实现该方法（-32601）时返回 null 而不是抛异常，
    /// 让调用方能提示"原生宿主不支持"并继续工作。
    /// </summary>
    public async Task<OperationResult?> TryRefreshFileTransferDiscoveryAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await RefreshFileTransferDiscoveryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.MethodNotFound)
        {
            return null;
        }
    }

    // ---- 文件互传 ----

    public async Task<OperationResult?> OpenFileTransferAsync(JsonObject? payload = null, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(InterconnectMethods.OpenFileTransfer, payload ?? new JsonObject(), cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// 发送文件：先做空列表与文件名非法字符校验，再检查设备是否有阻塞性传输
    /// （有则返回 <see cref="FileTransferDeviceBusy"/> 而非抛异常）。
    /// 文件内容不由 RPC 传输——原生宿主自己从磁盘读（实测日志 "Added file: ..."）。
    /// </summary>
    public async Task<OperationResult?> SendFileTransferAsync(
        string deviceId,
        IReadOnlyList<string> filePaths,
        CancellationToken cancellationToken = default)
    {
        if (filePaths.Count == 0)
        {
            throw new InterconnectException(
                InterconnectErrors.InvalidParams, "sendFileTransfer requires non-empty filePaths", new JsonObject { ["reason"] = "empty_paths" });
        }

        foreach (var path in filePaths)
        {
            var fileName = Path.GetFileName(path);
            if (fileName.IndexOfAny(InvalidFileNameChars) >= 0)
            {
                throw new InterconnectException(
                    InterconnectErrors.InvalidParams,
                    "sendFileTransfer file name contains unsupported characters",
                    new JsonObject
                    {
                        ["reason"] = "unsupported_filename",
                        ["path"] = path,
                        ["fileName"] = fileName,
                        ["unsupportedCharacters"] = UnsupportedFileNameCharacters,
                    });
            }
        }

        // 原生按十六进制解析 deviceId（"10001" → 0x10001，事件里回写 "00010001"）；
        // 不规范化会导致进度事件设备号对不上、发送准备的总大小补不进去。
        var targetDeviceId = DeviceIdCodec.Normalize(deviceId);
        if (targetDeviceId is null)
        {
            throw new InterconnectException(
                InterconnectErrors.InvalidParams, "sendFileTransfer requires deviceId", new JsonObject { ["reason"] = "missing_device_id" });
        }

        var status = await GetFileTransferStatusAsync(cancellationToken).ConfigureAwait(false);
        if (status is not null && status.IsBusyFor(targetDeviceId))
        {
            return new OperationResult { Accepted = false, Reason = FileTransferDeviceBusy };
        }

        var generation = _progress.BeginSend(targetDeviceId);
        var totalSize = SumFileSize(filePaths);
        _progress.RecordSendPreparation(generation, totalSize);

        var result = Parse<OperationResult>(await RawAsync(
            InterconnectMethods.SendFileTransfer,
            FileTransferCodec.BuildSendPayload(targetDeviceId, filePaths),
            cancellationToken).ConfigureAwait(false));

        if (result is { Accepted: true })
        {
            _progress.RecordSendAccepted(generation, targetDeviceId, result.OperationId);
        }

        return result;
    }

    public async Task<OperationResult?> SendFileListConfirmedAsync(JsonNode? payload, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(InterconnectMethods.SendFileListConfirmed, payload ?? new JsonObject(), cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> CancelFileTransferAsync(JsonObject? payload = null, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(InterconnectMethods.CancelFileTransfer, payload ?? new JsonObject(), cancellationToken).ConfigureAwait(false));

    /// <summary>解码 <c>getFileTransferStatus</c>：真实形状 <c>{count,transfers}</c>，兼容旧 <c>{running,status,progress}</c>。</summary>
    public async Task<FileTransferStatus?> GetFileTransferStatusAsync(CancellationToken cancellationToken = default)
        => FileTransferCodec.DecodeStatus(await RawAsync(InterconnectMethods.GetFileTransferStatus, null, cancellationToken).ConfigureAwait(false));

    /// <summary>原始透传版本（调用方自己拼 <c>accept</c> 字段，原生只认这个名字）。</summary>
    public async Task<OperationResult?> RespondToTransferAsync(JsonObject payload, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(InterconnectMethods.RespondToTransfer, payload, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// 接受/拒绝到达的文件传输。原生实测要求 <c>{operationId, accept}</c>；
    /// 传 <c>accepted</c> 会被拒（"Missing required params: operationId or accept"）。
    /// </summary>
    public Task<OperationResult?> RespondToTransferAsync(string operationId, bool accept, string? deviceId = null, CancellationToken cancellationToken = default)
        => RespondToTransferAsync(FileTransferCodec.BuildRespondPayload(operationId, accept, deviceId), cancellationToken);

    /// <summary>热点确认回执：内部把规范 operationId 翻译回原生 id，返回时再翻译回规范 id。</summary>
    public async Task<OperationResult?> RespondToHotspotConfirmAsync(JsonObject payload, CancellationToken cancellationToken = default)
    {
        var operationId = payload["operationId"]?.ToString();
        var nativeId = _progress.ToNativeHotspotId(operationId);
        JsonNode? outgoing = payload;
        if (nativeId is not null && nativeId != operationId)
        {
            var rewritten = new JsonObject();
            foreach (var (key, value) in payload)
            {
                rewritten[key] = value?.DeepClone();
            }

            rewritten["operationId"] = nativeId;
            outgoing = rewritten;
        }

        var result = Parse<OperationResult>(
            await RawAsync(InterconnectMethods.RespondToHotspotConfirm, outgoing, cancellationToken).ConfigureAwait(false));

        return nativeId is null || nativeId == operationId || result is null
            ? result
            : result with { OperationId = operationId };
    }

    public async Task<OperationResult?> CancelReceiveTransferAsync(JsonObject payload, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(InterconnectMethods.CancelReceiveTransfer, payload, cancellationToken).ConfigureAwait(false));

    // ---- 共享桌面（屏幕协同） ----

    public async Task<OperationResult?> OpenSharedDesktopAsync(string deviceId, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(
            InterconnectMethods.OpenSharedDesktop,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> ActivateSharedDesktopAsync(CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(InterconnectMethods.ActivateSharedDesktop, null, cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> DisconnectSharedDesktopAsync(string? reason = null, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(
            InterconnectMethods.DisconnectSharedDesktop,
            reason is null ? null : new JsonObject { ["reason"] = reason },
            cancellationToken).ConfigureAwait(false));

    public async Task<SharedDesktopStatus?> GetSharedDesktopStatusAsync(CancellationToken cancellationToken = default)
        => Parse<SharedDesktopStatus>(await RawAsync(InterconnectMethods.GetSharedDesktopStatus, null, cancellationToken).ConfigureAwait(false));

    public async Task<SharedDesktopFocus?> GetSharedDesktopFocusAsync(CancellationToken cancellationToken = default)
        => Parse<SharedDesktopFocus>(await RawAsync(InterconnectMethods.GetSharedDesktopFocus, null, cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> SendNavigationCommandAsync(string command, bool down, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(
            InterconnectMethods.SendNavigationCommand,
            new JsonObject { ["command"] = command, ["down"] = down },
            cancellationToken).ConfigureAwait(false));

    public async Task<SidebarPositionResult?> UpdateScreenExtensionSidebarPositionAsync(JsonObject payload, CancellationToken cancellationToken = default)
        => Parse<SidebarPositionResult>(await RawAsync(
            InterconnectMethods.UpdateScreenExtensionSidebarPosition,
            payload,
            cancellationToken).ConfigureAwait(false));

    public async Task<JsonNode?> GetRemoteScreenAccessStatusAsync(CancellationToken cancellationToken = default)
        => await RawAsync(InterconnectMethods.GetRemoteScreenAccessStatus, null, cancellationToken).ConfigureAwait(false);

    // ---- 最近应用（接续） ----

    public async Task<IReadOnlyList<RecentApp>> GetRecentAppsAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        var result = await RawAsync(
            InterconnectMethods.GetRecentApps,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken).ConfigureAwait(false);

        return result?["apps"]?.Deserialize<List<RecentApp>>(InterconnectJson.Options) ?? [];
    }

    public async Task<bool> CheckAppIsValidAsync(string deviceId, string appId, CancellationToken cancellationToken = default)
    {
        var result = await RawAsync(
            InterconnectMethods.CheckAppIsValid,
            new JsonObject { ["deviceId"] = deviceId, ["appId"] = appId },
            cancellationToken).ConfigureAwait(false);

        var valid = result?["valid"];
        if (valid is null)
        {
            throw new InterconnectException(
                InterconnectErrors.NativeOperationFailed, "interconnect.checkAppIsValid returned invalid result");
        }

        return valid.GetValue<bool>();
    }

    public async Task<OperationResult?> OpenRecentAppAsync(string deviceId, string appId, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(
            InterconnectMethods.OpenRecentApp,
            new JsonObject { ["deviceId"] = deviceId, ["appId"] = appId },
            cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> DisconnectRecentAppAsync(string deviceId, string appId, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(
            InterconnectMethods.DisconnectRecentApp,
            new JsonObject { ["deviceId"] = deviceId, ["appId"] = appId },
            cancellationToken).ConfigureAwait(false));

    // ---- 设置 / 网络 / 热点 ----

    public async Task<FeatureSettings?> GetFeatureSettingsAsync(CancellationToken cancellationToken = default)
    {
        var result = await RawAsync(InterconnectMethods.GetFeatureSettings, null, cancellationToken).ConfigureAwait(false);
        return result?["settings"]?.Deserialize<FeatureSettings>(InterconnectJson.Options);
    }

    public async Task<OperationResult?> SetFeatureSettingAsync(string key, JsonNode? value, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(
            InterconnectMethods.SetFeatureSetting,
            new JsonObject { ["key"] = key, ["value"] = value?.DeepClone() },
            cancellationToken).ConfigureAwait(false));

    public async Task<NetworkStatus?> GetNetworkStatusAsync(CancellationToken cancellationToken = default)
        => Parse<NetworkStatus>(await RawAsync(InterconnectMethods.GetNetworkStatus, null, cancellationToken).ConfigureAwait(false));

    public async Task<PrivateNetworkStatus?> GetPrivateNetworkStatusAsync(CancellationToken cancellationToken = default)
        => Parse<PrivateNetworkStatus>(await RawAsync(InterconnectMethods.GetPrivateNetworkStatus, null, cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> RequestHotspotAsync(string deviceId, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(
            InterconnectMethods.RequestHotspot,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> DisconnectHotspotAsync(CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(InterconnectMethods.DisconnectHotspot, null, cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> EnableHotspotAutoConnectAsync(string deviceId, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(
            InterconnectMethods.EnableHotspotAutoConnect,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken).ConfigureAwait(false));

    public async Task<HotspotEligibility?> GetHotspotAutoConnectEligibilityAsync(CancellationToken cancellationToken = default)
        => Parse<HotspotEligibility>(await RawAsync(InterconnectMethods.GetHotspotAutoConnectEligibility, null, cancellationToken).ConfigureAwait(false));

    // ---- 环境 / 权限 / 其它 ----

    public async Task<EnvironmentCheckResult?> CheckEnvAsync(bool autoFix = false, CancellationToken cancellationToken = default)
        => Parse<EnvironmentCheckResult>(await RawAsync(
            InterconnectMethods.CheckEnv,
            new JsonObject { ["autoFix"] = autoFix },
            cancellationToken).ConfigureAwait(false));

    public async Task<LocationPermissionResult?> RequestLocationPermissionAsync(JsonObject? payload = null, CancellationToken cancellationToken = default)
        => Parse<LocationPermissionResult>(await RawAsync(
            InterconnectMethods.RequestLocationPermission,
            payload ?? new JsonObject(),
            cancellationToken).ConfigureAwait(false));

    public async Task<LocationAuthorizationStatus?> GetLocationAuthorizationStatusAsync(CancellationToken cancellationToken = default)
        => Parse<LocationAuthorizationStatus>(await RawAsync(InterconnectMethods.GetLocationAuthorizationStatus, null, cancellationToken).ConfigureAwait(false));

    public async Task<OperationResult?> OpenNativePanelAsync(JsonObject? payload = null, CancellationToken cancellationToken = default)
        => Parse<OperationResult>(await RawAsync(InterconnectMethods.OpenNativePanel, payload ?? new JsonObject(), cancellationToken).ConfigureAwait(false));

    public async Task<JsonNode?> CheckUpdateAsync(CancellationToken cancellationToken = default)
        => await RawAsync(InterconnectMethods.CheckUpdate, null, cancellationToken).ConfigureAwait(false);

    public async Task<JsonNode?> SubmitFeedbackAsync(JsonObject payload, CancellationToken cancellationToken = default)
        => await RawAsync(InterconnectMethods.SubmitFeedback, payload, cancellationToken).ConfigureAwait(false);

    /// <summary>任意方法的原始调用（未建模的方法走这里）。</summary>
    public Task<JsonNode?> RawAsync(string method, JsonNode? parameters = null, CancellationToken cancellationToken = default)
        => _channel.CallAsync(method, parameters, cancellationToken);

    /// <summary>把原生进度事件补齐成 UI 视图；非进度事件原样返回。</summary>
    public TransferProgress NormalizeTransferProgress(TransferProgress raw) => _progress.Normalize(raw);

    private Task DispatchNotificationAsync(string topic, JsonNode? payload)
    {
        EventReceived?.Invoke(topic, payload);
        return Task.CompletedTask;
    }

    private static T? Parse<T>(JsonNode? node)
        => node is null ? default : node.Deserialize<T>(InterconnectJson.Options);

    /// <summary>
    /// 发送前统计总体积（对齐上游 <c>Bpr</c>）：**所有**路径都必须是普通文件，
    /// 任一不是（不存在 / 目录 / 无权限）或总和 ≤ 0 都返回 null——原生此时拿不到总大小，
    /// 进度事件里的 totalSize 只能靠发送前统计兜底，算不出来就不要瞎补。
    /// </summary>
    private static long? SumFileSize(IReadOnlyList<string> filePaths)
    {
        long total = 0;
        foreach (var path in filePaths)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists)
                {
                    return null;
                }

                total += info.Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return null;
            }
        }

        return total > 0 ? total : null;
    }

    public async ValueTask DisposeAsync()
    {
        _channel.Notification -= DispatchNotificationAsync;
        await _channel.DisposeAsync().ConfigureAwait(false);
    }
}
