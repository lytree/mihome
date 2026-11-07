using System.Collections.ObjectModel;
using System.Text;
using System.Windows.Input;
using Microsoft.UI.Dispatching;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.MiDrop;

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
    /// <summary>HC 原生「小米互传」临时开关，理由见 <see cref="DevicesViewModel"/>。</summary>
    private static readonly bool HcFileTransferEnabled = false;

    private readonly InterconnectSession _hc = AppServices.Interconnect;

    private string _statusMessage = "就绪";
    private bool _isBusy;
    private PendingTransfer? _pending;
    private string _incomingText = string.Empty;
    private InterconnectDevice? _selectedDevice;
    private DispatcherQueueTimer? _pollTimer;
    private readonly HashSet<string> _notifiedCompleted = new(StringComparer.Ordinal);
    private readonly HashSet<string> _historyKeys = new(StringComparer.Ordinal);

    // ---- MiDrop 直连与历史 ----
    private static readonly string LocalUserId =
        "mihome-" + Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Environment.MachineName))
        )[..10].ToLowerInvariant();

    private CancellationTokenSource? _midropCancellation;
    private bool _isMiDropRunning;
    private bool _isMiDropBusy;
    private string _midropStatusText = "本机服务未启动";
    private string _midropTicketText = "尚未生成发送任务";
    private string _midropClipboardText = string.Empty;
    private string _midropReceiveText = string.Empty;
    private bool _hasMiDropProgress;
    private double _miDropProgressPercent;
    private string _miDropProgressTitle = string.Empty;
    private string _miDropProgressText = string.Empty;
    private bool _miDropSendActive;
    private bool _isMiDropReceiving;
    private MiDropSendTicket? _activeSend;
    private DateTimeOffset _activeSendStartedAt = DateTimeOffset.UtcNow;

    public TransfersViewModel()
    {
        Transfers = [];
        Devices = [];
        History = [];
        _hc.TransferProgressReceived += OnProgress;
        _hc.TransferArrived += OnArrival;
        _hc.FileTransferDevicesChanged += OnDevicesChanged;
        _hc.StateChanged += OnSessionStateChanged;

        RefreshCommand = TrackAsync(RefreshAsync, () => !IsBusy, ShowError);
        CancelCommand = TrackAsync(CancelAsync, () => !IsBusy, ShowError);
        AcceptCommand = TrackAsync(() => RespondAsync(accept: true), () => Pending is not null, ShowError);
        RejectCommand = TrackAsync(() => RespondAsync(accept: false), () => Pending is not null, ShowError);
        CancelReceiveCommand = TrackAsync(CancelReceiveAsync, () => Pending is not null, ShowError);

        ToggleMiDropCommand = TrackAsync(ToggleMiDropAsync, () => !IsMiDropBusy, ShowError);
        MiDropReceiveCommand = TrackAsync(MiDropReceiveAsync, () => !IsMiDropBusy, ShowError);
        MiDropSendClipboardCommand = TrackAsync(MiDropSendClipboardAsync, () => !IsMiDropBusy, ShowError);
        MiDropFetchClipboardCommand = TrackAsync(MiDropFetchClipboardAsync, () => !IsMiDropBusy, ShowError);
        CancelMiDropCommand = TrackAsync(CancelMiDropTransferAsync, () => IsMiDropTransferActive, ShowError);
        ClearHistoryCommand = TrackAsync(ClearHistoryAsync, () => History.Count > 0, ShowError);

        AppServices.MiDrop.ProgressChanged += OnMiDropSendProgress;

        StartPolling();
        _ = LoadHistoryAsync();
        _ = RestoreMiDropAsync();
    }

    public ObservableCollection<TransferItem> Transfers { get; }

    /// <summary>可互传的目标设备（HC 能力位 <c>fileTransfer</c>）。</summary>
    public ObservableCollection<InterconnectDevice> Devices { get; }

    /// <summary>传输历史（SQLite，最近 20 条）。</summary>
    public ObservableCollection<TransferHistoryEntry> History { get; }

    public string HistorySummaryText => History.Count == 0 ? "暂无历史记录" : $"最近 {History.Count} 条";

    // ---------------------------------------------------------------- MiDrop 直连

    /// <summary>本机 MiDrop 服务是否在监听。</summary>
    public bool IsMiDropRunning => _isMiDropRunning;

    public bool IsMiDropBusy => _isMiDropBusy;

    public string MiDropToggleText => _isMiDropRunning ? "停止本机服务" : "启动本机服务";

    /// <summary>本机服务状态 / 最近一次 MiDrop 操作结果。</summary>
    public string MiDropStatusText
    {
        get => _midropStatusText;
        private set => SetProperty(ref _midropStatusText, value);
    }

    /// <summary>本机剪贴板发布用的 user 标识（对端用这个值拉取）。</summary>
    public string MiDropLocalUserText => LocalUserId;

    /// <summary>最近一次生成的发送任务说明（user / task / 地址）。</summary>
    public string MiDropTicketText
    {
        get => _midropTicketText;
        private set => SetProperty(ref _midropTicketText, value);
    }

    public string MiDropClipboardText
    {
        get => _midropClipboardText;
        private set => SetProperty(ref _midropClipboardText, value);
    }

    public string MiDropReceiveText
    {
        get => _midropReceiveText;
        private set => SetProperty(ref _midropReceiveText, value);
    }

    /// <summary>MiDrop 对端地址（<c>host:port</c>）。</summary>
    public string MiDropPeerAddress
    {
        get => AppServices.Settings.MiDropPeerAddress;
        set
        {
            if (value == AppServices.Settings.MiDropPeerAddress)
            {
                return;
            }

            AppServices.Settings.MiDropPeerAddress = value;
            OnPropertyChanged();
        }
    }

    /// <summary>MiDrop 对端 user 标识。</summary>
    public string MiDropUser
    {
        get => AppServices.Settings.MiDropUser;
        set
        {
            if (value == AppServices.Settings.MiDropUser)
            {
                return;
            }

            AppServices.Settings.MiDropUser = value;
            OnPropertyChanged();
        }
    }

    /// <summary>MiDrop 对端 task 标识。</summary>
    public string MiDropTaskId
    {
        get => AppServices.Settings.MiDropTaskId;
        set
        {
            if (value == AppServices.Settings.MiDropTaskId)
            {
                return;
            }

            AppServices.Settings.MiDropTaskId = value;
            OnPropertyChanged();
        }
    }

    /// <summary>本机服务端口（10000 与官方客户端一致）。</summary>
    public string MiDropServerPortText
    {
        get => AppServices.Settings.MiDropServerPort.ToString();
        set
        {
            if (int.TryParse(value, out var port) && port is >= 1 and <= 65535)
            {
                AppServices.Settings.MiDropServerPort = port;
            }

            OnPropertyChanged();
        }
    }

    /// <summary>本机服务地址（启动后给对端用）。</summary>
    public string MiDropServerAddressText => _isMiDropRunning
        ? $"https://{MiDropService.LocalIPv4() ?? "127.0.0.1"}:{AppServices.MiDrop.Port}"
        : string.Empty;

    /// <summary>当前 MiDrop 收发是否在推进度（有传输时才显示进度条）。</summary>
    public bool HasMiDropProgress => _hasMiDropProgress;

    /// <summary>MiDrop 传输百分比（0–100），与 HC 的 <c>progress</c> 同一套语义。</summary>
    public double MiDropProgressPercent => _miDropProgressPercent;

    /// <summary>进度条上方的标题（文件名 / 文件数）。</summary>
    public string MiDropProgressTitle
    {
        get => _miDropProgressTitle;
        private set => SetProperty(ref _miDropProgressTitle, value);
    }

    /// <summary>进度条下方的收发字节与状态文案。</summary>
    public string MiDropProgressText
    {
        get => _miDropProgressText;
        private set => SetProperty(ref _miDropProgressText, value);
    }

    /// <summary>是否有一笔 MiDrop 收发正在进行（决定「取消传输」是否可点）。</summary>
    public bool IsMiDropTransferActive => _isMiDropReceiving || _miDropSendActive;

    /// <summary>进度区可见：有传输在进行，或刚结束还留着结果。</summary>
    public bool IsMiDropProgressVisible => _hasMiDropProgress || IsMiDropTransferActive;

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

    public ICommand ToggleMiDropCommand { get; }

    public ICommand MiDropReceiveCommand { get; }

    public ICommand MiDropSendClipboardCommand { get; }

    public ICommand MiDropFetchClipboardCommand { get; }

    /// <summary>取消当前 MiDrop 接收（CTS）或本机发送任务（服务端 CancelTask）。</summary>
    public ICommand CancelMiDropCommand { get; }

    public ICommand ClearHistoryCommand { get; }

    public void Detach()
    {
        AppServices.MiDrop.ProgressChanged -= OnMiDropSendProgress;
        _midropCancellation?.Cancel();
        _midropCancellation?.Dispose();
        _midropCancellation = null;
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
        // HC 原生「小米互传」暂时禁用，理由同 DevicesViewModel.SendFilesAsync。
        if (!HcFileTransferEnabled)
        {
            StatusMessage = "小米互传（HC）暂时停用，请用 MiDrop 直连接收/发送";
            AppLog.Warn($"HC 发送文件被拦截：{filePaths.Count} 个文件，原生传输暂时禁用");
            return;
        }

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
        PersistTerminalHistory(progress);
    }

    /// <summary>把 HC 传输的终态写进 SQLite；running 这类中间态不落盘。</summary>
    private void PersistTerminalHistory(TransferProgress progress)
    {
        var status = progress.Status?.ToLowerInvariant();
        if (status is not ("completed" or "done" or "success" or "failed" or "rejected" or "cancelled" or "canceled" or "timeout"))
        {
            return;
        }

        var operationId = progress.OperationId ?? string.Empty;
        if (!_historyKeys.Add($"{operationId}|{progress.FileName}|{status}"))
        {
            return;
        }

        _ = PersistHistoryAsync(
            "hc",
            progress.Direction ?? "send",
            operationId,
            progress.DeviceId,
            progress.FileName ?? progress.TitleText,
            progress.TotalSize ?? 0,
            status,
            status is "failed" ? progress.Error : null,
            DateTimeOffset.UtcNow);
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

    // ---------------------------------------------------------------- 传输历史

    private async Task LoadHistoryAsync()
    {
        try
        {
            var entries = await AppServices.TransferHistory.ListAsync(20).ConfigureAwait(false);
            AppServices.Post(() =>
            {
                History.Clear();
                foreach (var entry in entries)
                {
                    History.Add(entry);
                }

                OnPropertyChanged(nameof(HistorySummaryText));
            });
        }
        catch (Exception ex)
        {
            AppLog.Error("读取传输历史失败", ex);
        }
    }

    private async Task ClearHistoryAsync()
    {
        await AppServices.TransferHistory.ClearAsync().ConfigureAwait(true);
        History.Clear();
        OnPropertyChanged(nameof(HistorySummaryText));
        StatusMessage = "传输历史已清空";
    }

    private async Task PersistHistoryAsync(
        string channel,
        string direction,
        string operationId,
        string? deviceId,
        string? fileName,
        long totalSize,
        string status,
        string? error,
        DateTimeOffset startedAt)
    {
        try
        {
            await AppServices.TransferHistory
                .RecordAsync(channel, direction, operationId, deviceId, fileName, totalSize, status, error, startedAt)
                .ConfigureAwait(false);
            await LoadHistoryAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLog.Error("写入传输历史失败", ex);
        }
    }

    // ---------------------------------------------------------------- MiDrop 直连

    /// <summary>启动 / 停止本机 MiDrop HTTPS 服务，并记住用户的选择。</summary>
    private async Task ToggleMiDropAsync()
    {
        SetMiDropBusy(true);
        try
        {
            if (AppServices.MiDrop.IsRunning)
            {
                await AppServices.MiDrop.StopAsync().ConfigureAwait(true);
                AppServices.Settings.MiDropServerEnabled = false;
                UpdateMiDropState();
                MiDropStatusText = "本机服务已停止";
                MiDropReceiveText = string.Empty;
                AppLog.Write("MiDrop: 本机服务已停止");
                return;
            }

            var started = await AppServices.MiDrop.StartAsync(AppServices.Settings.MiDropServerPort).ConfigureAwait(true);
            AppServices.Settings.MiDropServerEnabled = started;
            UpdateMiDropState();
            MiDropStatusText = started
                ? $"正在监听 {MiDropServerAddressText}（HTTPS，自签证书）"
                : AppServices.MiDrop.LastError ?? "启动失败";
            AppLog.Write(started
                ? $"MiDrop: 本机服务已启动，{MiDropServerAddressText}，user={LocalUserId}"
                : $"MiDrop: 本机服务启动失败，{AppServices.MiDrop.LastError}");
        }
        finally
        {
            SetMiDropBusy(false);
        }
    }

    /// <summary>用界面里填的对端地址 / user / task 拉取一个任务。</summary>
    private async Task MiDropReceiveAsync()
    {
        var (host, port) = ParsePeer(MiDropPeerAddress);
        var user = MiDropUser.Trim();
        var task = MiDropTaskId.Trim();

        if (host is null)
        {
            MiDropStatusText = "对端地址格式应为 host:port（例如 192.168.1.5:10000）";
            return;
        }

        if (user.Length == 0 || task.Length == 0)
        {
            MiDropStatusText = "请填写对端 user 与 task";
            return;
        }

        _midropCancellation?.Cancel();
        _midropCancellation?.Dispose();
        _midropCancellation = new CancellationTokenSource();
        var token = _midropCancellation.Token;
        var started = DateTimeOffset.UtcNow;
        var operationId = $"midrop-{Guid.NewGuid():N}"[..24];

        SetMiDropBusy(true);
        _isMiDropReceiving = true;
        OnPropertyChanged(nameof(IsMiDropTransferActive));
        OnPropertyChanged(nameof(IsMiDropProgressVisible));
        MiDropReceiveText = "正在读取任务清单…";
        MiDropStatusText = $"正在从 {host}:{port} 接收任务 {task}";
        AppLog.Write($"MiDrop: 开始接收 {host}:{port} user={user} task={task}");
        try
        {
            var files = await AppServices.MiDrop
                .ListFilesAsync(host, port, user, task, deviceId: null, cancellationToken: token)
                .ConfigureAwait(true);
            var total = files.Sum(file => file.Size);
            MiDropReceiveText = $"共 {files.Count} 个文件，合计 {TransferHistoryEntry.FormatSize(total)}";
            AppLog.Write($"MiDrop: fileinfo 返回 {files.Count} 个文件，合计 {TransferHistoryEntry.FormatSize(total)}");
            UpdateMiDropProgress(true, 0, $"{files.Count} 个文件", $"等待接收 · 0 / {TransferHistoryEntry.FormatSize(total)}");

            var progress = new Progress<long>(bytes => AppServices.Post(() =>
            {
                var percent = total > 0 ? Math.Clamp(bytes * 100.0 / total, 0, 100) : 0;
                MiDropReceiveText = $"已接收 {TransferHistoryEntry.FormatSize(bytes)} / {TransferHistoryEntry.FormatSize(total)}";
                UpdateMiDropProgress(true, percent, $"{files.Count} 个文件", $"{MiDropReceiveText}（{percent:0}%）");
            }));

            var results = await AppServices.MiDrop
                .ReceiveAsync(host, port, user, task, deviceId: null, progress: progress, cancellationToken: token)
                .ConfigureAwait(true);
            var received = results.Sum(result => result.Size);
            MiDropReceiveText = "MD5 校验通过，任务已回执完成";
            MiDropStatusText = $"已接收 {results.Count} 个文件（{TransferHistoryEntry.FormatSize(received)}）到 {AppServices.Settings.EffectiveTransferSaveDirectory}";
            UpdateMiDropProgress(true, 100, $"{results.Count} 个文件", $"{TransferHistoryEntry.FormatSize(received)} · 已完成");
            if (_notifiedCompleted.Add(operationId))
            {
                AppServices.Notifications.ShowTransferCompleted(
                    $"{host}:{port}", $"{results.Count} 个文件", received);
            }

            foreach (var result in results)
            {
                AppLog.Write($"MiDrop: 已接收 {System.IO.Path.GetFileName(result.Path)}（{TransferHistoryEntry.FormatSize(result.Size)}）→ {result.Path}");
            }

            AppLog.Write($"MiDrop: 接收完成，共 {results.Count} 个文件 / {TransferHistoryEntry.FormatSize(received)}，目录 {AppServices.Settings.EffectiveTransferSaveDirectory}");
            await PersistHistoryAsync(
                "midrop", "receive", operationId, host, $"{results.Count} 个文件", received, "completed", null, started)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            MiDropStatusText = "接收已取消";
            MiDropReceiveText = string.Empty;
            UpdateMiDropProgress(false, 0, string.Empty, string.Empty);
            AppLog.Warn($"MiDrop: 接收已取消 user={user} task={task}");
            await PersistHistoryAsync(
                "midrop", "receive", operationId, host, task, 0, "cancelled", null, started).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException
                                       or InterconnectException or TimeoutException or InvalidOperationException)
        {
            MiDropStatusText = $"接收失败：{ex.Message}";
            MiDropReceiveText = string.Empty;
            UpdateMiDropProgress(false, 0, string.Empty, string.Empty);
            App.Current.Notify($"MiDrop 接收失败：{ex.Message}", error: true);
            AppLog.Error($"MiDrop 接收失败 user={user} task={task}", ex);
            await PersistHistoryAsync(
                "midrop", "receive", operationId, host, task, 0, "failed", ex.Message, started).ConfigureAwait(true);
        }
        finally
        {
            _isMiDropReceiving = false;
            OnPropertyChanged(nameof(IsMiDropTransferActive));
        OnPropertyChanged(nameof(IsMiDropProgressVisible));
            SetMiDropBusy(false);
        }
    }

    /// <summary>把本机剪贴板发布到本机 MiDrop 服务，供对端用 <see cref="MiDropLocalUserText"/> 拉取。</summary>
    private Task MiDropSendClipboardAsync()
    {
        if (!AppServices.MiDrop.IsRunning)
        {
            MiDropClipboardText = "请先启动本机 MiDrop 服务";
            return Task.CompletedTask;
        }

        var clip = MiDropClipboard.Read();
        if (clip is null)
        {
            MiDropClipboardText = "本机剪贴板里没有可转发的文本或图片";
            return Task.CompletedTask;
        }

        try
        {
            AppServices.MiDrop.PublishClipboard(LocalUserId, clip);
            MiDropClipboardText =
                $"已发布 {clip.Subtype}（{clip.Bytes.Length} 字节），对端用 user={LocalUserId} 拉取";
            AppLog.Write($"MiDrop: 已发布剪贴板 subtype={clip.Subtype} bytes={clip.Bytes.Length} user={LocalUserId}");
        }
        catch (InvalidOperationException ex)
        {
            MiDropClipboardText = ex.Message;
            AppLog.Error("MiDrop 发布剪贴板失败", ex);
        }

        return Task.CompletedTask;
    }

    /// <summary>从对端拉取剪贴板内容并写回本机剪贴板。</summary>
    private async Task MiDropFetchClipboardAsync()
    {
        var (host, port) = ParsePeer(MiDropPeerAddress);
        var user = MiDropUser.Trim();
        if (host is null || user.Length == 0)
        {
            MiDropClipboardText = "请填写有效的对端地址与 user";
            return;
        }

        SetMiDropBusy(true);
        AppLog.Write($"MiDrop: 开始拉取剪贴板 {host}:{port} user={user}");
        try
        {
            var clip = await AppServices.MiDrop.FetchClipboardAsync(host, port, user).ConfigureAwait(true);
            if (clip.Bytes.Length == 0)
            {
                MiDropClipboardText = "对端没有可用的剪贴板内容";
                AppLog.Warn($"MiDrop: 对端 {host}:{port} user={user} 没有剪贴板内容");
                return;
            }

            MiDropClipboardText = MiDropClipboard.Write(clip)
                ? $"已拉取 {clip.Subtype}（{clip.Bytes.Length} 字节）并写入本机剪贴板"
                : "已拉取，但该格式无法写入本机剪贴板（只支持文本与 DIB 位图）";
            AppLog.Write($"MiDrop: 已拉取剪贴板 subtype={clip.Subtype} bytes={clip.Bytes.Length}");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException
                                       or InterconnectException or TimeoutException or InvalidOperationException)
        {
            MiDropClipboardText = $"拉取失败：{ex.Message}";
            AppLog.Error($"MiDrop 拉取剪贴板失败 {host}:{port} user={user}", ex);
        }
        finally
        {
            SetMiDropBusy(false);
        }
    }

    /// <summary>把一批文件注册成本机发送任务（由界面选择文件后调用）。</summary>
    public async Task MiDropRegisterSendAsync(IReadOnlyList<string> filePaths)
    {
        if (filePaths.Count == 0)
        {
            MiDropStatusText = "没有选择任何文件";
            return;
        }

        if (!AppServices.MiDrop.IsRunning)
        {
            MiDropStatusText = "请先启动本机 MiDrop 服务";
            return;
        }

        try
        {
            var ticket = AppServices.MiDrop.RegisterSend(filePaths);
            _activeSend = ticket;
            _activeSendStartedAt = DateTimeOffset.UtcNow;
            MiDropTicketText =
                $"任务 {ticket.TaskId}（{ticket.FileCount} 个文件）\nuser={ticket.User}\n{ticket.Url}";
            MiDropStatusText = "已生成发送任务：把地址、user、task 告诉对端，由对端拉取";
            AppLog.Write($"MiDrop: 已注册发送任务 user={ticket.User} task={ticket.TaskId} 文件数={ticket.FileCount} 合计={TransferHistoryEntry.FormatSize(ticket.TotalSize)} url={ticket.Url}");
            await PersistHistoryAsync(
                "midrop", "send", ticket.TaskId, null, $"{ticket.FileCount} 个文件", ticket.TotalSize, "waiting", null, _activeSendStartedAt)
                .ConfigureAwait(true);
        }
        catch (InvalidOperationException ex)
        {
            MiDropStatusText = ex.Message;
            AppLog.Error("MiDrop 注册发送任务失败", ex);
        }
    }

    private void OnMiDropSendProgress(TransferProgress progress)
        => AppServices.Post(() => ApplyMiDropSendProgress(progress));

    /// <summary>
    /// 把本机发送端的状态（waiting / running / completed / failed / cancelled）套到界面与历史：
    /// 与 HC 的 <c>transferProgress</c> 完全同一条渲染路径。
    /// </summary>
    private void ApplyMiDropSendProgress(TransferProgress progress)
    {
        if (string.IsNullOrWhiteSpace(progress.OperationId))
        {
            return;
        }

        var status = progress.Status.Trim().ToLowerInvariant();
        if (status is "waiting" or "running" or "transferring" or "connecting")
        {
            _miDropSendActive = true;
            OnPropertyChanged(nameof(IsMiDropTransferActive));
        OnPropertyChanged(nameof(IsMiDropProgressVisible));
            UpdateMiDropProgress(
                visible: true,
                percent: progress.Percent * 100,
                title: progress.TitleText,
                text: $"{progress.SizeText}（{progress.Percent * 100:0}%）");
            MiDropStatusText = status == "waiting"
                ? $"发送任务已就绪，等待对端拉取（{progress.SizeText}）"
                : $"对端正在拉取（{progress.SizeText}）";
            return;
        }

        _miDropSendActive = false;
        OnPropertyChanged(nameof(IsMiDropTransferActive));
        OnPropertyChanged(nameof(IsMiDropProgressVisible));
        if (status is "completed" or "done" or "success")
        {
            UpdateMiDropProgress(true, 100, progress.TitleText, $"{progress.SizeText} · 已完成");
            MiDropStatusText = "对端已完成接收";
            if (_notifiedCompleted.Add(progress.OperationId))
            {
                AppServices.Notifications.ShowTransferCompleted(
                    "MiDrop 对端", progress.TitleText, progress.TotalSize ?? 0);
            }

            PersistMiDropTerminal(progress, "send", "completed", null);
            return;
        }

        if (status is "cancelled" or "canceled")
        {
            UpdateMiDropProgress(false, 0, string.Empty, string.Empty);
            MiDropStatusText = "发送任务已取消（对端后续请求会被拒绝）";
            PersistMiDropTerminal(progress, "send", "cancelled", null);
            return;
        }

        if (status is "failed" or "rejected" or "timeout")
        {
            UpdateMiDropProgress(false, 0, string.Empty, string.Empty);
            MiDropStatusText = $"发送失败：{progress.Error ?? "对端未完成接收"}";
            App.Current.Notify($"MiDrop 发送失败：{progress.Error ?? "对端未完成接收"}", error: true);
            PersistMiDropTerminal(progress, "send", status, progress.Error);
        }
    }

    /// <summary>取消当前 MiDrop 传输：接收走 CTS，发送走服务端 <c>CancelTask</c>。</summary>
    private Task CancelMiDropTransferAsync()
    {
        if (_isMiDropReceiving)
        {
            _midropCancellation?.Cancel();
            MiDropStatusText = "正在取消接收…";
            AppLog.Write("MiDrop: 用户取消接收");
            return Task.CompletedTask;
        }

        if (_activeSend is { } ticket && _miDropSendActive)
        {
            MiDropStatusText = AppServices.MiDrop.CancelSend(ticket.User, ticket.TaskId)
                ? "已取消发送任务"
                : "取消失败：任务已结束或本机服务未运行";
        }

        return Task.CompletedTask;
    }

    private void UpdateMiDropProgress(bool visible, double percent, string title, string text)
    {
        _hasMiDropProgress = visible;
        _miDropProgressPercent = Math.Clamp(percent, 0, 100);
        OnPropertyChanged(nameof(HasMiDropProgress));
        OnPropertyChanged(nameof(MiDropProgressPercent));
        OnPropertyChanged(nameof(IsMiDropProgressVisible));
        MiDropProgressTitle = title;
        MiDropProgressText = text;
    }

    private void PersistMiDropTerminal(TransferProgress progress, string direction, string status, string? error)
    {
        var operationId = progress.OperationId!;
        if (!_historyKeys.Add($"midrop|{operationId}|{progress.FileName}|{status}"))
        {
            return;
        }

        var started = string.Equals(operationId, _activeSend?.TaskId, StringComparison.Ordinal)
            ? _activeSendStartedAt
            : DateTimeOffset.UtcNow;
        _ = PersistHistoryAsync(
            "midrop",
            direction,
            operationId,
            progress.DeviceId,
            progress.FileName ?? progress.TitleText,
            progress.TotalSize ?? 0,
            status,
            error,
            started);
    }

    private async Task RestoreMiDropAsync()
    {
        if (!AppServices.Settings.MiDropServerEnabled)
        {
            return;
        }

        var started = await AppServices.MiDrop.StartAsync(AppServices.Settings.MiDropServerPort).ConfigureAwait(false);
        AppLog.Write(started
            ? $"MiDrop: 已按上次的开关自动启动，端口 {AppServices.Settings.MiDropServerPort}"
            : $"MiDrop: 自动启动失败，{AppServices.MiDrop.LastError}");
        AppServices.Post(() =>
        {
            UpdateMiDropState();
            MiDropStatusText = started
                ? $"正在监听 {MiDropServerAddressText}（HTTPS，自签证书）"
                : AppServices.MiDrop.LastError ?? "启动失败";
        });
    }

    private void SetMiDropBusy(bool busy)
    {
        if (_isMiDropBusy == busy)
        {
            return;
        }

        _isMiDropBusy = busy;
        OnPropertyChanged(nameof(IsMiDropBusy));
    }

    private void UpdateMiDropState()
    {
        _isMiDropRunning = AppServices.MiDrop.IsRunning;
        OnPropertyChanged(nameof(IsMiDropRunning));
        OnPropertyChanged(nameof(MiDropToggleText));
        OnPropertyChanged(nameof(MiDropServerAddressText));
    }

    private static (string? Host, int Port) ParsePeer(string? address)
    {
        var text = address?.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return (null, 0);
        }

        var separator = text.LastIndexOf(':');
        if (separator <= 0 || separator == text.Length - 1)
        {
            return (text, MiDropHttpProtocol.Port);
        }

        var host = text[..separator].Trim();
        return host.Length > 0 && int.TryParse(text[(separator + 1)..], out var port) && port is >= 1 and <= 65535
            ? (host, port)
            : (null, 0);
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
