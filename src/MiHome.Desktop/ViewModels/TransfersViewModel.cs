using System.Collections.ObjectModel;
using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;

namespace MiHome.Desktop.ViewModels;

/// <summary>一条传输任务（UI 列表项，数据来自 <c>transferProgress</c> / <c>getFileTransferStatus</c>）。</summary>
public sealed class TransferItem : ObservableObject
{
    private TransferProgress _progress;

    public TransferItem(TransferProgress progress) => _progress = progress;

    public string DeviceKey => _progress.DeviceId ?? string.Empty;

    public string OperationId => _progress.OperationId ?? string.Empty;

    public string Direction => _progress.Direction?.ToLowerInvariant() is "receive" ? "接收" : "发送";

    public string DeviceId => _progress.DeviceId ?? string.Empty;

    public string TitleText => _progress.TitleText;

    public string StatusText => _progress.Status?.ToLowerInvariant() switch
    {
        "waiting" or "pending" => "等待确认",
        "connecting" => "连接中",
        "running" or "transferring" => _progress.Direction?.ToLowerInvariant() is "receive" ? "接收中" : "发送中",
        "completed" or "done" or "success" => "已完成",
        "failed" => "失败",
        "rejected" => "已拒绝",
        "cancelled" or "canceled" => "已取消",
        "timeout" => "超时",
        _ => "未知",
    };

    public string ErrorText
    {
        get
        {
            var status = _progress.Status?.Trim().ToLowerInvariant();
            var hasReason = !string.IsNullOrWhiteSpace(_progress.Error)
                || !string.IsNullOrWhiteSpace(_progress.Message);

            // 还在跑（含「已发完、等对端确认」的 100% 阶段）不算失败，别提前挂一条错误行。
            if (status is not ("failed" or "rejected" or "timeout") && !hasReason)
            {
                return string.Empty;
            }

            // 原生只给错误码（如 LYRA_CHANNEL_RELEASE），翻译交给 TransferFailureText；
            // 同时用「已发字节 == 总字节」区分「发完等确认失败」和「传到一半断了」。
            return TransferFailureText.Describe(
                _progress.Error ?? _progress.Message,
                _progress.CurrentSize ?? 0,
                _progress.TotalSize ?? 0);
        }
    }

    public bool HasError => !string.IsNullOrEmpty(ErrorText);

    /// <summary>UI 的 ProgressBar 用 0-100（互联模型的 Percent 是 0-1）。</summary>
    public double Percent => Math.Clamp(_progress.Percent * 100d, 0d, 100d);

    public string SizeText => _progress.SizeText;

    public long TotalBytes => _progress.TotalSize ?? 0;

    public bool IsActive => _progress.IsActive;

    public string Status => _progress.Status ?? string.Empty;

    public void Apply(TransferProgress progress)
    {
        _progress = progress;
        OnPropertyChanged(nameof(DeviceKey));
        OnPropertyChanged(nameof(OperationId));
        OnPropertyChanged(nameof(Direction));
        OnPropertyChanged(nameof(DeviceId));
        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(TotalBytes));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(Status));
    }
}

/// <summary>一条失败传输记录（仅保存在当前运行期，不落库；供卡片展示与重发）。</summary>
public sealed class TransferHistoryEntry
{
    /// <summary><c>send</c> / <c>receive</c>。</summary>
    public string Direction { get; init; } = "send";

    /// <summary>传输任务 id。</summary>
    public string OperationId { get; init; } = string.Empty;

    public string DeviceId { get; init; } = string.Empty;

    public string DeviceName { get; init; } = string.Empty;

    public string FileName { get; init; } = string.Empty;

    public int FileCount { get; init; }

    public long TotalSize { get; init; }

    /// <summary>原生日志里的状态原值（failed / rejected / timeout）。</summary>
    public string Status { get; init; } = string.Empty;

    public string? Error { get; init; }

    /// <summary>失败发送的原文件路径（换行分隔）；接收失败没有本地路径，不支持重发。</summary>
    public string LocalFilePaths { get; init; } = string.Empty;

    public DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public string DirectionText => Direction.ToLowerInvariant() is "receive" ? "接收" : "发送";

    public string StatusText => Status.ToLowerInvariant() switch
    {
        "failed" => "失败",
        "rejected" => "已拒绝",
        "timeout" => "超时",
        _ => "失败",
    };

