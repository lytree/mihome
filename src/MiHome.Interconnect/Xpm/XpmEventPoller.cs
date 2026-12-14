using System.Text.Json.Nodes;

namespace MiHome.Interconnect.Xpm;

/// <summary>
/// XPM 后端的事件兜底轮询。
/// <para>
/// 主路径是 <see cref="XpmCallbackServer"/>（宿主回调 <c>OnJsonEvent</c>）；它注册失败或宿主不推事件时，
/// 这里按设备列表 5 秒一次、传输状态（默认 1 秒，回调可用时放宽到 5 秒）轮询，变化时按互联的事件名抛出去，
/// 这样上层的 <c>InterconnectClient.OnNotification</c> 与界面逻辑完全不用改。
/// </para>
/// </summary>
public sealed class XpmEventPoller(
    Func<CancellationToken, Task<JsonNode?>> listDevices,
    Func<CancellationToken, Task<JsonNode?>> fileTransferStatus,
    Action<string>? log = null,
    TimeSpan? transferInterval = null)
{
    private readonly Func<CancellationToken, Task<JsonNode?>> _listDevices = listDevices;
    private readonly Func<CancellationToken, Task<JsonNode?>> _fileTransferStatus = fileTransferStatus;
    private readonly TimeSpan _transferInterval = transferInterval ?? TimeSpan.FromSeconds(1);

    private CancellationTokenSource? _cts;
    private JsonNode? _lastDevices;
    private Dictionary<string, JsonNode> _lastTransferState = new(StringComparer.Ordinal);

    /// <summary>请求下一轮立即拉一次设备列表（连接类事件到达时用，不必等 5 秒的固定周期）。</summary>
    private int _devicePollRequested = 1;

    public event Action<string, JsonNode?>? Notification;

    public bool IsRunning => _cts is not null;

    /// <summary>标记设备列表需要立即刷新；由宿主回调线程调用，线程安全。</summary>
    public void RequestDevicePoll() => Interlocked.Exchange(ref _devicePollRequested, 1);

    public void Start()
    {
        if (_cts is not null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        _ = Task.Run(() => LoopAsync(_cts.Token));
    }

    public async ValueTask StopAsync()
    {
        if (_cts is null)
        {
            return;
        }

        await _cts.CancelAsync().ConfigureAwait(false);
        _cts.Dispose();
        _cts = null;
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        var tick = 0;
        var nextTransfer = DateTimeOffset.MinValue;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (DateTimeOffset.UtcNow >= nextTransfer)
                {
                    var active = await PollTransfersAsync(cancellationToken).ConfigureAwait(false);
                    nextTransfer = DateTimeOffset.UtcNow + (active ? TimeSpan.FromSeconds(1) : _transferInterval);
                }

                var requested = Interlocked.Exchange(ref _devicePollRequested, 0) == 1;
                if (requested || tick++ % 5 == 0)
                {
                    await PollDevicesAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 轮询失败不打断循环：主客户端重启、命令临时不可用都会走到这里。
                log?.Invoke($"XPM 轮询失败：{ex.Message}");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task PollDevicesAsync(CancellationToken cancellationToken)
    {
        var devices = await _listDevices(cancellationToken).ConfigureAwait(false);
        if (JsonNode.DeepEquals(devices, _lastDevices))
        {
            return;
        }

        _lastDevices = devices?.DeepClone();
        Notification?.Invoke("interconnect.deviceListChanged", devices);
    }

    private async Task<bool> PollTransfersAsync(CancellationToken cancellationToken)
    {
        var statuses = await _fileTransferStatus(cancellationToken).ConfigureAwait(false);
        if (statuses?["transfers"] is not JsonArray transfers)
        {
            return false;
        }

        var active = false;
        var current = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        foreach (var item in transfers)
        {
            var taskId = item?["taskId"]?.GetValue<string>();
            if (string.IsNullOrEmpty(taskId))
            {
                continue;
            }

            active |= item!["status"]?.GetValue<string>() is "waiting" or "connecting" or "running";
            if (current.Count < 4096) current[taskId] = item;
            if (_lastTransferState.TryGetValue(taskId, out var previous) && JsonNode.DeepEquals(previous, item))
            {
                continue;
            }

            Notification?.Invoke("interconnect.transferProgress", item.DeepClone());
        }

        _lastTransferState = current;
        return active;
    }
}
