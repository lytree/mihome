using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Hosting;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;

namespace MiHome.Interconnect.Client;

/// <summary>发送文件前的本地校验失败（reason 值对齐互联的 <c>INVALID_PARAMS</c> 细分）。</summary>
public sealed class TransferRequestException : InterconnectException
{
    public TransferRequestException(string reason, string message)
        : base(InterconnectErrors.InvalidParams, message, new JsonObject { ["reason"] = reason })
    {
        Reason = reason;
    }

    public string Reason { get; }
}

/// <summary>
/// 互联客户端：把 <see cref="IInterconnectCaller"/> 的 JSON-RPC 调用包装成强类型操作，
/// 并把原生事件解码成互联模型。
/// <para>
/// 协议语义见 <c>docs/hyperconnect/03-interconnect-rpc.md</c>、<c>09-file-transfer.md</c>（历史契约资料）。
/// </para>
/// </summary>
public sealed class InterconnectClient
{
    private readonly IInterconnectCaller _caller;
    private readonly TransferProgressNormalizer _normalizer = new();
    private readonly object _gate = new();
    private PlatformStatus? _platform;
    private HashSet<string>? _hostImplemented;

    public InterconnectClient(IInterconnectCaller caller)
    {
        _caller = caller;
    }

    /// <summary>设备列表变化（<c>deviceListChanged</c>）。</summary>
    public event Action<IReadOnlyList<InterconnectDevice>>? DevicesChanged;

    /// <summary>互传设备列表变化（<c>fileTransferDeviceListChanged</c>）。</summary>
    public event Action<IReadOnlyList<InterconnectDevice>>? FileTransferDevicesChanged;

    /// <summary>传输进度（已按互联规则归一化 deviceId / totalSize / operationId）。</summary>
    public event Action<TransferProgress>? TransferProgressReceived;

    /// <summary>收到新的传输请求（<c>transferArrived</c>）。</summary>
    public event Action<TransferArrival>? TransferArrived;

    /// <summary>热点中转需要确认（<c>transferHotspotConfirmRequired</c>）。</summary>
    public event Action<HotspotTransferEvent>? HotspotConfirmRequired;

    /// <summary>热点连接结果（<c>transferHotspotConnectResult</c>）。</summary>
    public event Action<HotspotTransferEvent>? HotspotConnectResult;

    /// <summary>共享桌面状态变化（<c>sharedDesktopStatus</c>）。</summary>
    public event Action<SharedDesktopStatus>? SharedDesktopStatusChanged;

    /// <summary>响铃查找状态变化（<c>ringStatusChanged</c>）。</summary>
    public event Action<RingStatus>? RingStatusChanged;

    /// <summary>设备电量变化（<c>deviceBatteryChanged</c>，XPM 扩展事件）。</summary>
    public event Action<DeviceBattery>? DeviceBatteryChanged;

    /// <summary>某台设备的最近应用列表变化（<c>recentAppsChanged</c>，载荷 <c>{deviceId, apps[]}</c>）。</summary>
    public event Action<RecentAppsChange>? RecentAppsChanged;

    /// <summary>扫码添加设备的状态变化（<c>addDeviceQrStatusChanged</c>）。</summary>
    public event Action<AddDeviceQrStatus>? AddDeviceQrStatusChanged;

    /// <summary>账号态变化（<c>accountChanged</c>）。</summary>
    public event Action<AccountStatus>? AccountChanged;

    /// <summary>
    /// 原生业务失败（<c>nativeError</c>）。受理回执只代表「本端收下了请求」，
    /// 真正的失败（例如投屏会话抢占超时）由这条事件异步回来，必须处理，否则界面只能干等到超时。
    /// </summary>
    public event Action<NativeError>? NativeErrorReceived;

    /// <summary>未建模事件（保留原始 topic/params，供补充后端或诊断使用）。</summary>
    public event Action<string, JsonNode?>? UnhandledEvent;

    /// <summary>最近一次平台状态（<see cref="GetPlatformStatusAsync"/> 会缓存）。</summary>
    public PlatformStatus? Platform => _platform;

    /// <summary>
    /// 宿主自报的可用方法集（<c>getPlatformStatus.supportedMethods</c>）；未取到时为 <c>null</c>，
    /// 表示"未知、不拦截"。
    /// </summary>
    public IReadOnlyCollection<string>? HostImplementedMethods
    {
        get
        {
            lock (_gate)
            {
                return _hostImplemented?.ToArray();
            }
        }
    }

