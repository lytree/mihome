using Microsoft.UI.Dispatching;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;

namespace MiHome.Desktop.Services;

/// <summary>待确认的接收请求（<c>transferArrived</c> / 方向为 <c>receive</c> 的 waiting 任务）。</summary>
public sealed record PendingTransfer(string OperationId, string? DeviceId, int FileCount, string? FileName);

/// <summary>
/// 文件接收收件箱：应用级常驻，不随「概览」页卸载而失效。
/// <para>
/// 原生 <c>transferArrived</c> 只在事件到达的一瞬间有效，手机端会等本端确认；如果只在概览页的
/// <c>TransfersViewModel</c> 里订阅，用户停在「设备 / 场景 / 设置」页时就收不到任何请求，对方会超时失败。
/// 因此到达事件、waiting 快照补齐与 accept/reject 都收敛到这里，页面只剩展示与转发命令。
/// </para>
/// <para>
/// 事件之外每 15 秒补查一次 <c>getFileTransferStatus</c>（仅在有连接且没有待确认请求时），
/// 事件丢失或应用启动时任务已经在等待，也能重新浮现确认入口。
/// </para>
/// </summary>
public sealed class FileTransferInbox : IDisposable
{
    private readonly InterconnectSession _session;
    private readonly NotificationService _notifications;
    private readonly DispatcherQueueTimer? _pollTimer;
    private readonly Dictionary<string, string> _deviceNames = new(StringComparer.Ordinal);

    /// <summary>已接受 / 拒绝 / 取消的 operationId；防止状态快照还停在 waiting 时重复弹确认。</summary>
    private readonly HashSet<string> _handled = new(StringComparer.Ordinal);

    /// <summary>已推过「传输完成」通知的 operationId；事件重放时不再重复推送。</summary>
    private readonly HashSet<string> _completedNotified = new(StringComparer.Ordinal);

    private PendingTransfer? _pending;
    private string _incomingText = string.Empty;
    private string _statusMessage = string.Empty;
    private bool _busy;
    private bool _disposed;

    public FileTransferInbox(InterconnectSession session, NotificationService notifications, DispatcherQueue? dispatcher)
    {
        _session = session;
        _notifications = notifications;

        _session.TransferArrived += OnArrival;
        _session.TransferProgressReceived += OnProgress;
        _session.DevicesChanged += OnDevicesChanged;
        _session.FileTransferDevicesChanged += OnDevicesChanged;
        _session.StateChanged += OnSessionStateChanged;

        if (dispatcher is not null)
        {
            _pollTimer = dispatcher.CreateTimer();
            _pollTimer.Interval = TimeSpan.FromSeconds(5);
            _pollTimer.IsRepeating = true;
            _pollTimer.Tick += OnPollTick;
            _pollTimer.Start();
        }
    }

    /// <summary>当前待确认的接收请求。</summary>
    public PendingTransfer? Pending => _pending;

    /// <summary>待确认请求的说明（设备名 + 文件数 / 文件名）。</summary>
    public string IncomingText => _incomingText;

    /// <summary>最近一次接受 / 拒绝 / 取消的结果说明。</summary>
    public string StatusMessage => _statusMessage;

    /// <summary>待确认状态或状态说明变化；页面据此刷新卡片。</summary>
    public event Action? StateChanged;

    /// <summary>收到新的接收请求（界面弹确认对话框用）。</summary>
    public event Action<PendingTransfer>? ArrivalPending;

