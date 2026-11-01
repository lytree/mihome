using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using System.Windows.Input;
using MiHome.HyperConnect.Mvvm;
using MiHome.HyperConnect.Services;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;

namespace MiHome.HyperConnect.ViewModels;

/// <summary>一条传输进度（UI 列表项）。</summary>
public sealed class TransferItem : ObservableObject
{
    private TransferProgress _progress;

    public TransferItem(TransferProgress progress)
    {
        _progress = progress;
    }

    public string OperationId => _progress.OperationId ?? _progress.NativeTaskId ?? "unknown";

    public string Direction => _progress.Direction == "send" ? "发送" : "接收";

    public string DeviceId => _progress.DeviceId ?? string.Empty;

    /// <summary>文件名（多文件时带数量）；原生不提供时为空。</summary>
    public string TitleText => _progress.TitleText;

    public string StatusText => _progress.Status switch
    {
        "running" => "传输中",
        "completed" => "已完成",
        "failed" => "失败",
        "cancelled" => "已取消",
        "rejected" => "已拒绝",
        "waiting" => "等待确认",
        _ => _progress.Status,
    };

    /// <summary>失败原因（原生 <c>error</c> / 状态表里的 <c>message</c>）。</summary>
    public string ErrorText => _progress.Error ?? _progress.Message ?? string.Empty;

    public bool HasError => !string.IsNullOrEmpty(ErrorText);

    public double Percent => _progress.Percent;

    public string SizeText => _progress.SizeText;

    public bool IsActive => _progress.Status is "running" or "waiting";

    public TransferProgress Progress => _progress;

    public void Update(TransferProgress progress)
    {
        _progress = progress;
        OnPropertyChanged(nameof(OperationId));
        OnPropertyChanged(nameof(Direction));
        OnPropertyChanged(nameof(DeviceId));
        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasError));
    }
}

/// <summary>文件互传页：传输状态、发送文件、取消、处理到达的传输。</summary>
public sealed class TransfersViewModel : ObservableObject
{
    private readonly InterconnectSession _session = AppServices.Session;

    private string _statusMessage = "就绪";
    private bool _isBusy;
    private FileTransferStatus? _fileTransferStatus;
    private PendingTransfer? _pending;
    private string _incomingText = string.Empty;
    private InterconnectDevice? _selectedDevice;

    public TransfersViewModel()
    {
        Transfers = [];
        Devices = [];
        _session.EventReceived += OnEvent;

        RefreshCommand = TrackAsync(RefreshAsync, () => !IsBusy, ShowError);
        CancelCommand = TrackAsync(CancelAsync, () => IsBusy || Transfers.Any(t => t.IsActive), ShowError);
        AcceptCommand = TrackAsync(() => RespondAsync(accept: true), () => Pending is not null, ShowError);
        RejectCommand = TrackAsync(() => RespondAsync(accept: false), () => Pending is not null, ShowError);
        CancelReceiveCommand = TrackAsync(CancelReceiveAsync, () => Pending is not null, ShowError);
    }

    public ObservableCollection<TransferItem> Transfers { get; }

    /// <summary>可接收文件的目标设备（小米互传页自己的设备选择器）。</summary>
    public ObservableCollection<InterconnectDevice> Devices { get; }

    public InterconnectDevice? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (!SetProperty(ref _selectedDevice, value) || value is null)
            {
                return;
            }

