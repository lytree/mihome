using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using Microsoft.UI.Dispatching;
using Windows.ApplicationModel.DataTransfer;

namespace MiHome.Desktop.ViewModels;

/// <summary>运行时监测里的一行「名称 + 值」。</summary>
public sealed record DiagnosticDetail(string Label, string Value);

/// <summary>日志来源下拉项。</summary>
public sealed record DiagnosticLogOption(DiagnosticLogChannel Channel, string Display);

/// <summary>
/// 诊断页：互联运行时监测 + 日志查看。
/// </summary>
/// <remarks>
/// <para>
/// 存在的理由：设备页只能告诉你「没有设备」，说不出「运行时服务停了 / 宿主没握手 / 账号没登」。
/// 这里把三层的状态摊开——Windows 服务（<c>micont_service</c>）、原生宿主会话（JSON-RPC）、
/// 账号与设备计数——并把软件日志与原生运行时日志一起摆出来，排障不必再去翻三个目录。
/// </para>
/// <para>
/// 刷新分两档：3 秒的轻量轮询只查 SCM 与日志尾巴（不碰 RPC，避免刷屏宿主日志）；
/// 手动「刷新」才走一次 <c>getPlatformStatus</c> / <c>getAccountStatus</c> / <c>listDevices</c>。
/// </para>
/// </remarks>
public sealed class DiagnosticsViewModel : ObservableObject
{
    private readonly InterconnectSession _hc = AppServices.Interconnect;

    private DispatcherQueueTimer? _timer;
    private bool _isRefreshing;
    private string _detailsSignature = string.Empty;

    private InterconnectRuntimeStatus _runtime = InterconnectRuntimeStatus.Unknown("尚未检测");
    private string _runtimeStateText = "尚未检测";
    private bool _isRuntimeRunning;
    private bool _isRuntimeStopped;

    private string _sessionText = "尚未连接";
    private string _hostText = "—";
    private string _accountText = "—";
    private string _deviceText = "—";
    private string _probedAtText = "—";

    private DiagnosticLogOption _selectedLogSource;
    private string _logText = string.Empty;
    private string _logPathText = "—";
    private bool _logTruncated;
    private bool _autoFollow = true;
    private bool _autoRefresh = true;
    private string _statusMessage = "就绪";

    public DiagnosticsViewModel()
    {
        Details = [];
        // 用具体数组而不是集合表达式：WinRT 场景下 IReadOnlyList 目标类型会触发 CsWinRT1032
        LogSources = new DiagnosticLogOption[]
        {
            new(DiagnosticLogChannel.Desktop, DiagnosticsLogs.DisplayName(DiagnosticLogChannel.Desktop)),
            new(DiagnosticLogChannel.NativeHostStdout, DiagnosticsLogs.DisplayName(DiagnosticLogChannel.NativeHostStdout)),
            new(DiagnosticLogChannel.RuntimeService, DiagnosticsLogs.DisplayName(DiagnosticLogChannel.RuntimeService)),
            new(DiagnosticLogChannel.NativeHostRuntime, DiagnosticsLogs.DisplayName(DiagnosticLogChannel.NativeHostRuntime)),
        };

        _selectedLogSource = LogSources[0];

        RefreshCommand = TrackAsync(() => RefreshAsync(full: true), () => !IsRefreshing, ShowError);
        StartRuntimeCommand = TrackAsync(StartRuntimeAsync, () => CanStartRuntime, ShowError);
        OpenLogFolderCommand = TrackAsync(OpenLogFolderAsync, () => true, ShowError);
        CopyLogCommand = TrackAsync(CopyLogAsync, () => LogText.Length > 0, ShowError);
        ClearLogViewCommand = RelayCommand.Create(this, ClearLogView, nameof(LogText));
    }

    public ObservableCollection<DiagnosticDetail> Details { get; }

    public IReadOnlyList<DiagnosticLogOption> LogSources { get; }

    /// <summary>运行时状态的文字档（运行中 / 已停止 / 未安装 / 正在切换 / 未知）。</summary>
    public string RuntimeStateText
    {
        get => _runtimeStateText;
        private set => SetProperty(ref _runtimeStateText, value);
    }

    public bool IsRuntimeRunning
    {
        get => _isRuntimeRunning;
        private set => SetProperty(ref _isRuntimeRunning, value);
    }

    public bool IsRuntimeStopped
    {
        get => _isRuntimeStopped;
        private set => SetProperty(ref _isRuntimeStopped, value);
    }

    /// <summary>既不是运行中也不是已停止（未安装 / 切换中 / 未知）——用中性样式显示。</summary>
    public bool IsRuntimeOther => !IsRuntimeRunning && !IsRuntimeStopped;

    public string SessionText
    {
        get => _sessionText;
        private set => SetProperty(ref _sessionText, value);
    }

    public string HostText
    {
        get => _hostText;
        private set => SetProperty(ref _hostText, value);
    }