    /// <summary>接受 / 拒绝当前请求；返回原生是否受理。</summary>
    public async Task<bool> RespondAsync(bool accept)
    {
        var client = _session.Client;
        var pending = _pending;
        if (client is null || pending is null)
        {
            _statusMessage = _session.LastError ?? "没有待确认的传输请求";
            Raise();
            return false;
        }

        if (_busy)
        {
            return false;
        }

        _busy = true;
        try
        {
            var receipt = await client.RespondToTransferAsync(
                pending.OperationId,
                accept,
                pending.DeviceId).ConfigureAwait(true);

            if (!receipt.Accepted)
            {
                _statusMessage = $"{(accept ? "接受" : "拒绝")}失败：{receipt.Reason ?? "原生未受理"}";
                AppLog.Warn(
                    "transfer/respond",
                    "传输应答被拒：{Action}，reason={Reason}",
                    accept ? "接受" : "拒绝",
                    receipt.Reason ?? receipt.Raw?.ToJsonString() ?? "原生未受理");
                return false;
            }

            _statusMessage = accept ? "已接受传输" : "已拒绝传输";
            AppLog.InfoWithId(
                "transfer/respond",
                pending.OperationId,
                "传输应答：{Action}",
                accept ? "接受" : "拒绝");
            _handled.Add(pending.OperationId);
            _pending = null;
            Raise();
            return true;
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            _statusMessage = $"{(accept ? "接受" : "拒绝")}失败：{ex.Message}";
            AppLog.Warn(_statusMessage);
            return false;
        }
        finally
        {
            _busy = false;
            Raise();
        }
    }

    /// <summary>取消一个已到达但尚未开始的接收任务。</summary>
    public async Task<bool> CancelReceiveAsync()
    {
        var client = _session.Client;
        var pending = _pending;
        if (client is null || pending is null)
        {
            return false;
        }

        try
        {
            var receipt = await client.CancelReceiveTransferAsync(pending.OperationId, pending.DeviceId)
                .ConfigureAwait(true);
            _statusMessage = receipt.Accepted
                ? "已取消接收"
                : $"取消接收失败：{receipt.Reason ?? "原生未受理"}";
            if (receipt.Accepted)
            {
                _handled.Add(pending.OperationId);
                _pending = null;
            }

            Raise();
            return receipt.Accepted;
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            _statusMessage = $"取消接收失败：{ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// 从到达事件或状态快照登记待确认请求。同一 operationId 不重复提示。
    /// </summary>
    public void Adopt(string? operationId, string? deviceId, string? fileName, int fileCount, bool notify)
    {
        if (string.IsNullOrWhiteSpace(operationId) || _handled.Contains(operationId))
        {
            return;
        }

        if (_pending is { } current
            && string.Equals(current.OperationId, operationId, StringComparison.Ordinal))
        {
            return;
        }

        var count = Math.Max(fileCount, 1);
        _pending = new PendingTransfer(operationId, deviceId, count, fileName);
        AppLog.InfoWithId("transfer/receive", operationId, "收到互传请求：文件 {FileCount} 个", count);

        var deviceName = _deviceNames.GetValueOrDefault(deviceId ?? string.Empty);
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            deviceName = string.IsNullOrWhiteSpace(deviceId) ? "设备" : deviceId;
        }

        _incomingText = string.IsNullOrWhiteSpace(fileName)
            ? $"{deviceName} 请求发送 {count} 个文件"
            : $"{deviceName} 请求发送 {count} 个文件：{fileName}";
        _statusMessage = "有新的传输请求待确认";

        if (notify)
        {
            _notifications.ShowTransferArrived(deviceName, count);
            ArrivalPending?.Invoke(_pending);
        }

        Raise();
    }

    private void OnArrival(TransferArrival arrival)
        => AppServices.Post(() => Adopt(
            arrival.OperationId,
            arrival.DeviceId,
            arrival.FileName,
            arrival.FileCount,
            notify: true));

    private void OnProgress(TransferProgress progress)
    {
        // 完成通知不分接收 / 发送、也不依赖当前停在哪个页面：一律在这里补
        if (progress.Status?.ToLowerInvariant() is "completed" or "done" or "success")
        {
            var completed = progress;
            AppServices.Post(() => NotifyCompleted(completed));
        }

        // 事件里没有 transferArrived 时，用 receive/waiting 的进度补一条待确认请求。
        // 必须走 notify：否则用户停在别的页面时只会静默登记，手机端等不到确认而超时。
        // 方向由 TransferIncomingPolicy 收口：发送任务也会停在 waiting，不能被当成对端请求。
        if (!TransferIncomingPolicy.IsIncomingWaiting(progress))
        {
            return;
        }

        AppServices.Post(() => Adopt(
            progress.OperationId,
            progress.DeviceId,
            progress.FileName,
            progress.FileCount ?? 0,
            notify: true));
    }

    /// <summary>传输完成通知（UI 线程执行，按 operationId 去重）。</summary>
    private void NotifyCompleted(TransferProgress progress)
    {
        var operationId = progress.OperationId;
        if (string.IsNullOrWhiteSpace(operationId) || !_completedNotified.Add(operationId))
        {
            return;
        }

        var deviceName = _deviceNames.GetValueOrDefault(progress.DeviceId ?? string.Empty);
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            // 原生事件里的 id 大小写 / 补零形式不一定和设备列表一致，按 DeviceIdCodec 等价规则再找一遍；
            // 口径与合并前 TransfersViewModel.ResolveDeviceName 相同，不能只做精确键查找。
            deviceName = _deviceNames.FirstOrDefault(pair =>
                DeviceIdCodec.AreEquivalent(pair.Key, progress.DeviceId)).Value;
        }
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            deviceName = string.IsNullOrWhiteSpace(progress.DeviceId) ? "对方设备" : progress.DeviceId;
        }