    public string TitleText
    {
        get
        {
            var name = string.IsNullOrWhiteSpace(FileName)
                ? (FileCount > 1 ? $"{FileCount} 个文件" : "传输任务")
                : (FileCount > 1 ? $"{FileName} 等 {FileCount} 个文件" : FileName);
            return $"{DirectionText} {name}";
        }
    }

    public string SizeText => TotalSize > 0 ? FormatSize(TotalSize) : string.Empty;

    public string DeviceText => string.IsNullOrWhiteSpace(DeviceName) ? "未知设备" : DeviceName;

    public string TimeText => UpdatedAt.ToLocalTime().ToString("MM-dd HH:mm");

    public string MetaText => $"{DeviceText} · {TimeText}";

    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    public bool HasSize => TotalSize > 0;

    /// <summary>可重发：本地发起的失败任务，且原始文件路径仍在。</summary>
    public bool CanRetry => Direction.Equals("send", StringComparison.OrdinalIgnoreCase)
        && LocalFilePaths.Length > 0;

    public IReadOnlyList<string> LocalPaths => LocalFilePaths.Length == 0
        ? []
        : LocalFilePaths.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>失败记录行内的「重发」按钮（由 VM 注入）。</summary>
    public ICommand? RetryCommand { get; set; }

    private static string FormatSize(long bytes)
    {
        const double kb = 1024d;
        const double mb = kb * 1024d;
        const double gb = mb * 1024d;
        return bytes switch
        {
            >= (long)gb => $"{bytes / gb:0.##} GB",
            >= (long)mb => $"{bytes / mb:0.##} MB",
            >= (long)kb => $"{bytes / kb:0.#} KB",
            _ => $"{bytes} B",
        };
    }
}

/// <summary>
/// 文件互传页：发送（选择器 / 拖拽）、接收确认、取消、进度与传输列表。
/// <para>
/// 全部走互联契约方法（后端为小米电脑管家）：发送 = <c>sendFileTransfer{deviceId,filePaths}</c>、状态 = <c>getFileTransferStatus</c>、
/// 确认 = <c>respondToTransfer{accept}</c>、取消 = <c>cancelFileTransfer</c> / <c>cancelReceiveTransfer</c>。
/// 进度语义由 <see cref="TransferProgressNormalizer"/> 统一（deviceId / totalSize / operationId 归一化）。
/// </para>
/// </summary>
public sealed class TransfersViewModel : ObservableObject
{
    private readonly InterconnectSession _hc = AppServices.Interconnect;

    private string _statusMessage = "就绪";
    private bool _isBusy;
    private InterconnectDevice? _selectedDevice;
    private DispatcherQueueTimer? _pollTimer;

    /// <summary>是否由汇总页左侧设备面板接管目标设备（接管后卡片不再自己挑一台）。</summary>
    private bool _followPageDevice;

    /// <summary>汇总页选中的设备 id；明确未选设备时为 null。</summary>
    private string? _followedDeviceId;

    /// <summary>任务首次出现的时间（记录里的开始时间）。</summary>
    private readonly Dictionary<string, DateTimeOffset> _startedAt = new(StringComparer.Ordinal);

    /// <summary>本次会话发起过的发送路径：失败记录靠它支持「重发」。</summary>
    private readonly Dictionary<string, IReadOnlyList<string>> _sendPathsByOperation = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<string>> _sendPathsByDevice = new(StringComparer.Ordinal);

    /// <summary>概览卡片里只保留最近 10 条失败记录。</summary>
    private const int HistoryDisplayLimit = 10;

    /// <summary>启动后的第一次状态快照已扫描（之后不再从快照补记录，避免清除后被快照重新填回）。</summary>
    private bool _snapshotHistoryScanned;

    public TransfersViewModel()
    {
        Transfers = [];
        Devices = [];
        History = [];
        _hc.TransferProgressReceived += OnProgress;
        _hc.FileTransferDevicesChanged += OnDevicesChanged;
        _hc.DevicesChanged += OnDevicesChanged;
        _hc.StateChanged += OnSessionStateChanged;

        CancelCommand = TrackAsync(CancelAsync, () => !IsBusy && HasActiveTransfers, ShowError);
        RetryCommand = new RelayCommand(parameter =>
        {
            if (parameter is TransferHistoryEntry entry)
            {
                _ = RetryAsync(entry);
            }
        });
        AcceptCommand = TrackAsync(() => RespondAsync(accept: true), () => Pending is not null, ShowError);
        RejectCommand = TrackAsync(() => RespondAsync(accept: false), () => Pending is not null, ShowError);
        CancelReceiveCommand = TrackAsync(CancelReceiveAsync, () => Pending is not null, ShowError);
        ClearHistoryCommand = TrackAsync(ClearHistoryAsync, () => HasHistory && !IsBusy, ShowError);

        // 待确认请求由应用级收件箱维护（不随本页卸载消失），这里只转发命令并刷新卡片
        AppServices.TransferInbox.StateChanged += OnInboxChanged;

        StartPolling();
    }