    /// <summary>
    /// 以宿主实际实现为准：宿主自报的方法集里没有该方法时返回 <c>false</c>。
    /// 未取到方法集（老版本宿主 / 尚未握手）时返回 <c>true</c>，避免误挡。
    /// </summary>
    public bool IsHostImplemented(string method)
    {
        lock (_gate)
        {
            return _hostImplemented?.Contains(method) ?? true;
        }
    }

    // ---------------------------------------------------------------- 平台 / 账号 / 设备

    public async Task<PlatformStatus> GetPlatformStatusAsync(CancellationToken cancellationToken = default)
    {
        var status = PlatformStatus.FromJson(
            await CallAsync(InterconnectMethods.GetPlatformStatus, null, cancellationToken).ConfigureAwait(false));
        lock (_gate)
        {
            _platform = status;
            if (status.SupportedMethods.Count > 0)
            {
                _hostImplemented = new HashSet<string>(status.SupportedMethods, StringComparer.Ordinal);
            }
        }

        return status;
    }

    public async Task<AccountStatus> GetAccountStatusAsync(CancellationToken cancellationToken = default)
        => AccountStatus.FromJson(
            await CallAsync(InterconnectMethods.GetAccountStatus, null, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// 链路探活：<c>interconnect.ping</c>（宿主原样回传 <c>clientTs</c>，并带自己的 <c>ts</c>）。
    /// 心跳循环见 <see cref="InterconnectHeartbeat"/>。
    /// </summary>
    public async Task<PingResult> PingAsync(CancellationToken cancellationToken = default)
    {
        var clientTs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var started = System.Diagnostics.Stopwatch.GetTimestamp();

        var result = await CallAsync(
            InterconnectMethods.Ping,
            new JsonObject { ["clientTs"] = clientTs },
            cancellationToken).ConfigureAwait(false);

        var elapsedMs = (long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        return PingResult.FromJson(result, clientTs, elapsedMs);
    }

    /// <summary>
    /// 同意互联隐私协议。原生载荷是 <c>{reason,source,requestedAt}</c>，
    /// 只在明确拒绝时回 <c>accepted:false</c>。
    /// </summary>
    public async Task<ConsentResult> AcceptPrivacyConsentAsync(
        string source = "settings",
        string reason = "user",
        CancellationToken cancellationToken = default)
        => ConsentResult.FromJson(
            await CallAsync(
                InterconnectMethods.AcceptPrivacyConsent,
                ConsentPayload(source, reason),
                cancellationToken).ConfigureAwait(false));

    /// <summary>撤回互联隐私协议（撤回后原生停止互联数据处理）。</summary>
    public async Task<ConsentResult> WithdrawPrivacyConsentAsync(
        string source = "settings",
        string reason = "user",
        CancellationToken cancellationToken = default)
        => ConsentResult.FromJson(
            await CallAsync(
                InterconnectMethods.WithdrawPrivacyConsent,
                ConsentPayload(source, reason),
                cancellationToken).ConfigureAwait(false));

    private static JsonObject ConsentPayload(string source, string reason)
        => new()
        {
            ["reason"] = reason,
            ["source"] = source,
            ["requestedAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };

    public async Task<IReadOnlyList<InterconnectDevice>> ListDevicesAsync(
        CancellationToken cancellationToken = default)
        => InterconnectDevice.ListFromJson(
            await CallAsync(InterconnectMethods.ListDevices, null, cancellationToken).ConfigureAwait(false));

    /// <summary>切换当前互联设备。</summary>
    public Task<NativeReceipt> SwitchDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
        => CommandReceiptAsync(
            InterconnectMethods.SwitchDevice,
            DevicePayload(deviceId, requiredReason: "missing_device_id"),
            cancellationToken);

    /// <summary>移除已配对设备。</summary>
    public Task<NativeReceipt> RemoveDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
        => CommandReceiptAsync(
            InterconnectMethods.RemoveDevice,
            DevicePayload(deviceId, requiredReason: "missing_device_id"),
            cancellationToken);

    /// <summary>请求添加设备的二维码会话。</summary>
    public async Task<AddDeviceQrSession> RequestAddDeviceQrAsync(CancellationToken cancellationToken = default)
        => AddDeviceQrSession.FromJson(
            await CallAsync(InterconnectMethods.RequestAddDeviceQr, new JsonObject(), cancellationToken)
                .ConfigureAwait(false));

    public Task<NativeReceipt> CancelAddDeviceQrAsync(string sessionId, CancellationToken cancellationToken = default)
        => CommandReceiptAsync(
            InterconnectMethods.CancelAddDeviceQr,
            new JsonObject { ["sessionId"] = sessionId },
            cancellationToken);

    // ---------------------------------------------------------------- 文件互传

    /// <summary>互传设备列表（能力位 <c>fileTransfer</c> 且在线；由原生判定）。</summary>
    public async Task<IReadOnlyList<InterconnectDevice>> ListFileTransferDevicesAsync(
        CancellationToken cancellationToken = default)
    {
        var devices = await ListDevicesAsync(cancellationToken).ConfigureAwait(false);
        return devices
            .Where(d => d.Capabilities.FileTransfer)
            .ToArray();
    }

    public async Task<FileTransferStatus?> GetFileTransferStatusAsync(
        CancellationToken cancellationToken = default)
    {
        var status = FileTransferCodec.DecodeStatus(
            await CallAsync(InterconnectMethods.GetFileTransferStatus, null, cancellationToken)
                .ConfigureAwait(false));

        if (status is null)
        {
            return null;
        }

        var transfers = status.Transfers.Select(_normalizer.NormalizeItem).ToArray();
        return new FileTransferStatus
        {
            Running = transfers.Any(item => item.IsActive),
            Count = transfers.Length,
            Transfers = transfers,
        };
    }

    /// <summary>
    /// 发送文件（状态机入口）：校验路径与文件名 → 查询忙碌态 → 记录发送代次与总大小 →
    /// 调 <c>sendFileTransfer{deviceId,filePaths}</c>（原生自己读盘）→ 记录回执 operationId。
    /// </summary>
    public async Task<NativeReceipt> SendFileTransferAsync(
        string deviceId,
        IReadOnlyList<string> filePaths,
        CancellationToken cancellationToken = default)
    {
        var normalized = DeviceIdCodec.Normalize(deviceId);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new TransferRequestException("missing_device_id", "sendFileTransfer requires deviceId");
        }

        if (filePaths.Count == 0)
        {
            throw new TransferRequestException("empty_file_paths", "sendFileTransfer requires at least one file");
        }

        ValidateFilePaths(filePaths);

        var status = await GetFileTransferStatusAsync(cancellationToken).ConfigureAwait(false);
        if (status is not null && status.IsBusyFor(normalized))
        {
            return new NativeReceipt
            {
                Accepted = false,
                Reason = "FILE_TRANSFER_DEVICE_BUSY",
                Raw = new JsonObject { ["busy"] = true },
            };
        }

        var generation = _normalizer.BeginSend(normalized);
        _normalizer.RecordSendPreparation(generation, SumRegularFileSize(filePaths), filePaths);

        // 发送前尝试申请定位权限（失败忽略，不阻断发送）。
        await TryCallAsync(InterconnectMethods.RequestLocationPermission, new JsonObject(), cancellationToken)
            .ConfigureAwait(false);

        var receipt = NativeReceipt.FromJson(
            await CallAsync(
                InterconnectMethods.SendFileTransfer,
                FileTransferCodec.BuildSendPayload(normalized, filePaths),
                cancellationToken).ConfigureAwait(false));

        if (receipt.Accepted)
        {
            _normalizer.RecordSendAccepted(generation, normalized, receipt.OperationId);
        }

        return receipt;
    }

    /// <summary>确认或拒绝接收（只认 <c>accept</c>）。</summary>
    public Task<NativeReceipt> RespondToTransferAsync(
        string operationId,
        bool accept,
        string? deviceId = null,
        CancellationToken cancellationToken = default)
        => CommandReceiptAsync(
            InterconnectMethods.RespondToTransfer,
            FileTransferCodec.BuildRespondPayload(operationId, accept, deviceId),
            cancellationToken);

    /// <summary>取消全部传输（实测空参数即可）。</summary>
    public Task<NativeReceipt> CancelFileTransferAsync(
        string? operationId = null,
        CancellationToken cancellationToken = default)
        => CommandReceiptAsync(
            InterconnectMethods.CancelFileTransfer,
            operationId is null ? new JsonObject() : new JsonObject { ["operationId"] = operationId },
            cancellationToken);

    /// <summary>取消一条接收（要求 operationId 必须存在）。</summary>
    public Task<NativeReceipt> CancelReceiveTransferAsync(
        string operationId,
        string? deviceId = null,
        CancellationToken cancellationToken = default)
    {
        var payload = new JsonObject { ["operationId"] = operationId };
        var normalized = DeviceIdCodec.Normalize(deviceId);
        if (!string.IsNullOrWhiteSpace(normalized))
        {
            payload["deviceId"] = normalized;
        }

        return CommandReceiptAsync(InterconnectMethods.CancelReceiveTransfer, payload, cancellationToken);
    }

    /// <summary>确认热点中转（规范 operationId 会自动映射回原生 id；宿主未实现时返回 null）。</summary>
    public Task<NativeReceipt?> RespondToHotspotConfirmAsync(
        string operationId,
        bool accept,
        string? deviceId = null,
        CancellationToken cancellationToken = default)
    {
        var payload = FileTransferCodec.BuildRespondPayload(operationId, accept, deviceId);
        payload["operationId"] = _normalizer.ToNativeHotspotId(operationId);
        return TryCommandReceiptAsync(InterconnectMethods.RespondToHotspotConfirm, payload, cancellationToken);
    }

    /// <summary>刷新互传设备发现（原生未实现时返回 null，不当作错误）。</summary>
    public async Task<NativeReceipt?> RefreshFileTransferDiscoveryAsync(
        CancellationToken cancellationToken = default)
        => await TryCommandReceiptAsync(
            InterconnectMethods.RefreshFileTransferDiscovery,
            new JsonObject(),
            cancellationToken).ConfigureAwait(false);

    /// <summary>打开系统互传面板（原生回 <c>MiDropUI not available</c> 时保留回执语义）。</summary>
    public Task<NativeReceipt> OpenFileTransferAsync(CancellationToken cancellationToken = default)
        => CommandReceiptAsync(InterconnectMethods.OpenFileTransfer, new JsonObject(), cancellationToken);

    /// <summary>发送文件清单确认（原生未实现时返回 null）。</summary>
    public async Task<NativeReceipt?> SendFileListConfirmedAsync(
        string operationId,
        bool confirmed,
        CancellationToken cancellationToken = default)
        => await TryCommandReceiptAsync(
            InterconnectMethods.SendFileListConfirmed,
            new JsonObject { ["operationId"] = operationId, ["confirmed"] = confirmed },
            cancellationToken).ConfigureAwait(false);

    // ---------------------------------------------------------------- 设备能力（响铃 / 电量）

    /// <summary>让手机响铃（XPM <c>deviceRing.startRingingDevice</c>）。</summary>
    public Task<NativeReceipt> RingDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
        => CommandReceiptAsync(
            InterconnectMethods.RingDevice,
            DesktopPayload(deviceId, requiredReason: "missing_device_id"),
            cancellationToken);

    /// <summary>停止响铃（XPM <c>deviceRing.stopRingingDevice</c>）。</summary>
    public Task<NativeReceipt> StopRingAsync(string deviceId, CancellationToken cancellationToken = default)
        => CommandReceiptAsync(
            InterconnectMethods.StopRing,
            DesktopPayload(deviceId, requiredReason: "missing_device_id"),
            cancellationToken);

    /// <summary>
    /// 请求设备电量：宿主可能同步返回，也可能只经 <c>deviceBatteryChanged</c> 异步回来，
    /// 两种路径都由 <see cref="DeviceBatteryChanged"/> 收敛。
    /// </summary>
    public async Task<DeviceBattery?> GetDeviceBatteryAsync(
        string deviceId,
        CancellationToken cancellationToken = default)
        => DeviceBattery.FromJson(
            await CallAsync(
                InterconnectMethods.GetDeviceBatteryLevel,
                DesktopPayload(deviceId, requiredReason: "missing_device_id"),
                cancellationToken).ConfigureAwait(false));

    /// <summary>打开接收文件夹（由宿主决定真实目录，XPM <c>midrop.downloadFileExplorer</c>）。</summary>
    public Task<NativeReceipt> OpenFileTransferFolderAsync(CancellationToken cancellationToken = default)
        => CommandReceiptAsync(
            InterconnectMethods.OpenFileTransferFolder, new JsonObject(), cancellationToken);

    /// <summary>读互传接收目录（XPM <c>midrop.getDownloadFolder</c>）；宿主没给时返回 <c>null</c>。</summary>
    public async Task<string?> GetFileTransferFolderAsync(CancellationToken cancellationToken = default)
    {
        var data = await CallAsync(InterconnectMethods.GetFileTransferFolder, null, cancellationToken)
            .ConfigureAwait(false);
        var folder = data?["folder"]?.ToString();
        return string.IsNullOrWhiteSpace(folder) ? null : folder;
    }

    /// <summary>改互传接收目录（XPM <c>midrop.setDownloadFolder</c>）。</summary>
    public Task<NativeReceipt> SetFileTransferFolderAsync(
        string folder,
        CancellationToken cancellationToken = default)
        => CommandReceiptAsync(
            InterconnectMethods.SetFileTransferFolder,
            new JsonObject { ["folder"] = folder },
            cancellationToken);

    /// <summary>读本机在小米互传里显示的名称（XPM <c>midrop.getDeviceName</c>）。</summary>
    public async Task<string?> GetLocalDeviceNameAsync(CancellationToken cancellationToken = default)
    {
        var data = await CallAsync(InterconnectMethods.GetLocalDeviceName, null, cancellationToken)
            .ConfigureAwait(false);
        var name = data?["name"]?.ToString();
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    /// <summary>改本机在小米互传里显示的名称（XPM <c>midrop.setDeviceName</c>）。</summary>
    public Task<NativeReceipt> SetLocalDeviceNameAsync(
        string name,
        CancellationToken cancellationToken = default)
        => CommandReceiptAsync(
            InterconnectMethods.SetLocalDeviceName,
            new JsonObject { ["name"] = name },
            cancellationToken);

    /// <summary>恢复妙享桌面三个快捷键默认值（XPM <c>desktop.resetShortcuts</c>）。</summary>
    public Task<NativeReceipt> ResetSharedDesktopShortcutsAsync(
        CancellationToken cancellationToken = default)
        => CommandReceiptAsync(
            InterconnectMethods.ResetSharedDesktopShortcuts, new JsonObject(), cancellationToken);

    // ---------------------------------------------------------------- 妙享桌面 / 屏幕镜像

    public async Task<SharedDesktopStatus> GetSharedDesktopStatusAsync(
        CancellationToken cancellationToken = default)
        => SharedDesktopStatus.FromJson(
            await CallAsync(InterconnectMethods.GetSharedDesktopStatus, null, cancellationToken)
                .ConfigureAwait(false));

    public async Task<JsonNode?> GetSharedDesktopFocusAsync(CancellationToken cancellationToken = default)
        => await CallAsync(InterconnectMethods.GetSharedDesktopFocus, null, cancellationToken)
            .ConfigureAwait(false);

    /// <summary>打开妙享桌面 / 投屏。</summary>
    public Task<NativeReceipt> OpenSharedDesktopAsync(string deviceId, CancellationToken cancellationToken = default)
        => CommandReceiptAsync(
            InterconnectMethods.OpenSharedDesktop,
            DesktopPayload(deviceId, requiredReason: "missing_device_id"),
            cancellationToken);

    /// <summary>激活已打开的共享桌面。</summary>
    public Task<NativeReceipt> ActivateSharedDesktopAsync(string deviceId, CancellationToken cancellationToken = default)
        => CommandReceiptAsync(
            InterconnectMethods.ActivateSharedDesktop,
            DesktopPayload(deviceId, requiredReason: "missing_device_id"),
            cancellationToken);

    /// <summary>断开共享桌面；载荷只带 <c>reason</c>。</summary>
    public Task<NativeReceipt> DisconnectSharedDesktopAsync(
        string? reason = null,
        CancellationToken cancellationToken = default)
        => CommandReceiptAsync(
            InterconnectMethods.DisconnectSharedDesktop,
            reason is null ? new JsonObject() : new JsonObject { ["reason"] = reason },
            cancellationToken);

    /// <summary>
    /// 返回键：原生用 <c>{command:"back",down:true}</c> + <c>down:false</c> 成对下发。
    /// <para>
    /// 实测原生回 <c>-32601</c>，<c>supportedMethods</c> 里也没有该方法；
    /// 因此返回 <c>false</c> 表示"该宿主不支持返回键"，不抛异常。
    /// </para>
    /// </summary>
    public async Task<bool> SendBackNavigationAsync(CancellationToken cancellationToken = default)
    {
        if (!IsHostImplemented(InterconnectMethods.SendNavigationCommand))
        {
            return false;
        }

        var down = await TryCallAsync(
            InterconnectMethods.SendNavigationCommand,
            new JsonObject { ["command"] = "back", ["down"] = true },
            cancellationToken).ConfigureAwait(false);
        if (down is null)
        {
            return false;
        }

        await TryCallAsync(
            InterconnectMethods.SendNavigationCommand,
            new JsonObject { ["command"] = "back", ["down"] = false },
            cancellationToken).ConfigureAwait(false);

        return true;
    }

    // ---------------------------------------------------------------- 设置 / 热点 / 最近应用

    public async Task<FeatureSettings> GetFeatureSettingsAsync(CancellationToken cancellationToken = default)
        => FeatureSettings.FromJson(
            await CallAsync(InterconnectMethods.GetFeatureSettings, null, cancellationToken)
                .ConfigureAwait(false));

    /// <summary>
    /// 写入特性开关：原生协议是 <c>{key,value}</c>，不是部分对象。
    /// <para>
    /// 实测 MiPcContinuity 2.0.3.566：直接传 <c>{"crossDeviceClipboardEnabled":true}</c> 会回
    /// <c>Missing or invalid required field: key</c>，必须写成
    /// <c>{"key":"crossDeviceClipboardEnabled","value":true}</c>。
    /// </para>
    /// </summary>
    public Task<NativeReceipt> SetFeatureSettingAsync(
        string key,
        JsonNode? value,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new TransferRequestException("empty_settings_key", "setFeatureSetting requires a key");
        }

        var payload = new JsonObject
        {
            ["key"] = key,
            ["value"] = value?.DeepClone(),
        };

        return CommandReceiptAsync(InterconnectMethods.SetFeatureSetting, payload, cancellationToken);
    }

    public async Task<NetworkStatus> GetNetworkStatusAsync(CancellationToken cancellationToken = default)
        => NetworkStatus.FromJson(
            await CallAsync(InterconnectMethods.GetNetworkStatus, null, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// 打开原生面板。
    /// <para>
    /// 实测原生支持该方法：未知 panel 回
    /// <c>{accepted:false, operationId:"open-native-panel-N", reason:"Unknown panel type: X"}</c>；
    /// <c>padExtension</c> 是"未实现"桩（屏幕扩展 2026-11-04 已移出范围）。
    /// </para>
    /// </summary>
    public Task<NativeReceipt?> OpenNativePanelAsync(
        string panel,
        string? deviceId = null,
        CancellationToken cancellationToken = default)
    {
        var payload = new JsonObject { ["panel"] = panel };
        var normalized = DeviceIdCodec.Normalize(deviceId);
        if (!string.IsNullOrWhiteSpace(normalized))
        {
            payload["deviceId"] = normalized;
        }

        return TryCommandReceiptAsync(InterconnectMethods.OpenNativePanel, payload, cancellationToken);
    }

    public async Task<JsonNode?> GetPrivateNetworkStatusAsync(CancellationToken cancellationToken = default)
        => await TryCallAsync(InterconnectMethods.GetPrivateNetworkStatus, null, cancellationToken)
            .ConfigureAwait(false);

    /// <summary>环境自检（<c>checkEnv</c>）：账号 / Wi-Fi / 蓝牙 / 互联开关四项。</summary>
    public async Task<CheckEnvStatus> CheckEnvAsync(CancellationToken cancellationToken = default)
        => CheckEnvStatus.FromJson(
            await CallAsync(InterconnectMethods.CheckEnv, null, cancellationToken).ConfigureAwait(false));

    public async Task<JsonNode?> GetHotspotAutoConnectEligibilityAsync(
        CancellationToken cancellationToken = default)
        => await TryCallAsync(InterconnectMethods.GetHotspotAutoConnectEligibility, null, cancellationToken)
            .ConfigureAwait(false);

    public async Task<NativeReceipt?> RequestHotspotAsync(
        string deviceId,
        CancellationToken cancellationToken = default)
        => await TryCommandReceiptAsync(
            InterconnectMethods.RequestHotspot,
            DevicePayload(deviceId, requiredReason: "missing_device_id"),
            cancellationToken).ConfigureAwait(false);

    public async Task<NativeReceipt?> DisconnectHotspotAsync(
        string? deviceId = null,
        CancellationToken cancellationToken = default)
        => await TryCommandReceiptAsync(
            InterconnectMethods.DisconnectHotspot,
            string.IsNullOrWhiteSpace(deviceId)
                ? new JsonObject()
                : DevicePayload(deviceId, requiredReason: "missing_device_id"),
            cancellationToken).ConfigureAwait(false);

    public async Task<NativeReceipt?> EnableHotspotAutoConnectAsync(
        bool enabled,
        CancellationToken cancellationToken = default)
        => await TryCommandReceiptAsync(
            InterconnectMethods.EnableHotspotAutoConnect,
            new JsonObject { ["enabled"] = enabled },
            cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// 某台设备的最近应用（<c>getRecentApps{deviceId}</c>）。
    /// <para>
    /// 实测（2026-11-04，宿主 1.0.0.100）：**必须带 <c>deviceId</c>**，空参数一律回 <c>{apps:[]}</c>；
    /// 返回条目形状 <c>{id,name,packageName,iconUrl}</c>，其中 <c>iconUrl</c> 是裸 base64 PNG。
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<RecentApp>> GetRecentAppsAsync(
        string? deviceId = null,
        CancellationToken cancellationToken = default)
    {
        var parameters = new JsonObject();
        var ready = DeviceIdCodec.ForNative(deviceId);
        if (!string.IsNullOrWhiteSpace(ready))
        {
            parameters["deviceId"] = ready;
        }

        return RecentApp.ListFromJson(
            await CallAsync(InterconnectMethods.GetRecentApps, parameters, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>判断某台设备上的应用是否还能接续（<c>checkAppIsValid{deviceId,appId}</c> → <c>{valid}</c>）。</summary>
    public async Task<bool> CheckAppIsValidAsync(
        string deviceId,
        string appId,
        CancellationToken cancellationToken = default)
    {
        var payload = new JsonObject
        {
            ["deviceId"] = DeviceIdCodec.ForNative(deviceId) ?? deviceId,
            ["appId"] = appId,
        };

        var result = await CallAsync(InterconnectMethods.CheckAppIsValid, payload, cancellationToken)
            .ConfigureAwait(false);

        return result?["valid"] is { } valid && JsonHelpers.Bool(valid);
    }

    public Task<NativeReceipt> OpenRecentAppAsync(
        string deviceId,
        string appId,
        CancellationToken cancellationToken = default)
        => CommandReceiptAsync(
            InterconnectMethods.OpenRecentApp,
            new JsonObject { ["deviceId"] = DeviceIdCodec.ForNative(deviceId) ?? deviceId, ["appId"] = appId },
            cancellationToken);

    public Task<NativeReceipt> DisconnectRecentAppAsync(
        string deviceId,
        string? appId = null,
        CancellationToken cancellationToken = default)
    {
        var payload = new JsonObject { ["deviceId"] = DeviceIdCodec.ForNative(deviceId) ?? deviceId };
        if (!string.IsNullOrWhiteSpace(appId))
        {
            payload["appId"] = appId;
        }

        return CommandReceiptAsync(InterconnectMethods.DisconnectRecentApp, payload, cancellationToken);
    }

    // ---------------------------------------------------------------- 事件

    /// <summary>
    /// 把原生事件交给客户端解码。事件名一律用互联契约串，未建模事件从 <see cref="UnhandledEvent"/> 抛出。
    /// </summary>
    public void OnNotification(string topic, JsonNode? payload)
    {
        switch (topic)
        {
            case InterconnectEvents.DeviceListChanged:
                DevicesChanged?.Invoke(InterconnectDevice.ListFromJson(payload));
                return;

            case InterconnectEvents.FileTransferDeviceListChanged:
                FileTransferDevicesChanged?.Invoke(InterconnectDevice.ListFromJson(payload));
                return;

            case InterconnectEvents.TransferProgress:
                if (FileTransferCodec.DecodeProgress(payload) is { } progress)
                {
                    TransferProgressReceived?.Invoke(_normalizer.Normalize(progress));
                }
                else
                {
                    UnhandledEvent?.Invoke(topic, payload);
                }

                return;

            case InterconnectEvents.TransferArrived:
                if (FileTransferCodec.DecodeArrival(payload) is { } arrival)
                {
                    _normalizer.TrackDevice(arrival.OperationId, arrival.DeviceId);
                    TransferArrived?.Invoke(arrival);
                }
                else
                {
                    // 到达事件是接收侧唯一的“有文件要收”信号，解码失败必须暴露原始载荷，
                    // 否则界面只会表现为“收不到文件”。
                    UnhandledEvent?.Invoke(topic, payload);
                }

                return;

            case InterconnectEvents.TransferHotspotConfirmRequired:
            case InterconnectEvents.TransferHotspotConnectResult:
                ApplyHotspot(topic, payload);
                return;

            case InterconnectEvents.SharedDesktopStatus:
                SharedDesktopStatusChanged?.Invoke(SharedDesktopStatus.FromJson(payload));
                return;

            case InterconnectEvents.RingStatusChanged:
                RingStatusChanged?.Invoke(RingStatus.FromJson(payload));
                return;

            case InterconnectEvents.DeviceBatteryChanged:
                if (DeviceBattery.FromJson(payload) is { } battery)
                {
                    DeviceBatteryChanged?.Invoke(battery);
                }
                else
                {
                    UnhandledEvent?.Invoke(topic, payload);
                }

                return;

            case InterconnectEvents.RecentAppsChanged:
                RecentAppsChanged?.Invoke(RecentAppsChange.FromJson(payload));
                return;

            case InterconnectEvents.AddDeviceQrStatusChanged:
                AddDeviceQrStatusChanged?.Invoke(AddDeviceQrStatus.FromJson(payload));
                return;

            case InterconnectEvents.AccountChanged:
                AccountChanged?.Invoke(AccountStatus.FromJson(payload));
                return;

            case InterconnectEvents.NativeError:
                NativeErrorReceived?.Invoke(NativeError.FromJson(payload));
                return;
        }

        UnhandledEvent?.Invoke(topic, payload);
    }

    private void ApplyHotspot(string topic, JsonNode? payload)
    {
        var hotspot = FileTransferCodec.DecodeHotspot(payload);
        if (hotspot is null)
        {
            return;
        }

        hotspot = _normalizer.NormalizeHotspot(hotspot);

        if (topic == InterconnectEvents.TransferHotspotConfirmRequired)
        {
            if (FileTransferCodec.ComposeHotspotPending(hotspot) is { } pending)
            {
                TransferProgressReceived?.Invoke(_normalizer.Normalize(pending));
            }

            HotspotConfirmRequired?.Invoke(hotspot);
            return;
        }

        if (FileTransferCodec.ComposeHotspotFailure(hotspot) is { } failure)
        {
            TransferProgressReceived?.Invoke(_normalizer.Normalize(failure));
        }

        HotspotConnectResult?.Invoke(hotspot);
    }

    // ---------------------------------------------------------------- 内部

    private async Task<JsonNode?> CallAsync(string method, JsonObject? parameters, CancellationToken cancellationToken)
        => await _caller.CallAsync(method, parameters, null, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// 对可缺方法宽容：宿主未实现（-32601）或不在自报方法集里时返回 <c>null</c>，
    /// 由调用方翻译成"宿主未实现"，不当成错误。
    /// </summary>
    private async Task<JsonNode?> TryCallAsync(
        string method,
        JsonObject? parameters,
        CancellationToken cancellationToken)
    {
        if (!IsHostImplemented(method))
        {
            return null;
        }

        try
        {
            return await _caller.CallAsync(method, parameters, null, cancellationToken).ConfigureAwait(false);
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.MethodNotFound)
        {
            MarkUnimplemented(method);
            return null;
        }
    }

    /// <summary>把 -32601 学进本地集合，后续同类调用不再白跑一次往返。</summary>
    private void MarkUnimplemented(string method)
    {
        lock (_gate)
        {
            _hostImplemented?.Remove(method);
        }
    }

    private async Task<NativeReceipt> CommandReceiptAsync(
        string method,
        JsonObject parameters,
        CancellationToken cancellationToken)
        => NativeReceipt.FromJson(
            await CallAsync(method, parameters, cancellationToken).ConfigureAwait(false));

    private async Task<NativeReceipt?> TryCommandReceiptAsync(
        string method,
        JsonObject parameters,
        CancellationToken cancellationToken)
    {
        var result = await TryCallAsync(method, parameters, cancellationToken).ConfigureAwait(false);
        return result is null ? null : NativeReceipt.FromJson(result);
    }

    private static JsonObject DevicePayload(string? deviceId, string requiredReason)
    {
        var normalized = DeviceIdCodec.Normalize(deviceId);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new TransferRequestException(requiredReason, "deviceId is required");
        }

        return new JsonObject { ["deviceId"] = normalized };
    }

    /// <summary>
    /// 妙享桌面 / 最近应用一族用的 payload：**保原生大小写**。
    /// 这一族在宿主里由 <c>smart_share::DevicesManager</c> 按字符串精确查表，
    /// 大小写不一致会直接判定为「非 Lyra 设备」并走不投屏的兜底分支（见
    /// <see cref="DeviceIdCodec.ForNative"/>）。
    /// </summary>
    private static JsonObject DesktopPayload(string? deviceId, string requiredReason)
    {
        var native = DeviceIdCodec.ForNative(deviceId);
        if (string.IsNullOrWhiteSpace(native))
        {
            throw new TransferRequestException(requiredReason, "deviceId is required");
        }

        return new JsonObject { ["deviceId"] = native };
    }

    /// <summary>发送前本地校验：路径、文件夹、存在性与文件名非法字符。</summary>
    private static void ValidateFilePaths(IReadOnlyList<string> filePaths)
    {
        foreach (var path in filePaths)
        {
            var problem = TransferPathRules.DescribeProblem(path);
            if (problem is null)
            {
                continue;
            }

            var (code, message) = problem switch
            {
                "文件夹不支持" => ("folder_not_supported", $"不支持发送文件夹：{path}"),
                "文件不存在或不可读" => ("file_not_found", $"文件不存在或不可读：{path}"),
                "文件名包含非法字符" => ("unsupported_filename",
                    $"文件名含非法字符：{Path.GetFileName(path)}"),
                _ => ("invalid_file_path", $"文件路径无效：{path}"),
            };
            throw new TransferRequestException(code, message);
        }
    }

    /// <summary>
    /// 发送总大小：只有当每个路径都是普通文件时才计算；否则返回 null（不伪造 totalSize）。
    /// </summary>
    public static long? SumRegularFileSize(IReadOnlyList<string> filePaths)
    {
        long total = 0;
        foreach (var path in filePaths)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    return null;
                }

                total += new FileInfo(path).Length;
                if (total < 0)
                {
                    // long 溢出（超大文件集合）：不伪造总大小，交给原生进度自报。
                    return null;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return null;
            }
        }

        return total > 0 ? total : null;
    }
}