            AppServices.Settings.RememberedDeviceId = value.Id;
            OnPropertyChanged(nameof(TargetDeviceText));
        }
    }

    public string TargetDeviceText => SelectedDevice is null
        ? "未选择目标设备"
        : $"{SelectedDevice.DisplayName} · {(SelectedDevice.Online ? "在线" : "离线")}";

    // ---------------------------------------------------------------- 小米互传设置（对齐电脑管家「接收范围 / 文件保存位置」）

    /// <summary>接收范围：0 仅同账号设备 / 1 附近所有设备。</summary>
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

    /// <summary>保存接收目录：本地设置 + 原生 <c>fileTransferSaveDirectory</c>。</summary>
    public async Task SetSaveDirectoryAsync(string path)
    {
        AppServices.Settings.TransferSaveDirectory = path;
        OnPropertyChanged(nameof(SaveDirectoryText));

        var client = _session.Client;
        if (client is null)
        {
            return;
        }

        try
        {
            await client.SetFeatureSettingAsync("fileTransferSaveDirectory", JsonValue.Create(path)).ConfigureAwait(true);
            StatusMessage = $"接收目录已保存：{path}";
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    public FileTransferStatus? FileTransferStatus
    {
        get => _fileTransferStatus;
        private set
        {
            if (SetProperty(ref _fileTransferStatus, value))
            {
                OnPropertyChanged(nameof(TransferStatusText));
            }
        }
    }

    public string TransferStatusText
    {
        get
        {
            var status = FileTransferStatus;
            if (status is null)
            {
                return "未知";
            }

            var text = status.EffectiveStatus switch
            {
                "" or "idle" => "空闲",
                "running" => "传输中",
                "waiting" => "等待确认",
                "completed" => "已完成",
                "failed" => "失败",
                "cancelled" => "已取消",
                "rejected" => "已拒绝",
                var other => other,
            };

            var count = status.Count ?? status.Transfers?.Count ?? 0;
            return count > 0 ? $"{text}（{count} 条）" : text;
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

    /// <summary>页面卸载时解绑会话事件，避免重复订阅。</summary>
    public void Detach() => _session.EventReceived -= OnEvent;

    /// <summary>把页面级错误（例如文件选择器失败）显示到状态栏。</summary>
    public void ReportError(Exception exception) => StatusMessage = exception.Message;

    /// <summary>供页面选择器流程显示中间状态。</summary>
    public void ReportStatus(string message) => StatusMessage = message;

    public async Task RefreshAsync()
    {
        var client = _session.Client;
        if (client is null)
        {
            StatusMessage = "尚未连接互联服务";
            return;
        }

        IsBusy = true;
        try
        {
            var devices = await client.ListDevicesAsync().ConfigureAwait(true);
            Devices.Clear();
            foreach (var device in devices.Where(d => d.Capabilities.FileTransfer))
            {
                Devices.Add(device);
            }

            var preferred = SelectedDevice?.Id ?? AppServices.Settings.RememberedDeviceId;
            SelectedDevice = Devices.FirstOrDefault(d => d.Id == preferred)
                ?? Devices.FirstOrDefault(d => d.Selected)
                ?? Devices.FirstOrDefault();

            FileTransferStatus = await client.GetFileTransferStatusAsync().ConfigureAwait(true);
            SyncFromStatus();

            // 原生 1.2.0.34 没实现 refreshFileTransferDiscovery（-32601），这里用兼容入口区分提示
            var discovery = await client.TryRefreshFileTransferDiscoveryAsync().ConfigureAwait(true);
            StatusMessage = discovery switch
            {
                null when FileTransferStatus is null => "多次调用原生宿主未返回传输状态",
                null => "已读取传输状态；原生宿主不支持刷新设备发现",
                { Accepted: true } => "已刷新设备发现",
                _ => "刷新设备发现失败",
            };
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>发送文件（路径来自系统的文件选择器）。</summary>
    public async Task SendFilesAsync(IReadOnlyList<string> filePaths, string? deviceId = null)
    {
        var client = _session.Client;
        if (client is null)
        {
            StatusMessage = "尚未连接互联服务";
            return;
        }

        var target = deviceId ?? SelectedDevice?.Id ?? AppServices.Settings.RememberedDeviceId;
        if (string.IsNullOrEmpty(target))
        {
            StatusMessage = "请先选择一台目标设备";
            return;
        }

        IsBusy = true;
        try
        {
            var result = await client.SendFileTransferAsync(target, filePaths).ConfigureAwait(true);
            StatusMessage = result switch
            {
                { Accepted: true } => $"已开始发送 {filePaths.Count} 个文件",
                { Reason: InterconnectClient.FileTransferDeviceBusy } => "设备正忙于其他传输",
                _ => $"发送失败：{result?.Reason ?? "未知原因"}",
            };
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CancelAsync()
    {
        var client = _session.Client;
        if (client is null)
        {
            return;
        }

        var operationId = Transfers.LastOrDefault(t => t.IsActive)?.OperationId;
        try
        {
            var payload = new JsonObject();
            if (operationId is not null)
            {
                payload["operationId"] = operationId;
            }

            var result = await client.CancelFileTransferAsync(payload).ConfigureAwait(true);
            StatusMessage = result is { Accepted: true } ? "已请求取消当前传输" : $"取消失败：{result?.Reason ?? "未知原因"}";
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private async Task RespondAsync(bool accept)
    {
        var client = _session.Client;
        var pending = Pending;
        if (client is null || pending is null)
        {
            return;
        }

        try
        {
            // 原生只认 accept（传 accepted 会被拒），所以走强类型重载而不是手拼 payload
            var result = await client
                .RespondToTransferAsync(pending.OperationId, accept, pending.DeviceId)
                .ConfigureAwait(true);

            if (result is not { Accepted: true })
            {
                StatusMessage = $"{(accept ? "接受" : "拒绝")}失败：{result?.Reason ?? "未知原因"}";
                return;
            }

            StatusMessage = accept ? "已接受传输" : "已拒绝传输";
            Pending = null;
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private async Task CancelReceiveAsync()
    {
        var client = _session.Client;
        var pending = Pending;
        if (client is null || pending is null)
        {
            return;
        }

        try
        {
            var result = await client.CancelReceiveTransferAsync(new JsonObject
            {
                ["operationId"] = pending.OperationId,
                ["deviceId"] = pending.DeviceId,
            }).ConfigureAwait(true);

            if (result is not { Accepted: true })
            {
                StatusMessage = $"取消接收失败：{result?.Reason ?? "未知原因"}";
                return;
            }

            StatusMessage = "已取消接收";
            Pending = null;
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private void OnEvent(string topic, JsonNode? payload)
    {
        if (topic == InterconnectEvents.TransferProgress)
        {
            AppServices.Post(() => ApplyProgress(FileTransferCodec.DecodeProgress(payload), notifyCompleted: true));
            return;
        }

        if (topic == InterconnectEvents.TransferArrived)
        {
            AppServices.Post(() => ApplyArrival(FileTransferCodec.DecodeArrival(payload)));
            return;
        }

        if (topic is InterconnectEvents.TransferHotspotConfirmRequired or InterconnectEvents.TransferHotspotConnectResult)
        {
            AppServices.Post(() => ApplyHotspot(topic, FileTransferCodec.DecodeHotspot(payload)));
        }
    }

    /// <summary>把 <c>getFileTransferStatus</c> 的 <c>transfers[]</c> 并入列表（刷新/首次进入时用）。</summary>
    private void SyncFromStatus()
    {
        var items = FileTransferStatus?.Transfers;
        if (items is null)
        {
            return;
        }

        foreach (var entry in items)
        {
            if (string.IsNullOrEmpty(entry.OperationId))
            {
                continue;
            }

            ApplyProgress(
                new TransferProgress
                {
                    OperationId = entry.OperationId,
                    DeviceId = entry.DeviceId,
                    Direction = string.IsNullOrEmpty(entry.Direction) ? "send" : entry.Direction!,
                    Status = entry.Status ?? "idle",
                    CurrentSize = entry.CurrentSize,
                    TotalSize = entry.TotalSize,
                    Progress = entry.Progress,
                    FileCount = entry.FileCount,
                    FileType = entry.FileType,
                    Error = entry.Message,
                    Message = entry.Message,
                },
                notifyCompleted: false);
        }
    }

    private void ApplyProgress(TransferProgress? raw, bool notifyCompleted)
    {
        if (raw is null)
        {
            return;
        }

        var normalized = _session.Progress.Normalize(raw);
        var item = Find(normalized);
        if (item is not null)
        {
            item.Update(normalized);
        }
        else
        {
            Transfers.Insert(0, new TransferItem(normalized));
        }

        if (notifyCompleted && normalized.Status == "completed")
        {
            AppServices.Notifications.ShowTransferCompleted(
                normalized.DeviceId ?? "设备", normalized.FileName, normalized.TotalSize ?? 0);
        }
    }

    private void ApplyArrival(TransferArrival? arrival)
    {
        if (arrival is null)
        {
            return;
        }

        _session.Progress.TrackDevice(arrival.OperationId, arrival.DeviceId);

        var fileCount = Math.Max(arrival.FileCount, 1);
        Pending = new PendingTransfer(arrival.OperationId!, arrival.DeviceId ?? string.Empty, fileCount);

        var names = arrival.FileNamesText;
        IncomingText = names.Length == 0
            ? $"{arrival.DeviceId ?? "设备"} 请求发送 {fileCount} 个文件"
            : $"{arrival.DeviceId ?? "设备"} 请求发送 {fileCount} 个文件：{names}";

        StatusMessage = "有新的传输请求待确认";
        AppServices.Notifications.ShowTransferArrived(arrival.DeviceId ?? "设备", fileCount);
    }

    private void ApplyHotspot(string topic, HotspotTransferEvent? hotspot)
    {
        if (hotspot is null)
        {
            return;
        }

        var (canonicalId, deviceId) = _session.Progress.NormalizeHotspot(hotspot.OperationId, hotspot.DeviceId, hotspot.Role);
        var normalized = hotspot with { OperationId = canonicalId, DeviceId = deviceId };

        if (topic == InterconnectEvents.TransferHotspotConfirmRequired)
        {
            _session.Progress.TrackDevice(canonicalId, deviceId);

            // 原生提示"需要确认热点"时先挂一条 running/0% 的进度，否则 UI 会停在等待态
            ApplyProgress(FileTransferCodec.ComposeHotspotPending(normalized), notifyCompleted: false);
            StatusMessage = "需要确认热点连接以继续传输";
            return;
        }

        // role=send 且 success=false：额外合成一条 failed 进度，避免 UI 一直显示"传输中"
        var failed = FileTransferCodec.ComposeHotspotFailure(normalized);
        if (failed is not null)
        {
            ApplyProgress(failed, notifyCompleted: false);
            StatusMessage = $"热点连接失败：{hotspot.Error ?? "未知原因"}，传输已中止";
        }
        else if (hotspot.Success == true)
        {
            StatusMessage = "热点连接成功，继续传输";
        }
    }

    private TransferItem? Find(TransferProgress progress)
    {
        var id = progress.OperationId ?? progress.NativeTaskId;
        if (id is null)
        {
            return null;
        }

        return Transfers.FirstOrDefault(t => t.OperationId == id);
    }

    private void ShowError(Exception ex) => StatusMessage = ex.Message;

    /// <summary>待确认的接收请求。</summary>
    public sealed record PendingTransfer(string OperationId, string DeviceId, int FileCount);
}