    public string AccountText
    {
        get => _accountText;
        private set => SetProperty(ref _accountText, value);
    }

    public string DeviceText
    {
        get => _deviceText;
        private set => SetProperty(ref _deviceText, value);
    }

    public string ProbedAtText
    {
        get => _probedAtText;
        private set => SetProperty(ref _probedAtText, value);
    }

    public DiagnosticLogOption SelectedLogSource
    {
        get => _selectedLogSource;
        set
        {
            if (value is null || !SetProperty(ref _selectedLogSource, value))
            {
                return;
            }

            _ = RefreshLogAsync();
        }
    }

    public string LogText
    {
        get => _logText;
        private set
        {
            if (SetProperty(ref _logText, value))
            {
                OnPropertyChanged(nameof(HasLogText));
            }
        }
    }

    public bool HasLogText => LogText.Length > 0;

    public string LogPathText
    {
        get => _logPathText;
        private set => SetProperty(ref _logPathText, value);
    }

    public bool LogTruncated
    {
        get => _logTruncated;
        private set => SetProperty(ref _logTruncated, value);
    }

    /// <summary>自动跟随（新行追加到底部时滚到末尾）。</summary>
    public bool AutoFollow
    {
        get => _autoFollow;
        set => SetProperty(ref _autoFollow, value);
    }

