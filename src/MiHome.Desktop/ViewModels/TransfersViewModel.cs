using System.Collections.ObjectModel;
using System.Windows.Input;
using Microsoft.UI.Dispatching;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;

namespace MiHome.Desktop.ViewModels;

/// <summary>一条传输任务（UI 列表项，数据来自 HC <c>transferProgress</c> / <c>getFileTransferStatus</c>）。</summary>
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

    public string ErrorText => _progress.Error ?? string.Empty;

    public bool HasError => !string.IsNullOrEmpty(ErrorText);

    /// <summary>UI 的 ProgressBar 用 0-100（HC 模型的 Percent 是 0-1）。</summary>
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

/// <summary>待确认的接收请求（HC <c>transferArrived</c>）。</summary>
public sealed record PendingTransfer(string OperationId, string? DeviceId, int FileCount, string? FileName);

/// <summary>
/// 文件互传页（HC 主口径）：发送（选择器 / 拖拽）、接收确认、取消、进度与传输列表。
/// <para>
/// 全部走 HyperConnect：发送 = <c>sendFileTransfer{deviceId,filePaths}</c>、状态 = <c>getFileTransferStatus</c>、
/// 确认 = <c>respondToTransfer{accept}</c>、取消 = <c>cancelFileTransfer</c> / <c>cancelReceiveTransfer</c>。
/// 进度语义由 <see cref="TransferProgressNormalizer"/> 统一（deviceId / totalSize / operationId 归一化）。
/// </para>
/// </summary>
public sealed class TransfersViewModel : ObservableObject
{
    private readonly InterconnectSession _hc = AppServices.Interconnect;

    private string _statusMessage = "就绪";
    private bool _isBusy;
    private PendingTransfer? _pending;
    private string _incomingText = string.Empty;
    private InterconnectDevice? _selectedDevice;
    private DispatcherQueueTimer? _pollTimer;
    private readonly HashSet<string> _notifiedCompleted = new(StringComparer.Ordinal);

    public TransfersViewModel()
    {
        Transfers = [];
        Devices = [];
        _hc.TransferProgressReceived += OnProgress;
        _hc.TransferArrived += OnArrival;
        _hc.FileTransferDevicesChanged += OnDevicesChanged;
        _hc.StateChanged += OnSessionStateChanged;

        RefreshCommand = TrackAsync(RefreshAsync, () => !IsBusy, ShowError);
        CancelCommand = TrackAsync(CancelAsync, () => !IsBusy, ShowError);
        AcceptCommand = TrackAsync(() => RespondAsync(accept: true), () => Pending is not null, ShowError);
        RejectCommand = TrackAsync(() => RespondAsync(accept: false), () => Pending is not null, ShowError);
        CancelReceiveCommand = TrackAsync(CancelReceiveAsync, () => Pending is not null, ShowError);

        StartPolling();
    }

    public ObservableCollection<TransferItem> Transfers { get; }

    /// <summary>可互传的目标设备（HC 能力位 <c>fileTransfer</c>）。</summary>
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