        AppLog.Write($"传输完成：operation={operationId}，direction={progress.Direction}，file={progress.FileName}");
        _notifications.ShowTransferCompleted(
            deviceName,
            progress.FileName,
            progress.TotalSize ?? progress.CurrentSize ?? 0,
            progress.Direction);
    }

    private void OnDevicesChanged(IReadOnlyList<InterconnectDevice> devices)
        => AppServices.Post(() =>
        {
            foreach (var device in devices)
            {
                _deviceNames[device.Id] = device.DisplayName;
            }
        });

    private void OnSessionStateChanged()
    {
        if (_session.IsConnected)
        {
            AppServices.Post(() => _ = PollAsync());
        }
    }

    private void OnPollTick(DispatcherQueueTimer sender, object args) => _ = PollAsync();

    private async Task PollAsync()
    {
        // 已有待确认请求也要继续轮询：手机端超时后重发会生成新的 operationId，
        // 只有事件时才换新请求的话，用户点过「稍后」后重发的传输仍然弹不出来。
        if (_busy || !_session.IsConnected || _session.Client is not { } client)
        {
            return;
        }

        try
        {
            var status = await client.GetFileTransferStatusAsync().ConfigureAwait(true);
            // 方向必须一起判：XPM 的接收任务 type=1（direction=receive），发送任务 type=0，
            // 但两者的 state 0/1/2 都会映射成 waiting。只按 status 选会把本端自己的发送
            // 当成对端请求弹出来（接受时又因为没有接收参数而失败），判定统一走策略。
            var waiting = status?.Transfers.FirstOrDefault(item =>
                TransferIncomingPolicy.IsIncomingWaiting(item.Direction, item.Status));

            if (waiting is not null)
            {
                Adopt(
                    waiting.OperationId,
                    waiting.DeviceId,
                    waiting.FileName,
                    waiting.FileCount ?? 0,
                    notify: true);
            }
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            // 轮询失败不打断界面，下一次 tick 重试
            _ = ex;
        }
    }

    private void Raise() => StateChanged?.Invoke();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _session.TransferArrived -= OnArrival;
        _session.TransferProgressReceived -= OnProgress;
        _session.DevicesChanged -= OnDevicesChanged;
        _session.FileTransferDevicesChanged -= OnDevicesChanged;
        _session.StateChanged -= OnSessionStateChanged;

        if (_pollTimer is not null)
        {
            _pollTimer.Stop();
            _pollTimer.Tick -= OnPollTick;
        }
    }
}
