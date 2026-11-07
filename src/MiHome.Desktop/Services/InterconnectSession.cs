using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Hosting;
using MiHome.Interconnect.Protocol;

namespace MiHome.Desktop.Services;

/// <summary>
/// 设备互联会话（唯一路径）：拉起 HyperConnect 原生宿主（<c>MiPcContinuity.exe</c>）→ 等握手 →
/// 用 <see cref="InterconnectClient"/> 走 HC JSON-RPC 方法面。
/// <para>
/// 找不到原生宿主时**不回退进程内 Mock**：会话保持未连接，界面显示原因。
/// </para>
/// </summary>
public sealed class InterconnectSession : IAsyncDisposable
{
    private readonly SettingsService _settings;
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private NativeInterconnectHost? _host;
    private InterconnectHeartbeat? _heartbeat;
    private bool _disposed;

    public InterconnectSession(SettingsService settings)
    {
        _settings = settings;
    }

    /// <summary>HC 客户端；未连接时为 null。</summary>
    public InterconnectClient? Client { get; private set; }

    public bool IsConnected => Client is not null && _host?.IsConnected == true;

    public NativeHostLocation? Location => _host?.Location;

    public string StatusText { get; private set; } = "尚未连接 HyperConnect 原生宿主";

    public string? LastError { get; private set; }

    public event Action? StateChanged;

    public event Action<IReadOnlyList<InterconnectDevice>>? DevicesChanged;

    public event Action<IReadOnlyList<InterconnectDevice>>? FileTransferDevicesChanged;

    public event Action<TransferProgress>? TransferProgressReceived;

    public event Action<TransferArrival>? TransferArrived;

    public event Action<HotspotTransferEvent>? HotspotConfirmRequired;

    public event Action<SharedDesktopStatus>? SharedDesktopStatusChanged;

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

        // 原生宿主是全局单实例：并发初始化会各拉起一条，互相把对方挤掉（表现为多条
        // "已拉起原生宿主" 日志 + 全部握手超时），这里串行化。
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
        AppLog.Write("HC 互联会话初始化开始（拉起 MiPcContinuity.exe → 等 system.handshake）");
        await DisposeHostAsync().ConfigureAwait(false);

        var host = new NativeInterconnectHost(new NativeInterconnectHostOptions
        {
            HostPath = _settings.NativeHostPath,
            Log = AppLog.Write,
        });
        var client = new InterconnectClient(host);
        Attach(host, client);

        try
        {
            await host.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException or OperationCanceledException)
        {
            LastError = ex.Message;
            StatusText = ex switch
            {
                InterconnectException { Code: InterconnectErrors.NativeHostNotFound } =>
                    "未找到 HyperConnect 原生宿主（MiPcContinuity.exe），互联能力不可用",
                InterconnectException { Code: InterconnectErrors.NativeHostBusy } =>
                    $"互联暂不可用：{ex.Message}",
                _ => $"HyperConnect 原生宿主不可用：{ex.Message}",
            };
            AppLog.Error("连接 HC 原生宿主失败", ex);

            // 半连接状态一并收掉，避免界面拿着失效 client 调用。
            await host.DisposeAsync().ConfigureAwait(false);
            Client = null;
            LastError = ex.Message;
            StateChanged?.Invoke();
            return;
        }

        _host = host;
        Client = client;

        // 以宿主实际实现为基准：握手后拉一次平台状态，把 supportedMethods 记成能力基线
        // （后续对未实现方法一律走宽容路径，不再靠 -32601 试探）。
        try
        {
            var status = await client.GetPlatformStatusAsync(cancellationToken).ConfigureAwait(false);
            AppLog.Write(
                $"HC 宿主 {status.HostVersion}（协议 {status.ProtocolVersion}）可用方法 {status.SupportedMethods.Count} 个");
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            AppLog.Write($"HC 平台状态获取失败（不影响连接）：{ex.Message}");
        }