    /// <summary>保存接收目录：本地设置 + HC <c>setFeatureSetting{fileTransferSaveDirectory}</c>。</summary>
    public async Task SetSaveDirectoryAsync(string path)
    {
        AppServices.Settings.TransferSaveDirectory = path;
        OnPropertyChanged(nameof(SaveDirectoryText));

        var client = _hc.Client;
        if (client is null)
        {
            StatusMessage = _hc.LastError ?? "尚未连接 HyperConnect 原生宿主，接收目录只保存在本机设置";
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

    public PendingTransfer? Pending
    {
        get => _pending;
        private set
        {
            if (SetProperty(ref _pending, value))
            {
                OnPropertyChanged(nameof(HasPending));
            }
        }
    }

    public bool HasPending => Pending is not null;

    public string IncomingText
    {
        get => _incomingText;
        private set => SetProperty(ref _incomingText, value);
    }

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

    public ICommand RefreshCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand AcceptCommand { get; }

    public ICommand RejectCommand { get; }

    public ICommand CancelReceiveCommand { get; }

    public void Detach()
    {
        _hc.TransferProgressReceived -= OnProgress;
        _hc.TransferArrived -= OnArrival;
        _hc.FileTransferDevicesChanged -= OnDevicesChanged;
        _hc.StateChanged -= OnSessionStateChanged;
        StopPolling();
    }

    public void ReportError(Exception exception) => StatusMessage = exception.Message;

    public void ReportStatus(string message) => StatusMessage = message;

    public async Task RefreshAsync()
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
            var devices = await client.ListFileTransferDevicesAsync().ConfigureAwait(true);
            ApplyDevices(devices);

            var status = await client.GetFileTransferStatusAsync().ConfigureAwait(true);
            ApplySnapshot(status);

            StatusMessage = Devices.Count == 0
                ? "未发现可互传设备，请确认两台设备在同一网络且已开启小米互传"
                : $"已发现 {Devices.Count} 台可互传设备";
            AppLog.Write($"HC 互传页刷新：设备 {Devices.Count} 台，任务 {Transfers.Count} 条");
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            AppLog.Error("刷新 HC 互传页失败", ex);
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

            AppLog.Write(
                $"HC 发送文件：device={target}，文件 {plan.Paths.Count} 个，operation={receipt.OperationId ?? "无"}");
            StatusMessage = $"已开始发送 {plan.Paths.Count} 个文件";
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            AppLog.Error($"HC 发送文件失败（device={target}）", ex);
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

        var item = Transfers.FirstOrDefault(t => t.IsActive);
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
            AppLog.Write($"HC 取消传输：operation={operationId ?? "全部"}");
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = $"取消失败：{DescribeFailure(ex)}";
        }
    }

    private async Task RespondAsync(bool accept)
    {
        var client = _hc.Client;
        var pending = Pending;
        if (client is null || pending is null)
        {
            return;
        }

        try
        {
            var receipt = await client.RespondToTransferAsync(
                pending.OperationId,
                accept,
                pending.DeviceId).ConfigureAwait(true);

            if (!receipt.Accepted)
            {
                StatusMessage = $"{(accept ? "接受" : "拒绝")}失败：{DescribeReject(receipt.Reason)}";
                return;
            }

            StatusMessage = accept ? "已接受传输" : "已拒绝传输";
            AppLog.Write($"{(accept ? "接受" : "拒绝")} HC 传输：operation={pending.OperationId}");
            Pending = null;
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = $"{(accept ? "接受" : "拒绝")}失败：{DescribeFailure(ex)}";
        }
    }