    /// <summary>自动刷新（3 秒一轮，只查服务状态与日志尾巴）。</summary>
    public bool AutoRefresh
    {
        get => _autoRefresh;
        set => SetProperty(ref _autoRefresh, value);
    }

    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set
        {
            if (SetProperty(ref _isRefreshing, value))
            {
                OnPropertyChanged(nameof(CanStartRuntime));
            }
        }
    }

    public bool CanStartRuntime => _runtime.CanStart && !IsRefreshing;

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public ICommand RefreshCommand { get; }

    public ICommand StartRuntimeCommand { get; }

    public ICommand OpenLogFolderCommand { get; }

    public ICommand CopyLogCommand { get; }

    public ICommand ClearLogViewCommand { get; }

    /// <summary>页面加载：立刻刷一次并开轮询。</summary>
    public async Task LoadAsync()
    {
        await RefreshAsync(full: true).ConfigureAwait(true);
        StartTimer();
    }

    /// <summary>页面卸载：停轮询（页面每次导航都会新建）。</summary>
    public void Detach() => StopTimer();

    private void StartTimer()
    {
        if (_timer is not null || AppServices.Dispatcher is not { } dispatcher)
        {
            return;
        }

        _timer = dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(3);
        _timer.Tick += async (_, _) => await TickAsync().ConfigureAwait(true);
        _timer.Start();
    }

    private void StopTimer()
    {
        if (_timer is null)
        {
            return;
        }

        _timer.Stop();
        _timer = null;
    }

    private async Task TickAsync()
    {
        if (!AutoRefresh || IsRefreshing)
        {
            return;
        }

        // 轮询只查服务与日志：RPC 每 3 秒打一次会把宿主日志刷满
        RefreshRuntime(full: false);
        await RefreshLogAsync().ConfigureAwait(true);
    }

    private async Task RefreshAsync(bool full)
    {
        if (IsRefreshing)
        {
            return;
        }

        IsRefreshing = true;
        try
        {
            RefreshRuntime(full);
            if (full)
            {
                // 手动刷新才走 RPC：宿主版本、账号、设备计数各一次；等它回来再报状态
                await RefreshSessionDetailsAsync().ConfigureAwait(true);
            }

            await RefreshLogAsync().ConfigureAwait(true);
            StatusMessage = $"已刷新（{ProbedAtText}）";
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    private void RefreshRuntime(bool full)
    {
        _runtime = InterconnectRuntime.Check();
        RuntimeStateText = _runtime.Verdict switch
        {
            InterconnectRuntimeVerdict.Ready => "运行中",
            InterconnectRuntimeVerdict.Stopped => "已停止",
            InterconnectRuntimeVerdict.Pending => "正在切换",
            InterconnectRuntimeVerdict.Missing => "未安装",
            _ => "未知",
        };
        IsRuntimeRunning = _runtime.Verdict == InterconnectRuntimeVerdict.Ready;
        IsRuntimeStopped = _runtime.Verdict == InterconnectRuntimeVerdict.Stopped;
        OnPropertyChanged(nameof(IsRuntimeOther));
        OnPropertyChanged(nameof(CanStartRuntime));

        var (imagePath, startMode) = InterconnectRuntime.DescribeConfiguration();
        var probeAt = DateTimeOffset.Now;

        SessionText = _hc.IsConnected
            ? $"{_hc.StatusText}（{_hc.Location?.Source ?? "来源未知"}）"
            : $"{_hc.StatusText}：{_hc.LastError ?? "无错误详情"}";

        var details = new List<DiagnosticDetail>
        {
            new("服务状态", _runtime.Detail),
            new("服务名", InterconnectRuntime.ServiceName),
            new("启动类型", startMode),
            new("进程 PID", _runtime.ProcessId > 0 ? _runtime.ProcessId.ToString() : "—（未运行）"),
            new("可执行文件", imagePath.Length > 0 ? imagePath : "—（未读取到 ImagePath）"),
            new("原生宿主", SessionText),
            new("互联链路", _hc.LinkHealth.StatusText),
        };

        PublishDetails(details);

        if (!full)
        {
            return;
        }

        // 排障时按这行就能判断「当时服务是什么状态、日志看的是哪条通道」
        AppLog.Write(
            $"诊断页快照：运行时={RuntimeStateText}（{_runtime.Verdict}，pid={_runtime.ProcessId}），" +
            $"宿主={(_hc.IsConnected ? "已连接" : "未连接")}，通道={_selectedLogSource.Display}");
    }

    private async Task RefreshSessionDetailsAsync()
    {
        if (_hc.Client is not { } client || !_hc.IsConnected)
        {
            HostText = "—（宿主未连接）";
            AccountText = "—（宿主未连接）";
            DeviceText = "—（宿主未连接）";
            ProbedAtText = DateTimeOffset.Now.ToString("HH:mm:ss");
            return;
        }

        try
        {
            var platform = await client.GetPlatformStatusAsync().ConfigureAwait(true);
            HostText = $"{platform.HostVersion}（协议 {platform.ProtocolVersion}，{platform.Platform}）";

            var account = await client.GetAccountStatusAsync().ConfigureAwait(true);
            AccountText = account.LoggedIn
                ? $"已登录{(account.UserId.Length > 0 ? $"（uid {account.UserId}）" : string.Empty)}"
                : "未登录";

            var devices = await client.ListDevicesAsync().ConfigureAwait(true);
            var online = devices.Count(device => device.IsOnline);
            DeviceText = $"{devices.Count} 台（在线 {online}）";
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            HostText = $"读取失败：{ex.Message}";
            AccountText = "—";
            DeviceText = "—";
        }
        finally
        {
            ProbedAtText = DateTimeOffset.Now.ToString("HH:mm:ss");
        }
    }

    private void PublishDetails(List<DiagnosticDetail> details)
    {
        var signature = string.Join('|', details.Select(item => $"{item.Label}={item.Value}"));
        if (signature == _detailsSignature)
        {
            return;
        }

        _detailsSignature = signature;
        Details.Clear();
        foreach (var detail in details)
        {
            Details.Add(detail);
        }
    }

    private async Task RefreshLogAsync()
    {
        var channel = _selectedLogSource.Channel;
        var hostExePath = _hc.Location?.Path;

        var view = await Task.Run(() => DiagnosticsLogs.Read(channel, hostExePath)).ConfigureAwait(true);
        if (channel != _selectedLogSource.Channel)
        {
            return;   // 读取期间用户切了来源，丢弃这次结果
        }

        LogPathText = view.FilePath ?? $"未找到日志文件（{DiagnosticsLogs.DisplayName(channel)}）";
        LogTruncated = view.Truncated;
        LogText = view.Text;
    }

    private async Task StartRuntimeAsync()
    {
        IsRefreshing = true;
        try
        {
            StatusMessage = $"正在启动 {InterconnectRuntime.DisplayName}…";
            var result = await Task.Run(() =>
            {
                var ok = InterconnectRuntime.TryStartElevated(out var message, out var canceled);
                return (ok, message, canceled);
            }).ConfigureAwait(true);

            StatusMessage = result.message;
            AppLog.Write($"诊断页启动运行时：accepted={result.ok} canceled={result.canceled}");
        }
        finally
        {
            IsRefreshing = false;
        }

        RefreshRuntime(full: false);
    }

    private Task OpenLogFolderAsync()
    {
        var directory = DiagnosticsLogs.ResolveDirectory(_selectedLogSource.Channel, _hc.Location?.Path);
        if (directory is null || !Directory.Exists(directory))
        {
            StatusMessage = "日志目录不存在";
            return Task.CompletedTask;
        }

        try
        {
            Process.Start(new ProcessStartInfo { FileName = directory, UseShellExecute = true });
            StatusMessage = $"已打开：{directory}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"打开目录失败：{ex.Message}";
        }

        return Task.CompletedTask;
    }

    private Task CopyLogAsync()
    {
        if (LogText.Length == 0)
        {
            return Task.CompletedTask;
        }

        var package = new DataPackage();
        package.SetText(LogText);
        Clipboard.SetContent(package);
        StatusMessage = $"已复制 {LogText.Length} 个字符";
        return Task.CompletedTask;
    }

    private void ClearLogView() => LogText = string.Empty;

    private void ShowError(Exception ex) => StatusMessage = ex.Message;
}