    public ObservableCollection<TransferItem> Transfers { get; }

    /// <summary>当前运行期的失败传输记录（按时间倒序，用于重发；不落库）。</summary>
    public ObservableCollection<TransferHistoryEntry> History { get; }

    public bool HasHistory => History.Count > 0;

    /// <summary>
    /// 当前进行中的第一条任务（取消确认浮窗与 <see cref="CancelAsync"/> 认的都是这一条）。
    /// </summary>
    public TransferItem? ActiveTransfer => Transfers.FirstOrDefault(item => item.IsActive);

    /// <summary>有进行中的任务时「取消传输」才可用。</summary>
    public bool HasActiveTransfers => ActiveTransfer is not null;

    public string HistorySummaryText => History.Count == 0
        ? "暂无传输失败记录"
        : $"最近 {History.Count} 条传输失败记录";

    /// <summary>可互传的目标设备（互联能力位 <c>fileTransfer</c>）。</summary>
    public ObservableCollection<InterconnectDevice> Devices { get; }

    public InterconnectDevice? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (SetProperty(ref _selectedDevice, value))
            {
                OnPropertyChanged(nameof(TargetDeviceText));
            }
        }
    }

    public string TargetDeviceText => SelectedDevice is null
        ? "未选择目标设备"
        : $"{SelectedDevice.DisplayName} · {(SelectedDevice.IsOnline ? "在线" : "离线")}";

    // ---------------------------------------------------------------- 小米互传设置

    /// <summary>接收范围：0 仅同账号设备 / 1 附近所有设备（本地偏好）。</summary>
    public int ReceiveScopeIndex
    {
        get => AppServices.Settings.TransferReceiveScope == "allDevices" ? 1 : 0;
        set
        {
            var scope = value == 1 ? "allDevices" : "sameAccount";
            if (scope == AppServices.Settings.TransferReceiveScope)
            {
                return;
            }

            AppServices.Settings.TransferReceiveScope = scope;
            OnPropertyChanged();
        }
    }

    public string SaveDirectoryText => AppServices.Settings.EffectiveTransferSaveDirectory;

    /// <summary>保存接收目录：本地设置 + <c>setFeatureSetting{fileTransferSaveDirectory}</c>。</summary>
    public async Task SetSaveDirectoryAsync(string path)
    {
        AppServices.Settings.TransferSaveDirectory = path;
        OnPropertyChanged(nameof(SaveDirectoryText));

        var client = _hc.Client;
        if (client is null)
        {
            StatusMessage = _hc.LastError ?? "尚未连接互联服务，接收目录只保存在本机设置";
            return;
        }

        try
        {
            var receipt = await client.SetFeatureSettingAsync(
                "fileTransferSaveDirectory",
                path).ConfigureAwait(true);
            StatusMessage = receipt.Accepted
                ? $"接收目录已保存：{path}"
                : $"接收目录未保存：{receipt.Reason ?? "原生未受理"}";
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = ex.Message;
        }
    }

    public string TransferStatusText
    {
        get
        {
            if (Transfers.Count == 0)
            {
                return "空闲";
            }

            var active = Transfers.Count(item => item.IsActive);
            return active > 0 ? $"进行中 {active} 条（共 {Transfers.Count} 条）" : $"已完成 {Transfers.Count} 条";
        }
    }

    /// <summary>待确认的接收请求（来自应用级收件箱）。</summary>
    public PendingTransfer? Pending => AppServices.TransferInbox.Pending;

    public bool HasPending => Pending is not null;

    public string IncomingText => AppServices.TransferInbox.IncomingText;

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public ICommand CancelCommand { get; }

    /// <summary>失败发送的重发命令，参数为一条 <see cref="TransferHistoryEntry"/>。</summary>
    public ICommand RetryCommand { get; }

    public ICommand AcceptCommand { get; }

    public ICommand RejectCommand { get; }

    public ICommand CancelReceiveCommand { get; }

    /// <summary>清除全部传输记录（只清历史，不影响进行中的任务）。</summary>
    public ICommand ClearHistoryCommand { get; }

    public void Detach()
    {
        _hc.TransferProgressReceived -= OnProgress;
        _hc.FileTransferDevicesChanged -= OnDevicesChanged;
        _hc.DevicesChanged -= OnDevicesChanged;
        _hc.StateChanged -= OnSessionStateChanged;
        AppServices.TransferInbox.StateChanged -= OnInboxChanged;
        StopPolling();
    }

    public void ReportError(Exception exception) => StatusMessage = exception.Message;

    public void ReportStatus(string message) => StatusMessage = message;

    /// <summary>
    /// 跟随汇总页左侧设备面板的选中设备：列表刷新时按 id 还原，目标不支持互传就清空，
    /// 不再停留在上一台设备上（发送入口用的是汇总页的选中设备，这里只对齐卡片内部状态）。
    /// </summary>
    public void FollowPageDevice(InterconnectDevice? device)
    {
        _followPageDevice = true;
        _followedDeviceId = device?.Id;
        SelectedDevice = device is null
            ? null
            : Devices.FirstOrDefault(d => string.Equals(d.Id, device.Id, StringComparison.OrdinalIgnoreCase));
    }

    /// <param name="refreshDiscovery">
    /// 是否顺带刷新互传发现。发送成功后与有进行中的任务时必须传 false：宿主在切换发现状态时
    /// 会把正在等对端接手的任务按取消收尾（state 8 kCancelled），界面表现为刚发就「已取消」。
    /// </param>
    public async Task RefreshAsync(bool refreshDiscovery = true)
    {
        await _hc.InitializeAsync().ConfigureAwait(true);

        var client = _hc.Client;
        if (client is null)
        {
            StatusMessage = _hc.LastError ?? _hc.StatusText;
            return;
        }

        IsBusy = true;
        try
        {
            // 与官方客户端一致：互传界面激活时刷新一次发现，避免手机 / 平板看不到本机广播。
            // 但只要有任务在进行中就不能切，否则该任务会被宿主立刻取消。
            if (refreshDiscovery && !Transfers.Any(item => item.IsActive))
            {
                try
                {
                    await client.RefreshFileTransferDiscoveryAsync().ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
                {
                    AppLog.Write($"互传发现刷新失败（继续展示现有设备）：{ex.Message}");
                }
            }

            var devices = await client.ListFileTransferDevicesAsync().ConfigureAwait(true);
            ApplyDevices(devices);

            var status = await client.GetFileTransferStatusAsync().ConfigureAwait(true);
            var scanSnapshot = !_snapshotHistoryScanned;
            _snapshotHistoryScanned = true;
            ApplySnapshot(status, scanSnapshot);

            StatusMessage = Devices.Count == 0
                ? "未发现可互传设备，请确认两台设备在同一网络且已开启小米互传"
                : $"已发现 {Devices.Count} 台可互传设备";
            AppLog.Write($"互传页刷新：设备 {Devices.Count} 台，任务 {Transfers.Count} 条");
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            AppLog.Error("刷新互传页失败", ex);
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// 发送文件（路径来自系统文件选择器或拖拽）。拖拽与选择器共用这一条路径：
    /// 所有校验都由 <see cref="TransferDropPolicy"/> 统一决定，界面只负责取路径与展示提示。
    /// </summary>
    public async Task SendFilesAsync(IReadOnlyList<string> filePaths, string? deviceId = null)
    {
        var client = _hc.Client;
        var target = deviceId ?? SelectedDevice?.Id;
        var device = string.IsNullOrWhiteSpace(target)
            ? null
            : Devices.FirstOrDefault(candidate => candidate.Id == target);

        var plan = TransferDropPolicy.Evaluate(filePaths, new TransferDropContext
        {
            IsConnected = _hc.IsConnected,
            IsSending = IsBusy,
            HasTargetDevice = !string.IsNullOrWhiteSpace(target),
            TargetExists = device is not null,
            TargetOnline = device?.IsOnline ?? false,
            SupportsFileTransfer = device?.Capabilities.FileTransfer ?? false,
            TargetName = device?.DisplayName,
        });

        if (!plan.Accepted)
        {
            StatusMessage = plan.Message;
            return;
        }

        if (client is null || target is null)
        {
            StatusMessage = _hc.LastError ?? _hc.StatusText;
            return;
        }

        IsBusy = true;
        try
        {
            var receipt = await client.SendFileTransferAsync(target, plan.Paths).ConfigureAwait(true);
            if (!receipt.Accepted)
            {
                StatusMessage = DescribeReject(receipt.Reason);
                return;
            }

            RememberSendPaths(receipt.OperationId, target, plan.Paths);
            AppLog.InfoWithId(
                "transfer/send",
                receipt.OperationId ?? "无",
                "发送文件：device={Device}，文件 {FileCount} 个",
                target,
                plan.Paths.Count);
            StatusMessage = $"已开始发送 {plan.Paths.Count} 个文件";
            // 刚创建的任务还在等对端接手，这里不能切互传发现（会把任务直接取消）。
            await RefreshAsync(refreshDiscovery: false).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            AppLog.Error($"发送文件失败（device={target}）", ex);
            StatusMessage = $"发送失败：{DescribeFailure(ex)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CancelAsync()
    {
        var client = _hc.Client;
        if (client is null || !_hc.IsConnected)
        {
            StatusMessage = _hc.LastError ?? _hc.StatusText;
            return;
        }

        var item = ActiveTransfer;
        if (item is null)
        {
            StatusMessage = "当前没有进行中的传输";
            return;
        }

        try
        {
            var operationId = string.IsNullOrWhiteSpace(item.OperationId) ? null : item.OperationId;
            var receipt = await client.CancelFileTransferAsync(operationId).ConfigureAwait(true);
            StatusMessage = receipt.Accepted
                ? "已请求取消当前传输"
                : $"取消失败：{DescribeReject(receipt.Reason)}";
            AppLog.InfoWithId("transfer/cancel", operationId ?? "全部", "取消传输");
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = $"取消失败：{DescribeFailure(ex)}";
        }
    }

    private async Task RespondAsync(bool accept)
    {
        var inbox = AppServices.TransferInbox;
        if (!await inbox.RespondAsync(accept).ConfigureAwait(true))
        {
            StatusMessage = inbox.StatusMessage;
            return;
        }

        StatusMessage = inbox.StatusMessage;
        await RefreshAsync().ConfigureAwait(true);
    }

    private async Task CancelReceiveAsync()
    {
        var inbox = AppServices.TransferInbox;
        await inbox.CancelReceiveAsync().ConfigureAwait(true);
        StatusMessage = inbox.StatusMessage;
        if (inbox.Pending is null)
        {
            await RefreshAsync().ConfigureAwait(true);
        }
    }

    /// <summary>记住本次发送的路径，失败记录里用它支持重发（原生回执没有 operationId 时按设备兜底）。</summary>
    private void RememberSendPaths(string? operationId, string deviceId, IReadOnlyList<string> paths)
    {
        if (!string.IsNullOrWhiteSpace(operationId))
        {
            _sendPathsByOperation[operationId] = paths;
        }

        _sendPathsByDevice[deviceId] = paths;
    }

    /// <summary>
    /// 发送入口在能力卡片（<see cref="DevicesViewModel"/>）时，由它把路径交过来：
    /// 不登记就只能看到「失败」而点不到「重发」，因为重发要的是本地文件路径。
    /// </summary>
    public void RememberSendRequest(string? operationId, string deviceId, IReadOnlyList<string> paths)
        => RememberSendPaths(operationId, deviceId, paths);

    private IReadOnlyList<string>? FindSendPaths(string operationId, string? deviceId)
    {
        if (_sendPathsByOperation.TryGetValue(operationId, out var byOperation))
        {
            return byOperation;
        }

        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return null;
        }

        var match = _sendPathsByDevice.Keys.FirstOrDefault(
            key => DeviceIdCodec.AreEquivalent(key, deviceId));
        return match is null ? null : _sendPathsByDevice[match];
    }

    /// <summary>重发一条失败发送记录（依赖记录里的原文件路径）。</summary>
    private async Task RetryAsync(TransferHistoryEntry entry)
    {
        var paths = entry.LocalPaths;
        if (paths.Count == 0)
        {
            StatusMessage = "该记录没有可重发的本地文件路径";
            return;
        }

        await SendFilesAsync(paths, entry.DeviceId).ConfigureAwait(true);
    }

    private void OnSessionStateChanged()
    {
        AppServices.Post(() =>
        {
            if (!_hc.IsConnected)
            {
                StatusMessage = _hc.LastError ?? _hc.StatusText;
                return;
            }

            if (Devices.Count == 0 && !IsBusy)
            {
                _ = RefreshAsync();
            }
        });
    }

    private void OnDevicesChanged(IReadOnlyList<InterconnectDevice> devices)
        => AppServices.Post(() => ApplyDevices(devices));

    private void OnProgress(TransferProgress progress) => AppServices.Post(() => ApplyProgress(progress));

    /// <summary>收件箱状态变化（待确认请求、接受 / 拒绝结果）后刷新卡片。</summary>
    private void OnInboxChanged()
    {
        OnPropertyChanged(nameof(Pending));
        OnPropertyChanged(nameof(HasPending));
        OnPropertyChanged(nameof(IncomingText));
        OnPropertyChanged(nameof(TransferStatusText));
    }

    private void ApplyDevices(IReadOnlyList<InterconnectDevice> devices)
    {
        var supported = devices.Where(d => d.Capabilities.FileTransfer).ToList();
        var preferred = SelectedDevice?.Id;

        Devices.Clear();
        foreach (var device in supported)
        {
            Devices.Add(device);
        }

        // 汇总页已经接管目标设备：只按它给的 id 还原，找不到就留空，不再自行挑一台。
        if (_followPageDevice)
        {
            SelectedDevice = _followedDeviceId is null
                ? null
                : Devices.FirstOrDefault(d => string.Equals(d.Id, _followedDeviceId, StringComparison.OrdinalIgnoreCase));
            OnPropertyChanged(nameof(TargetDeviceText));
            return;
        }

        SelectedDevice = (preferred is null ? null : Devices.FirstOrDefault(d => d.Id == preferred))
            ?? Devices.FirstOrDefault(d => d.IsOnline && d.Selected)
            ?? Devices.FirstOrDefault(d => d.IsOnline)
            ?? Devices.FirstOrDefault();

        OnPropertyChanged(nameof(TargetDeviceText));
    }

    /// <summary>按 deviceId 找设备名（原生事件里的 id 大小写 / 补零形式不一定和设备列表一致）。</summary>
    private string ResolveDeviceName(string? deviceId)
        => string.IsNullOrWhiteSpace(deviceId)
            ? string.Empty
            : Devices.FirstOrDefault(d => DeviceIdCodec.AreEquivalent(d.Id, deviceId))?.DisplayName ?? string.Empty;

    private void ApplySnapshot(FileTransferStatus? status, bool recordHistory = false)
    {
        if (status is null)
        {
            OnPropertyChanged(nameof(TransferStatusText));
            OnPropertyChanged(nameof(HasActiveTransfers));
            return;
        }

        foreach (var entry in status.Transfers)
        {
            ApplyProgress(ToProgress(entry), recordHistory);
        }

        OnPropertyChanged(nameof(TransferStatusText));
        OnPropertyChanged(nameof(HasActiveTransfers));
    }

    private void ApplyProgress(TransferProgress progress, bool recordHistory = true)
    {
        if (string.IsNullOrWhiteSpace(progress.OperationId))
        {
            return;
        }

        var item = Transfers.FirstOrDefault(t => t.OperationId == progress.OperationId);
        var previousStatus = item?.Status;

        // 「已完成」是终态：原生在收尾阶段（热点断开等）还会再来一条 failed，不能把已完成翻回失败。
        if (item is not null && IsSuccessStatus(previousStatus) && !IsSuccessStatus(progress.Status))
        {
            AppLog.Write($"忽略终态回退：op={progress.OperationId} {previousStatus} → {progress.Status}");
            return;
        }

        if (item is null)
        {
            Transfers.Insert(0, new TransferItem(progress));
            _startedAt.TryAdd(progress.OperationId, DateTimeOffset.Now);
        }
        else
        {
            item.Apply(progress);
        }

        // 只留失败记录：进行中的显示在卡片状态里，已完成 / 已取消不再落库或展示。
        if (recordHistory && IsFailureStatus(progress.Status))
        {
            RecordHistory(progress);
        }

        // 完成通知统一由 FileTransferInbox 推送（应用级常驻，不依赖本页是否打开）。

        // 等待确认的接收任务：事件里没有 arrived 时，用 waiting/pending 补一条待确认请求。
        // **必须同时看方向**：本端发起的发送任务也会停在 waiting（等对端接手），只看状态的话
        // 发送方自己会弹出「xxx 请求发送 N 个文件」，点接受必然失败（该任务没有接收参数），
        // 界面上就是「文件传给了自己」。方向由判定统一收口，见 TransferIncomingPolicy。
        if (TransferIncomingPolicy.IsIncomingWaiting(progress))
        {
            AppServices.TransferInbox.Adopt(
                progress.OperationId,
                progress.DeviceId,
                progress.FileName,
                progress.FileCount ?? 0,
                notify: true);
        }

        OnPropertyChanged(nameof(TransferStatusText));
        OnPropertyChanged(nameof(HasActiveTransfers));
    }

    private static TransferProgress ToProgress(FileTransferItem item)
        => new()
        {
            OperationId = item.OperationId,
            DeviceId = item.DeviceId,
            Direction = item.Direction ?? "send",
            Status = item.Status,
            Progress = item.Progress,
            CurrentSize = item.CurrentSize,
            TotalSize = item.TotalSize,
            FileCount = item.FileCount,
            FileName = item.FileName,
            FileType = item.FileType,
            Error = item.Message,
        };

    private void StartPolling()
    {
        var dispatcher = AppServices.Dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        _pollTimer = dispatcher.CreateTimer();
        _pollTimer.Interval = TimeSpan.FromSeconds(1);
        _pollTimer.IsRepeating = true;
        _pollTimer.Tick += OnPollTick;
        _pollTimer.Start();
    }

    private void StopPolling()
    {
        if (_pollTimer is null)
        {
            return;
        }

        _pollTimer.Stop();
        _pollTimer.Tick -= OnPollTick;
        _pollTimer = null;
    }

    private void OnPollTick(object? sender, EventArgs args)
    {
        var client = _hc.Client;
        if (client is null || !_hc.IsConnected || IsBusy || !Transfers.Any(item => item.IsActive))
        {
            return;
        }

        _ = PollAsync(client);
    }

    private async Task PollAsync(InterconnectClient client)
    {
        try
        {
            var status = await client.GetFileTransferStatusAsync().ConfigureAwait(true);
            ApplySnapshot(status);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            // 轮询失败不打断页面，下一次 Tick 会重试
            _ = ex;
        }
    }

    private static bool IsFailureStatus(string? status)
        => status?.Trim().ToLowerInvariant() is "failed" or "rejected" or "timeout";

    private static bool IsSuccessStatus(string? status)
        => status?.Trim().ToLowerInvariant() is "completed" or "done" or "success";

    /// <summary>失败原因；原生不给 error 时补一句说明，记录里不留没有解释的「失败」。</summary>
    private static string? DescribeError(TransferProgress progress)
    {
        if (progress.Status?.Trim().ToLowerInvariant() is not ("failed" or "rejected" or "timeout")
            && string.IsNullOrWhiteSpace(progress.Error)
            && string.IsNullOrWhiteSpace(progress.Message))
        {
            return null;
        }

        return TransferFailureText.Describe(
            progress.Error ?? progress.Message,
            progress.CurrentSize ?? 0,
            progress.TotalSize ?? 0);
    }

    /// <summary>
    /// 把失败任务写进当前运行期的记录列表；同一 operationId 只写一次。
    /// <para>
    /// 例外是<b>失败原因变清楚了</b>：宿主的 <c>taskStateChanged{state:6}</c> 事件不带错误码，
    /// 紧接着的 <c>task.status.get</c> 快照才有 <c>statuses[].error</c>（实测 404 = 通道没建起来）。
    /// 若先到的是事件，记录会停在「原生未说明失败原因」并且因为「同一 op 只写一次」永远不再刷新，
    /// 所以这里允许用后到的真实原因原地替换那一条。
    /// </para>
    /// </summary>
    private void RecordHistory(TransferProgress progress)
    {
        var operationId = progress.OperationId ?? string.Empty;
        if (string.IsNullOrWhiteSpace(operationId))
        {
            return;
        }

        var existing = History.FirstOrDefault(entry => entry.OperationId == operationId);

        // 界面文案已经翻译过了，原始错误码只留在这里——排障按码搜日志时还要用。
        AppLog.Write(
            $"传输失败：op={operationId} device={progress.DeviceId ?? "无"} " +
            $"status={progress.Status} error={progress.Error ?? progress.Message ?? "无"} " +
            $"{progress.CurrentSize ?? 0}/{progress.TotalSize ?? 0} 字节");

        var entry = BuildHistoryEntry(progress, operationId);

        if (existing is not null)
        {
            // 原生会把失败任务留在状态快照里：已记录的任务不再重复添加，
            // 但如果原来是「没说原因」而这次带了真原因，就把那条换成新的（位置不变）。
            if (IsUninformative(existing.Error) && !IsUninformative(entry.Error))
            {
                var index = History.IndexOf(existing);
                History[index] = entry;
                AppLog.Write($"传输失败原因已补全：op={operationId} {existing.Error ?? "无"} → {entry.Error}");
            }

            return;
        }

        History.Insert(0, entry);
        while (History.Count > HistoryDisplayLimit)
        {
            History.RemoveAt(History.Count - 1);
        }

        OnPropertyChanged(nameof(HasHistory));
        OnPropertyChanged(nameof(HistorySummaryText));
    }

    private TransferHistoryEntry BuildHistoryEntry(TransferProgress progress, string operationId)
    {
        var startedAt = _startedAt.TryGetValue(operationId, out var at) ? at : DateTimeOffset.Now;
        var deviceName = ResolveDeviceName(progress.DeviceId);
        var sendPaths = progress.Direction?.ToLowerInvariant() is "receive"
            ? null
            : FindSendPaths(operationId, progress.DeviceId);

        return new TransferHistoryEntry
        {
            Direction = progress.Direction ?? "send",
            OperationId = operationId,
            DeviceId = progress.DeviceId ?? string.Empty,
            DeviceName = deviceName,
            FileName = progress.FileName ?? string.Empty,
            FileCount = progress.FileCount ?? 0,
            TotalSize = progress.TotalSize ?? 0,
            Status = progress.Status,
            Error = DescribeError(progress),
            LocalFilePaths = sendPaths is null ? string.Empty : string.Join('\n', sendPaths),
            StartedAt = startedAt,
            UpdatedAt = DateTimeOffset.Now,
            RetryCommand = RetryCommand,
        };
    }

    /// <summary>没有信息量的失败原因：占位文案（原生只给状态、没给码时用）。</summary>
    private static bool IsUninformative(string? reason)
        => string.IsNullOrWhiteSpace(reason)
            || reason == TransferFailureText.Unknown
            || reason == "传输失败";

    private Task ClearHistoryAsync()
    {
        History.Clear();
        StatusMessage = "已清除传输记录";
        OnPropertyChanged(nameof(HasHistory));
        OnPropertyChanged(nameof(HistorySummaryText));
        return Task.CompletedTask;
    }

    private static string DescribeReject(string? reason)
    {
        if (!string.IsNullOrWhiteSpace(reason)
            && reason.StartsWith("Invalid deviceId format", StringComparison.OrdinalIgnoreCase))
        {
            return "设备 ID 格式不被原生宿主接受";
        }

        return reason switch
        {
            "FILE_TRANSFER_DEVICE_BUSY" => "目标设备正在传输，请等当前任务结束",
            "Device not found or unavailable" => "目标设备不在线或不可用",
            "No valid file paths provided" => "没有可发送的有效文件",
            null or "" => "原生宿主未说明原因",
            _ => $"原生未受理：{reason}",
        };
    }

    private string DescribeFailure(Exception ex)
    {
        if (ex is TransferRequestException request)
        {
            return request.Reason switch
            {
                "missing_device_id" => "未选择目标设备",
                "empty_file_paths" => "没有选择任何文件",
                "invalid_file_path" => "文件路径无效（需要绝对路径且指向普通文件）",
                "unsupported_filename" => "文件名包含不支持的字符",
                "folder_not_supported" => "不支持发送文件夹",
                "file_not_found" => "文件不存在或不可读",
                _ => request.Message,
            };
        }

        if (ex is InterconnectException interconnect)
        {
            return interconnect.Code switch
            {
                InterconnectErrors.MethodNotFound => $"{_hc.BackendDisplayName}不支持该操作（{interconnect.Code}）",
                InterconnectErrors.NativeHostNotFound => $"未找到{_hc.BackendDisplayName}宿主（{_hc.HostExecutableName}）",
                InterconnectErrors.NativeHostNotReady => $"{_hc.BackendDisplayName}宿主未连接或已断开",
                InterconnectErrors.NativeRpcDisconnected => $"与{_hc.BackendDisplayName}宿主的连接已断开",
                InterconnectErrors.NativeRpcTimeout => $"调用{_hc.BackendDisplayName}宿主超时",
                _ => interconnect.Message,
            };
        }

        return ex.Message;
    }

    private void ShowError(Exception ex) => StatusMessage = ex.Message;
}