    private async Task CancelReceiveAsync()
    {
        var client = _hc.Client;
        var pending = Pending;
        if (client is null || pending is null)
        {
            return;
        }

        try
        {
            var receipt = await client.CancelReceiveTransferAsync(
                pending.OperationId,
                pending.DeviceId).ConfigureAwait(true);
            StatusMessage = receipt.Accepted ? "已取消接收" : $"取消接收失败：{DescribeReject(receipt.Reason)}";
            Pending = null;
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            StatusMessage = $"取消接收失败：{DescribeFailure(ex)}";
        }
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

    private void OnArrival(TransferArrival arrival)
    {
        AppServices.Post(() =>
        {
            SetPending(arrival, notify: true);
            OnPropertyChanged(nameof(TransferStatusText));
        });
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

        SelectedDevice = (preferred is null ? null : Devices.FirstOrDefault(d => d.Id == preferred))
            ?? Devices.FirstOrDefault(d => d.IsOnline && d.Selected)
            ?? Devices.FirstOrDefault(d => d.IsOnline)
            ?? Devices.FirstOrDefault();

        OnPropertyChanged(nameof(TargetDeviceText));
    }

    private void ApplySnapshot(FileTransferStatus? status)
    {
        if (status is null)
        {
            OnPropertyChanged(nameof(TransferStatusText));
            return;
        }

        foreach (var entry in status.Transfers)
        {
            ApplyProgress(ToProgress(entry));
        }

        // 等待确认的接收任务也从状态快照里补一次（事件丢失时仍能弹出确认卡片）。
        var waiting = status.Transfers.FirstOrDefault(item =>
            item.Direction?.ToLowerInvariant() is "receive" &&
            item.Status?.ToLowerInvariant() is "waiting" or "pending");
        if (waiting is not null && Pending is null)
        {
            SetPending(
                new TransferArrival
                {
                    OperationId = waiting.OperationId ?? string.Empty,
                    DeviceId = waiting.DeviceId,
                    FileName = waiting.FileName,
                    FileCount = Math.Max(waiting.FileCount ?? 0, 1),
                },
                notify: false);
        }

        OnPropertyChanged(nameof(TransferStatusText));
    }

    private void ApplyProgress(TransferProgress progress)
    {
        if (string.IsNullOrWhiteSpace(progress.OperationId))
        {
            return;
        }

        var item = Transfers.FirstOrDefault(t => t.OperationId == progress.OperationId);
        if (item is null)
        {
            Transfers.Insert(0, new TransferItem(progress));
        }
        else
        {
            item.Apply(progress);
        }

        if (progress.Status?.ToLowerInvariant() is "completed" or "done" or "success"
            && _notifiedCompleted.Add(progress.OperationId))
        {
            var deviceName = Devices.FirstOrDefault(d => d.Id == progress.DeviceId)?.DisplayName;
            AppServices.Notifications.ShowTransferCompleted(
                deviceName ?? progress.DeviceId ?? string.Empty,
                progress.TitleText,
                progress.TotalSize ?? 0);
        }

        // 等确认的接收任务：事件里没有 arrived 时，用 running/waiting 的 receive 刷新待确认卡片。
        if (progress.Direction?.ToLowerInvariant() is "receive"
            && progress.Status?.ToLowerInvariant() is "waiting" or "pending")
        {
            SetPending(
                new TransferArrival
                {
                    OperationId = progress.OperationId ?? string.Empty,
                    DeviceId = progress.DeviceId,
                    FileName = progress.FileName,
                    FileCount = progress.FileCount ?? 0,
                },
                notify: true);
        }

        OnPropertyChanged(nameof(TransferStatusText));
    }

    private void SetPending(TransferArrival arrival, bool notify)
    {
        var next = new PendingTransfer(
            arrival.OperationId,
            arrival.DeviceId,
            Math.Max(arrival.FileCount, 1),
            arrival.FileName);

        if (Pending is { } current
            && string.Equals(current.OperationId, next.OperationId, StringComparison.Ordinal))
        {
            return;
        }

        Pending = next;
        AppLog.Write($"HC 收到互传请求：operation={next.OperationId}，文件 {next.FileCount} 个");

        var deviceName = Devices.FirstOrDefault(d => d.Id == arrival.DeviceId)?.DisplayName;
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            deviceName = string.IsNullOrWhiteSpace(arrival.DeviceId) ? "设备" : arrival.DeviceId;
        }
        IncomingText = string.IsNullOrWhiteSpace(arrival.FileName)
            ? $"{deviceName} 请求发送 {next.FileCount} 个文件"
            : $"{deviceName} 请求发送 {next.FileCount} 个文件：{arrival.FileNamesText}";
        StatusMessage = "有新的传输请求待确认";

        if (notify)
        {
            AppServices.Notifications.ShowTransferArrived(deviceName, next.FileCount);
        }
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

    private void OnPollTick(DispatcherQueueTimer sender, object args)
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

    private static string DescribeFailure(Exception ex)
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
                InterconnectErrors.MethodNotFound => $"原生宿主不支持该操作（{interconnect.Code}）",
                InterconnectErrors.NativeHostNotFound => "未找到 HyperConnect 原生宿主（MiPcContinuity.exe）",
                InterconnectErrors.NativeHostNotReady => "HyperConnect 原生宿主未连接或已断开",
                InterconnectErrors.NativeRpcDisconnected => "与 HyperConnect 原生宿主的连接已断开",
                InterconnectErrors.NativeRpcTimeout => "调用 HyperConnect 原生宿主超时",
                _ => interconnect.Message,
            };
        }

        return ex.Message;
    }

    private void ShowError(Exception ex) => StatusMessage = ex.Message;
}
