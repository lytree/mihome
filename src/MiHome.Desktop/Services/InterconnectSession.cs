using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Hosting;
using MiHome.Interconnect.Protocol;

namespace MiHome.Desktop.Services;

/// <summary>
/// 设备互联会话：只连小米互联服务（HyperConnect）的原生宿主（<c>MiPcContinuity.exe</c>，JSON-RPC over 命名管道）。
/// <para>
/// 走 <see cref="InterconnectClient"/> 的 <c>interconnect.*</c> 方法面；宿主找不到时**不回退 Mock、也不伪造连接**：
/// 会话保持未连接，界面显示原因。
/// </para>
/// </summary>
public sealed class InterconnectSession : IAsyncDisposable
{
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private InterconnectHeartbeat? _heartbeat;
    private NativeInterconnectHost? _nativeHost;
    private bool _disposed;

    /// <summary>当前互联后端；未连接时为 <see cref="InterconnectBackend.None"/>。</summary>
    public InterconnectBackend Backend { get; private set; } = InterconnectBackend.None;

    /// <summary>互联客户端；未连接时为 null。</summary>
    public InterconnectClient? Client { get; private set; }

    public bool IsConnected => Client is not null && Backend != InterconnectBackend.None;

    /// <summary>后端显示名：界面文案统一用它。</summary>
    public string BackendDisplayName => Backend switch
    {
        InterconnectBackend.HyperConnect => "小米互联服务",
        _ => "互联服务",
    };

    /// <summary>后端宿主可执行文件名（给「宿主位置」类文案用）。</summary>
    public string HostExecutableName => Backend switch
    {
        InterconnectBackend.HyperConnect => NativeHostLocator.ExeName,
        _ => "—",
    };

    /// <summary>宿主的路径与定位来源；未连接 / 未定位时给出原因。</summary>
    public string HostLocationDescription =>
        Backend == InterconnectBackend.HyperConnect && _nativeHost?.Location is not null
            ? $"{_nativeHost.Location.Path}（来源：{_nativeHost.Location.Source}）"
            : $"未定位到 {HostExecutableName}（未安装{BackendDisplayName}）";

    public string StatusText { get; private set; } = "尚未连接互联服务";

    public string? LastError { get; private set; }

    /// <summary>
    /// 本端是否请求过当前的妙享桌面会话。
    /// <para>
    /// 跨页面实例共享（妙享桌面页每次导航都会新建 VM，状态放这里才不会把用户已经打开的会话
    /// 误判成「设备端自动拉起」）。打开时置位、会话关闭时复位。
    /// </para>
    /// </summary>
    public bool SharedDesktopRequested { get; set; }

    public event Action? StateChanged;

    public event Action<IReadOnlyList<InterconnectDevice>>? DevicesChanged;

    public event Action<IReadOnlyList<InterconnectDevice>>? FileTransferDevicesChanged;

    public event Action<TransferProgress>? TransferProgressReceived;

    public event Action<TransferArrival>? TransferArrived;

    public event Action<HotspotTransferEvent>? HotspotConfirmRequired;

    public event Action<SharedDesktopStatus>? SharedDesktopStatusChanged;

    /// <summary>响铃查找状态变化。</summary>
    public event Action<RingStatus>? RingStatusChanged;

    /// <summary>设备电量变化。</summary>
    public event Action<DeviceBattery>? DeviceBatteryChanged;

    public event Action<RecentAppsChange>? RecentAppsChanged;

    public event Action<AddDeviceQrStatus>? AddDeviceQrStatusChanged;

    /// <summary>原生业务失败（<c>nativeError</c>）；受理回执之外的异步失败都走这条。</summary>
    public event Action<NativeError>? NativeErrorReceived;

    public event Action<string, System.Text.Json.Nodes.JsonNode?>? UnhandledEvent;

    /// <summary>链路健康度变化（ping 心跳，阈值 3 次失败判死）。</summary>
    public event Action<LinkHealthSnapshot>? LinkHealthChanged;

    /// <summary>最近一次心跳快照；未连接时为 Unknown。</summary>
    public LinkHealthSnapshot LinkHealth => _heartbeat?.State ?? LinkHealthSnapshot.Unknown;

    /// <summary>初始化（幂等）：已连接直接返回；失败只记录原因，不抛给界面。</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (IsConnected)
        {
            return;
        }