        // 官方客户端在互传界面可见时会刷新一次发现；不刷新时手机 / 平板可能看不到本机广播，
        // 发送请求就不会发起，表现就是「收不到文件」。连接成功后主动刷一次。
        try
        {
            var refresh = await client.RefreshFileTransferDiscoveryAsync(cancellationToken).ConfigureAwait(false);
            AppLog.Write($"HC 互传发现刷新：accepted={refresh?.Accepted} reason={refresh?.Reason ?? "-"}");
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            AppLog.Write($"HC 互传发现刷新失败（不影响连接）：{ex.Message}");
        }

        StatusText = $"已连接 HyperConnect 原生宿主（{host.Location?.Source ?? "未知来源"}）";
        LastError = null;
        StartHeartbeat(client);
        StateChanged?.Invoke();
    }

    /// <summary>强制重连（设置页「重新连接」）。</summary>
    public async Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        await DisposeHostAsync().ConfigureAwait(false);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>把 HC 事件切到 UI 线程的便捷封装。</summary>
    public void Post(Action action) => AppServices.Post(action);

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await DisposeHostAsync().ConfigureAwait(false);
    }

    private void Attach(NativeInterconnectHost host, InterconnectClient client)
    {
        host.Notification += (topic, payload) => client.OnNotification(topic, payload);
        host.ClientConnected += _ => AppServices.Post(() =>
        {
            StatusText = "HyperConnect 原生宿主已握手";
            LastError = null;
            StateChanged?.Invoke();
        });
        host.ClientDisconnected += _ =>
        {
            StatusText = "HyperConnect 原生宿主已断开";
            StateChanged?.Invoke();
        };

        client.DevicesChanged += devices => DevicesChanged?.Invoke(devices);
        client.FileTransferDevicesChanged += devices => FileTransferDevicesChanged?.Invoke(devices);
        client.TransferProgressReceived += progress =>
        {
            // 接收侧排障用：只在等待确认 / 失败时落日志，避免传输过程中每秒刷屏。
            if (progress.Direction?.ToLowerInvariant() is "receive"
                && progress.Status?.ToLowerInvariant() is "waiting" or "pending" or "failed")
            {
                AppLog.Write(
                    $"HC 接收进度：status={progress.Status} operation={progress.OperationId ?? "-"} " +
                    $"device={progress.DeviceId ?? "-"} file={progress.FileName ?? "-"} " +
                    $"error={progress.Error ?? "-"}");
            }

            TransferProgressReceived?.Invoke(progress);
        };
        client.TransferArrived += arrival =>
        {
            AppLog.Write(
                $"HC 到达事件 transferArrived：operation={arrival.OperationId} " +
                $"device={arrival.DeviceId ?? "-"} 文件 {arrival.FileCount} 个");
            TransferArrived?.Invoke(arrival);
        };
        client.HotspotConfirmRequired += hotspot => HotspotConfirmRequired?.Invoke(hotspot);
        client.SharedDesktopStatusChanged += status => SharedDesktopStatusChanged?.Invoke(status);
        client.RecentAppsChanged += change => RecentAppsChanged?.Invoke(change);
        client.AddDeviceQrStatusChanged += status => AddDeviceQrStatusChanged?.Invoke(status);
        client.NativeErrorReceived += error => NativeErrorReceived?.Invoke(error);
        client.UnhandledEvent += (topic, payload) =>
        {
            if (topic.Contains("transfer", StringComparison.OrdinalIgnoreCase))
            {
                AppLog.Warn($"HC 传输事件未识别：{topic} {payload?.ToJsonString()}");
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

        var host = _host;
        _host = null;
        Client = null;
        if (host is not null)
        {
            await host.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 握手后开心跳：15s 一次 ping，连续 3 次失败判「链路无响应」。
    /// 对端崩溃 / 被单实例挤掉时，RPC 只会各自超时，靠心跳才能收敛成一个明确状态。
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
                AppLog.Warn($"HC 心跳连续失败 {snapshot.ConsecutiveFailures} 次：{snapshot.LastError}");
            }
            else if (snapshot.IsHealthy)
            {
                AppLog.Write("HC 心跳恢复正常");
            }

            LinkHealthChanged?.Invoke(snapshot);
            StateChanged?.Invoke();
        };

        _heartbeat = heartbeat;
        heartbeat.Start();
    }
}
