using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Hosting;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Xpm;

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
    private XpmEventPoller? _xpmPoller;
    private bool _disposed;
    private bool _startupFirewallChecked;

    public InterconnectSession(SettingsService settings)
    {
        _settings = settings;
    }

    /// <summary>当前互联后端；未连接时为 null。</summary>
    public InterconnectBackend Backend { get; private set; } = InterconnectBackend.None;

    /// <summary>HC 客户端；未连接时为 null。</summary>
    public InterconnectClient? Client { get; private set; }

    public bool IsConnected => Client is not null && (Backend == InterconnectBackend.Xpm || _host?.IsConnected == true);

    public NativeHostLocation? Location => _host?.Location;

    public string StatusText { get; private set; } = "尚未连接 HyperConnect 原生宿主";

    public string? LastError { get; private set; }

    /// <summary>
    /// 原生宿主的入站防火墙放行状态：手机 / 平板发文件给本机需要它，未放行时通道能建立，
    /// 但文件清单到不了原生（表现为「对方一直等、本机没有任何提示」）。
    /// </summary>
    public InboundFirewallStatus InboundFirewall { get; private set; } = InboundFirewallStatus.Unknown("尚未检测");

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
        AppLog.Write("互联会话初始化开始（XPM 优先，失败回落 HyperConnect）");
        await DisposeHostAsync().ConfigureAwait(false);

        if (await TryStartXpmAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        AppLog.Write("HC 互联会话初始化开始（拉起 MiPcContinuity.exe → 等 system.handshake）");

        // 放行必须发生在**宿主开始监听之前**：接收方向的 TCP 端口是宿主拉起后才开的，
        // 规则后补只对之后的连接生效，第一次从手机 / 平板发过来的文件仍会被丢。
        // 所以先按定位结果对 MiPcContinuity.exe 做一次检查（需要时提权放行），再拉起宿主。
        await EnsureInboundFirewallAsync(ResolveHostPath(), cancellationToken).ConfigureAwait(false);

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
        Backend = InterconnectBackend.HyperConnect;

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
        RefreshInboundFirewall();
        StartHeartbeat(client);
        StateChanged?.Invoke();
    }

    /// <summary>
    /// 复查原生宿主的入站放行状态（连接后、用户在设置页点「放行接收」后都调一次）。
    /// 未放行时落一条可检索的警告：这是「收不到手机 / 平板发来的文件」最常见的原因。
    /// </summary>
    public void RefreshInboundFirewall() => RefreshInboundFirewall(Location?.Path);

    private void RefreshInboundFirewall(string? hostPath)
    {
        InboundFirewall = NativeHostFirewall.Check(hostPath);

        if (InboundFirewall.IsBlocked)
        {
            AppLog.Warn(
                $"HC 原生宿主未放行入站防火墙（{hostPath}）：手机 / 平板发来的文件会被静默丢弃。" +
                $"放行命令：{NativeHostFirewall.BuildManualCommand(hostPath ?? @"<目录>\MiPcContinuity.exe")}");
        }
        else
        {
            AppLog.Write($"HC 原生宿主入站防火墙：{InboundFirewall.Detail}");
        }
    }

    /// <summary>
    /// 优先尝试 XPM 后端：直接用随小米电脑管家安装的 <c>xpmcli.exe</c>。
    /// <para>
    /// 没有安装、命令服务不可用或平台状态取不到时返回 <c>false</c>，由调用方回落 HyperConnect。
    /// </para>
    /// </summary>
    private async Task<bool> TryStartXpmAsync(CancellationToken cancellationToken)
    {
        var location = XpmCliLocator.Locate();
        if (location is null)
        {
            AppLog.Write("XPM 后端：未找到 xpmcli.exe（未安装小米电脑管家），回落 HyperConnect");
            return false;
        }

        var runner = new XpmCliRunner(location.Path, AppLog.Write);
        var caller = new XpmInterconnectCaller(runner);
        var client = new InterconnectClient(caller);
        AttachClient(client);

        var devices = 0;
        try
        {
            // 平台状态是本端合成的（不产生 CLI 调用），必须再用一次真实只读命令确认命令服务可用。
            // 启动瞬间主客户端的命令服务可能还没注册（CLIENT_COMMAND_SERVER_UNAVAILABLE），
            // 这种「还没准备好」只重试、不回落——回落 HC 只会让界面彻底没数据。
            for (var attempt = 1; attempt <= 4; attempt++)
            {
                try
                {
                    devices = (await client.ListDevicesAsync(cancellationToken).ConfigureAwait(false)).Count;
                    break;
                }
                catch (InterconnectException ex) when (
                    ex.Code == InterconnectErrors.NativeHostNotReady && attempt < 4)
                {
                    AppLog.Write($"XPM 命令服务尚未就绪（第 {attempt} 次），1 秒后重试");
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                }
            }

            AppLog.Write(
                $"XPM 后端就绪：{location.Path}（{location.Source}），可用方法 {XpmInterconnectCaller.SupportedMethods.Count} 个，" +
                $"设备 {devices} 台");
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException
            or OperationCanceledException or InvalidOperationException)
        {
            AppLog.Warn($"XPM 后端不可用（{ex.Message}），回落 HyperConnect");
            return false;
        }

        // xpmcli 的事件订阅不可用，用轮询合成 HC 事件名，上层解码逻辑保持不变。
        var poller = new XpmEventPoller(
            token => caller.CallAsync(InterconnectMethods.ListDevices, null, null, token),
            token => caller.CallAsync(InterconnectMethods.GetFileTransferStatus, null, null, token),
            AppLog.Write);
        poller.Notification += (topic, payload) => client.OnNotification(topic, payload);
        poller.Start();

        _xpmPoller = poller;
        Client = client;
        Backend = InterconnectBackend.Xpm;
        LastError = null;

        // 实测：主客户端不在时命令回 code:0 但没有任何效果，必须显式告诉用户。
        var clientRunning = XpmCliRunner.IsClientRunning();
        StatusText = clientRunning
            ? "已连接小米电脑管家（XPM 后端）"
            : "已连接小米电脑管家命令服务，但主程序未运行：妙享桌面 / 互传不会生效";
        if (!clientRunning)
        {
            LastError = "需要启动小米电脑管家主程序";
            AppLog.Warn("XPM 后端：XiaomiPCManager.exe 未运行，妙享桌面与互传请求会被受理但不产生效果");
        }

        // XPM 后端不需要 HC 的入站防火墙放行，接收方向由管家自己处理。
        InboundFirewall = InboundFirewallStatus.Unknown("XPM 后端由小米电脑管家处理接收");
        StartHeartbeat(client);
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>强制重连（设置页「重新连接」）。</summary>
    public async Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        await DisposeHostAsync().ConfigureAwait(false);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 启动阶段的一次性检查：入站未放行就申请提权补一条防火墙规则。
    /// <para>
    /// 只在**需要时**弹一次 UAC：已经放行 / 上次用户拒绝对同一路径都直接跳过，
    /// 手动「放行接收」按钮不受这个门控限制。同一进程内只跑一次（重连不重复弹）。
    /// </para>
    /// </summary>
    public Task EnsureInboundFirewallAsync(CancellationToken cancellationToken = default)
        => EnsureInboundFirewallAsync(Location?.Path, cancellationToken);

    /// <summary>
    /// 针对指定宿主 exe 做检查 + 放行。<paramref name="hostPath"/> 由定位器给出（未拉起宿主时也能用），
    /// 供启动流程在拉起 <c>MiPcContinuity.exe</c> **之前**先把入站规则办掉。
    /// </summary>
    private async Task EnsureInboundFirewallAsync(string? hostPath, CancellationToken cancellationToken)
    {
        if (_startupFirewallChecked)
        {
            return;
        }

        _startupFirewallChecked = true;

        RefreshInboundFirewall(hostPath);
        if (!InboundFirewall.IsBlocked)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(hostPath))
        {
            AppLog.Write("HC 接收放行：未定位到原生宿主，跳过入站放行检查");
            return;
        }

        if (string.Equals(_settings.FirewallDeclinedHostPath, hostPath, StringComparison.OrdinalIgnoreCase))
        {
            AppLog.Write($"HC 接收放行：该路径上次已由用户拒绝（{hostPath}），启动阶段不再申请提权");
            return;
        }

        AppLog.Write($"HC 接收放行：启动前检查 MiPcContinuity.exe 入站未放行（{hostPath}），申请管理员权限添加防火墙规则");
        var result = await Task.Run(() => TryAllow(hostPath), cancellationToken).ConfigureAwait(false);

        RefreshInboundFirewall(hostPath);

        if (result.Added)
        {
            AppLog.Write($"HC 接收放行：已添加规则，当前状态 {InboundFirewall.Detail}");
            if (!InboundFirewall.IsAllowed)
            {
                // 规则加上了但枚举还没看到：多半是策略刷新延迟，界面仍会显示未放行，由下一次启动复核。
                AppLog.Warn("HC 接收放行：规则已添加，但防火墙枚举尚未生效");
            }
        }
        else if (result.Canceled)
        {
            _settings.FirewallDeclinedHostPath = hostPath;
            AppLog.Warn($"HC 接收放行：用户取消了提权，后续启动不再自动申请。{result.Message}");
        }
        else
        {
            AppLog.Warn($"HC 接收放行：失败。{result.Message}");
        }

        StateChanged?.Invoke();
    }

    private static (bool Added, string Message, bool Canceled) TryAllow(string path)
    {
        var added = NativeHostFirewall.TryAllow(path, out var message, out var canceled);
        return (added, message, canceled);
    }

    /// <summary>
    /// 按「设置里的路径 → 随包 → App Paths → 标准目录」解析宿主 exe（只定位、不拉起进程），
    /// 让启动流程能在 <c>MiPcContinuity.exe</c> 开始监听之前先把入站规则办掉。
    /// </summary>
    private string? ResolveHostPath() => NativeHostLocator.Locate(_settings.NativeHostPath)?.Path;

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

        AttachClient(client);
    }

    /// <summary>客户端事件 → 会话事件（HC 与 XPM 两个后端共用同一份解码逻辑）。</summary>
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
        var poller = _xpmPoller;
        _xpmPoller = null;
        if (poller is not null)
        {
            await poller.StopAsync().ConfigureAwait(false);
        }

        var heartbeat = _heartbeat;
        _heartbeat = null;
        if (heartbeat is not null)
        {
            await heartbeat.DisposeAsync().ConfigureAwait(false);
        }

        var host = _host;
        _host = null;
        Client = null;
        Backend = InterconnectBackend.None;
        if (host is not null)
        {
            await host.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>日志里用的后端简称。</summary>
    private string BackendName() => Backend switch
    {
        InterconnectBackend.Xpm => "XPM",
        InterconnectBackend.HyperConnect => "HC",
        _ => "互联",
    };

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
                AppLog.Warn($"{BackendName()} 心跳连续失败 {snapshot.ConsecutiveFailures} 次：{snapshot.LastError}");
            }
            else if (snapshot.IsHealthy)
            {
                AppLog.Write($"{BackendName()} 心跳恢复正常");
            }

            LinkHealthChanged?.Invoke(snapshot);
            StateChanged?.Invoke();
        };

        _heartbeat = heartbeat;
        heartbeat.Start();
    }
}