        // 宿主管道是全局单实例：并发初始化会各连一条，互相把对方挤掉，这里串行化。
        await _initGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsConnected || _disposed)
            {
                return;
            }

            await InitializeCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _initGate.Release();
        }
    }

    private async Task InitializeCoreAsync(CancellationToken cancellationToken)
    {
        AppLog.Write("互联会话初始化开始（HyperConnect 原生宿主）");
        await DisposeHostAsync().ConfigureAwait(false);

        if (await TryStartNativeAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        StatusText = LastError is null
            ? "未安装小米互联服务，互联能力不可用"
            : $"互联不可用：{LastError}";
        StateChanged?.Invoke();
    }

    /// <summary>
    /// 连接小米互联服务（HyperConnect）的原生宿主 <c>MiPcContinuity.exe</c>。
    /// <para>
    /// 本端作 JSON-RPC 服务端，用 <c>--socket</c> 把管道交给宿主，等它以
    /// <c>continuity-runtime</c> 完成 <c>system.handshake</c> 后即可反向调用 <c>interconnect.*</c>。
    /// 宿主是全局单实例：官方 <c>hyperConnect.exe</c> 在跑时拉不起第二个，这里把原因写清楚。
    /// </para>
    /// </summary>
    private async Task<bool> TryStartNativeAsync(CancellationToken cancellationToken)
    {
        var host = new NativeInterconnectHost(new NativeInterconnectHostOptions { Log = AppLog.Write });
        var client = new InterconnectClient(host);
        AttachClient(client);
        AttachNativeHost(host);

        try
        {
            await host.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException
            or OperationCanceledException or InvalidOperationException)
        {
            AppLog.Warn($"HyperConnect 原生宿主不可用（{ex.Message}）");
            await host.DisposeAsync().ConfigureAwait(false);
            LastError = ex.Message;
            return false;
        }

        _nativeHost = host;
        Client = client;
        Backend = InterconnectBackend.HyperConnect;
        LastError = null;

        // 平台状态是本端合成 + 一次真实只读调用：界面靠 supportedMethods 判断「原生未实现」，
        // 不拉就会把宿主没有的方法（扫码添加 / 最近应用）误显示成可用。
        try
        {
            var status = await client.GetPlatformStatusAsync(cancellationToken).ConfigureAwait(false);
            AppLog.Write(
                $"HC 平台状态：{status.HostVersion}（协议 {status.ProtocolVersion}），可用方法 {status.SupportedMethods.Count} 个");
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            AppLog.Write($"HC 平台状态获取失败（不影响连接）：{ex.Message}");
        }

        try
        {
            var devices = await client.ListDevicesAsync(cancellationToken).ConfigureAwait(false);
            AppLog.Write($"HC 设备 {devices.Count} 台");

            // 连接后主动刷一次互传发现，否则手机 / 平板可能看不到本机广播（表现为收不到文件）。
            var refresh = await client.RefreshFileTransferDiscoveryAsync(cancellationToken).ConfigureAwait(false);
            AppLog.Write($"HC 互传发现刷新：accepted={refresh?.Accepted} reason={refresh?.Reason ?? "-"}");
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            AppLog.Write($"HC 设备 / 互传发现刷新失败（不影响连接）：{ex.Message}");
        }

        var version = host.Location?.VersionDirectory;
        StatusText = version is null
            ? "已连接小米互联服务（原生宿主）"
            : $"已连接小米互联服务 {version}（原生宿主）";

        StartHeartbeat(client);
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>原生宿主的连接 / 断开事件 → 会话状态（宿主退出时不留下「已连接」的假象）。</summary>
    private void AttachNativeHost(NativeInterconnectHost host)
    {
        host.Notification += (topic, payload) => Client?.OnNotification(topic, payload);
        host.ClientConnected += _ => AppServices.Post(() =>
        {
            StatusText = "小米互联服务原生宿主已握手";
            LastError = null;
            StateChanged?.Invoke();
        });
        host.ClientDisconnected += _ => AppServices.Post(() =>
        {
            StatusText = "小米互联服务原生宿主已断开";
            StateChanged?.Invoke();
        });
    }

    /// <summary>
    /// 读取互联后端的账号态（登录与否 + 当前账号 uid）。
    /// <para>
    /// 未连接时返回 <c>null</c>；宿主不提供昵称 / 头像（<c>getAccountInfo</c> 等一律 method not found），
    /// 能拿到的只有 uid。
    /// </para>
    /// </summary>
    public async Task<AccountStatus?> GetAccountStatusAsync(CancellationToken cancellationToken = default)
    {
        var client = Client;
        if (client is null || !IsConnected)
        {
            return null;
        }

        return await client.GetAccountStatusAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 主动拉一次设备列表并广播 <see cref="DevicesChanged"/>。
    /// <para>
    /// 账号刚登录成功时宿主不会立刻推列表事件，这里补一次：已经打开的
    /// 设备 / 互传 / 妙享桌面页会立即按新账号刷新，未连接时返回 <c>null</c>。
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<InterconnectDevice>?> RefreshDevicesAsync(
        CancellationToken cancellationToken = default)
    {
        var client = Client;
        if (client is null || !IsConnected)
        {
            return null;
        }

        var devices = await client.ListDevicesAsync(cancellationToken).ConfigureAwait(false);
        DevicesChanged?.Invoke(devices);
        return devices;
    }

    /// <summary>强制重连（设置页「重新连接」）。</summary>
    public async Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        await DisposeHostAsync().ConfigureAwait(false);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await DisposeHostAsync().ConfigureAwait(false);
    }

    /// <summary>客户端事件 → 会话事件。</summary>
    private void AttachClient(InterconnectClient client)
    {
        client.DevicesChanged += devices => DevicesChanged?.Invoke(devices);
        client.FileTransferDevicesChanged += devices => FileTransferDevicesChanged?.Invoke(devices);
        client.TransferProgressReceived += progress =>
        {
            // 接收侧排障用：只在等待确认 / 失败时落日志，避免传输过程中每秒刷屏。
            if (progress.Direction?.ToLowerInvariant() is "receive"
                && progress.Status?.ToLowerInvariant() is "waiting" or "pending" or "failed")
            {
                AppLog.Write(
                    $"互联接收进度：status={progress.Status} operation={progress.OperationId ?? "-"} " +
                    $"device={progress.DeviceId ?? "-"} file={progress.FileName ?? "-"} " +
                    $"error={progress.Error ?? "-"}");
            }

            TransferProgressReceived?.Invoke(progress);
        };
        client.TransferArrived += arrival =>
        {
            AppLog.Write(
                $"到达事件 transferArrived：operation={arrival.OperationId} " +
                $"device={arrival.DeviceId ?? "-"} 文件 {arrival.FileCount} 个");
            TransferArrived?.Invoke(arrival);
        };
        client.HotspotConfirmRequired += hotspot => HotspotConfirmRequired?.Invoke(hotspot);
        client.SharedDesktopStatusChanged += status =>
        {
            // 会话结束就复位「本端发起过」：下一次投屏重新按是否本端请求来判断
            if (string.Equals(
                SharedDesktopStatusPolicy.Normalize(status.Status),
                "closed",
                StringComparison.OrdinalIgnoreCase))
            {
                SharedDesktopRequested = false;
            }

            SharedDesktopStatusChanged?.Invoke(status);
        };
        client.RingStatusChanged += status => RingStatusChanged?.Invoke(status);
        client.DeviceBatteryChanged += battery => DeviceBatteryChanged?.Invoke(battery);
        client.RecentAppsChanged += change => RecentAppsChanged?.Invoke(change);
        client.AddDeviceQrStatusChanged += status => AddDeviceQrStatusChanged?.Invoke(status);
        client.NativeErrorReceived += error => NativeErrorReceived?.Invoke(error);
        client.UnhandledEvent += (topic, payload) =>
        {
            if (topic.Contains("transfer", StringComparison.OrdinalIgnoreCase))
            {
                AppLog.Warn($"传输事件未识别：{topic} {payload?.ToJsonString()}");
            }

            UnhandledEvent?.Invoke(topic, payload);
        };
    }

    private async Task DisposeHostAsync()
    {
        var heartbeat = _heartbeat;
        _heartbeat = null;
        if (heartbeat is not null)
        {
            await heartbeat.DisposeAsync().ConfigureAwait(false);
        }

        var nativeHost = _nativeHost;
        _nativeHost = null;
        if (nativeHost is not null)
        {
            await nativeHost.DisposeAsync().ConfigureAwait(false);
        }

        Client = null;
        Backend = InterconnectBackend.None;
        StatusText = "尚未连接互联服务";
    }

    /// <summary>
    /// 握手后开心跳：15s 一次 ping，连续 3 次失败判「链路无响应」。
    /// 对端崩溃 / 宿主被结束后，RPC 只会各自超时，靠心跳才能收敛成一个明确状态。
    /// </summary>
    private void StartHeartbeat(InterconnectClient client)
    {
        var heartbeat = new InterconnectHeartbeat(
            async cancellationToken => await client.PingAsync(cancellationToken).ConfigureAwait(false),
            TimeSpan.FromMilliseconds(InterconnectProtocol.HeartbeatIntervalMs),
            TimeSpan.FromMilliseconds(InterconnectProtocol.PingTimeoutMs));

        heartbeat.Changed += snapshot =>
        {
            if (snapshot.IsLost)
            {
                StatusText = $"互联链路无响应：{snapshot.LastError ?? "心跳超时"}";
                LastError = StatusText;
                AppLog.Warn($"心跳连续失败 {snapshot.ConsecutiveFailures} 次：{snapshot.LastError}");
            }
            else if (snapshot.IsHealthy)
            {
                AppLog.Write("心跳恢复正常");
            }

            LinkHealthChanged?.Invoke(snapshot);
            StateChanged?.Invoke();
        };

        _heartbeat = heartbeat;
        heartbeat.Start();
    }
}
