using System.Text.Json.Nodes;
using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 设置页「设备互联」区块：只展示 HyperConnect 原生宿主与账号通道的真实状态。
/// <para>
/// 这里不再提供任何特性开关 / 接收目录 / 环境自检 / 宿主探测 —— 这些入口依赖的原生宿主已整栈移除；
/// 能力开关统一在各自的页面（如「跨设备剪贴板」页）里走 HC 原生方法。
/// </para>
/// </summary>
public sealed class InterconnectSettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings = AppServices.Settings;
    private string _statusMessage = "正在读取原生宿主状态…";
    private string _notificationText = "未发送测试通知";
    private string _privacyText = string.Empty;
    private string _envText = "尚未体检";
    private string _networkText = "尚未读取网络状态";
    private bool _autoHideControls;
    private bool _userExperienceEnabled;
    private string _receiveDirectoryText = "尚未读取";
    private string _downloadDirectoryText = "尚未读取";
    private string _featureSettingsStatus = "尚未读取功能设置";
    private bool _featureSettingsBusy;

    public InterconnectSettingsViewModel()
    {
        ReconnectCommand = TrackAsync(ReconnectAsync, () => !IsReconnecting, ShowError);
        TestNotificationCommand = TrackAsync(TestNotificationAsync, () => IsAvailable, ShowError);
        RefreshCommand = TrackAsync(RefreshAsync, () => !IsReconnecting, ShowError);
        RunDiagnosticsCommand = TrackAsync(RunDiagnosticsAsync, () => HostConnected, ShowError);
        AcceptPrivacyCommand = TrackAsync(AcceptPrivacyAsync, () => HostConnected, ShowError);
        AllowReceiveCommand = TrackAsync(AllowReceiveAsync, () => !IsReconnecting, ShowError);
        OpenReceiveFolderCommand = new RelayCommand(OpenReceiveFolder);
        _privacyText = _settings.PrivacyConsentAccepted
            ? "本机记录：已同意互联隐私协议"
            : "本机记录：未同意互联隐私协议";
    }

    /// <summary>
    /// 控件 Loaded 时订阅会话事件。会话是单例，控件每次导航都会重建，
    /// 不在这里配对解绑就会一直累积处理器。
    /// </summary>
    public void Attach()
    {
        AppServices.Interconnect.StateChanged -= OnInterconnectStateChanged;
        AppServices.Interconnect.StateChanged += OnInterconnectStateChanged;
        AppServices.Interconnect.LinkHealthChanged -= OnLinkHealthChanged;
        AppServices.Interconnect.LinkHealthChanged += OnLinkHealthChanged;
        RaiseAll();
        _ = RefreshFeatureSettingsAsync();
    }

    /// <summary>控件 Unloaded 时解绑。</summary>
    public void Detach()
    {
        AppServices.Interconnect.StateChanged -= OnInterconnectStateChanged;
        AppServices.Interconnect.LinkHealthChanged -= OnLinkHealthChanged;
    }

    /// <summary>
    /// 链路健康度一行（ping 心跳）。握手成功只代表"当时连上了"，
    /// 对面崩溃 / 被单实例挤掉时这里才会变成「链路无响应」。
    /// </summary>
    public string LinkHealthText
    {
        get
        {
            var snapshot = AppServices.Interconnect.LinkHealth;
            if (snapshot.Health == LinkHealth.Unknown)
            {
                return AppServices.Interconnect.IsConnected ? "链路心跳：等待首次探测" : "链路心跳：未连接";
            }

            var last = snapshot.LastSuccessAt is { } at
                ? $"，最近成功 {at:HH:mm:ss}"
                : string.Empty;
            return $"链路心跳：{snapshot.StatusText}{last}";
        }
    }

    /// <summary>页头一行：HC 会话状态（连接 / 未连接 + 原因）。</summary>
    public string HostStatusText => AppServices.Interconnect.IsConnected
        ? $"已连接（{AppServices.Interconnect.StatusText}）"
        : $"未连接（{AppServices.Interconnect.LastError ?? AppServices.Interconnect.StatusText}）";

    /// <summary>HC 原生宿主路径与定位来源；未找到时给出原因。</summary>
    public string HostLocationText
    {
        get
        {
            var location = AppServices.Interconnect.Location;
            if (location is null)
            {
                return "未定位到 MiPcContinuity.exe（已尝试 App Paths 与标准安装根目录）";
            }

            return $"{location.Path}（来源：{location.Source}）";
        }
    }

    /// <summary>
    /// 接收文件（手机 / 平板 → 本机）的入站防火墙状态。
    /// 未放行时通道能建立、对端却发不进来，界面上只能看到「对方没有反应」。
    /// </summary>
    public string ReceiveFirewallText
    {
        get
        {
            var status = AppServices.Interconnect.InboundFirewall;
            var path = AppServices.Interconnect.Location?.Path;
            return status.Verdict switch
            {
                InboundFirewallVerdict.Allowed => $"接收文件：{status.Detail}",
                InboundFirewallVerdict.Blocked =>
                    $"接收文件：{status.Detail}（宿主：{path ?? "未定位"}）",
                _ => $"接收文件：无法检测入站放行（{status.Detail}）",
            };
        }
    }

    /// <summary>入站未放行时才允许点「放行接收」。</summary>
    public bool CanAllowReceive => AppServices.Interconnect.InboundFirewall.Verdict == InboundFirewallVerdict.Blocked;

    /// <summary>提权添加防火墙入站放行规则，然后复查状态。</summary>
    public ICommand AllowReceiveCommand { get; }

    /// <summary>MiService 账号通道（系统账号服务）状态。</summary>
    public string MiServiceText
    {
        get
        {
            var accounts = AppServices.Accounts;
            if (!accounts.IsAvailable)
            {
                return "当前平台不支持 MiService 账号通道";
            }

            if (!accounts.IsConnected)
            {
                return "MiService 未连接（通道已启动，等待系统账号服务应答）";
            }

            return accounts.IsSignedIn ? "MiService 已连接，账号态为已登录" : "MiService 已连接，账号态为未登录";
        }
    }

    public string PlatformText =>
        $"Windows {Environment.OSVersion.Version} · {(Environment.Is64BitProcess ? "x64" : "x86")}";

    public string LogDirectoryText => AppLog.LogDirectory;

    /// <summary>隐私同意（本机记录 + 最近一次原生回执）。</summary>
    public bool PrivacyConsentAccepted
    {
        get => _settings.PrivacyConsentAccepted;
        set
        {
            if (value == _settings.PrivacyConsentAccepted)
            {
                return;
            }

            _settings.PrivacyConsentAccepted = value;
            OnPropertyChanged();
            _privacyText = value ? "本机记录：已同意互联隐私协议" : "本机记录：未同意互联隐私协议";
            OnPropertyChanged(nameof(PrivacyText));
            StatusMessage = value ? "已同意本地隐私说明（不上报使用数据）" : "已撤销隐私同意";
        }
    }

    /// <summary>隐私协议状态：本机记录 + 最近一次原生回执。</summary>
    public string PrivacyText
    {
        get => _privacyText;
        private set => SetProperty(ref _privacyText, value);
    }

    /// <summary>环境自检结果（<c>checkEnv</c> 四项 + fixedItems）。</summary>
    public string EnvText
    {
        get => _envText;
        private set => SetProperty(ref _envText, value);
    }

    /// <summary>网络状态（<c>getNetworkStatus</c>）。</summary>
    public string NetworkText
    {
        get => _networkText;
        private set => SetProperty(ref _networkText, value);
    }

    /// <summary>宿主是否已连接（决定体检 / 协议按钮可用）。</summary>
    public bool HostConnected => AppServices.Interconnect.IsConnected;

    // ---------------------------------------------------------------- 功能开关（getFeatureSettings / setFeatureSetting）

    /// <summary>妙享桌面自动隐藏控制条（<c>sharedDesktopAutoHideControls</c>）。</summary>
    public bool AutoHideControls
    {
        get => _autoHideControls;
        set
        {
            if (value == _autoHideControls || _featureSettingsBusy)
            {
                return;
            }

            var previous = _autoHideControls;
            _autoHideControls = value;
            OnPropertyChanged();
            _ = PersistFeatureAsync(
                "sharedDesktopAutoHideControls",
                value,
                () =>
                {
                    _autoHideControls = previous;
                    OnPropertyChanged(nameof(AutoHideControls));
                });
        }
    }

    /// <summary>用户体验改进计划（<c>userExperienceProgramEnabled</c>）。</summary>
    public bool UserExperienceEnabled
    {
        get => _userExperienceEnabled;
        set
        {
            if (value == _userExperienceEnabled || _featureSettingsBusy)
            {
                return;
            }

            var previous = _userExperienceEnabled;
            _userExperienceEnabled = value;
            OnPropertyChanged();
            _ = PersistFeatureAsync(
                "userExperienceProgramEnabled",
                value,
                () =>
                {
                    _userExperienceEnabled = previous;
                    OnPropertyChanged(nameof(UserExperienceEnabled));
                });
        }
    }

    /// <summary>原生侧的文件接收目录（<c>fileTransferSaveDirectory</c>）。</summary>
    public string ReceiveDirectoryText
    {
        get => _receiveDirectoryText;
        private set => SetProperty(ref _receiveDirectoryText, value);
    }

    /// <summary>下载目录（<c>downloadPath</c>）。</summary>
    public string DownloadDirectoryText
    {
        get => _downloadDirectoryText;
        private set => SetProperty(ref _downloadDirectoryText, value);
    }

    /// <summary>功能开关的最近一次结果（含回读确认）。</summary>
    public string FeatureSettingsStatus
    {
        get => _featureSettingsStatus;
        private set => SetProperty(ref _featureSettingsStatus, value);
    }

    /// <summary>打开接收目录（宿主给的路径，不自己拼）。</summary>
    public ICommand OpenReceiveFolderCommand { get; }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string NotificationText
    {
        get => _notificationText;
        private set => SetProperty(ref _notificationText, value);
    }

    public bool IsReconnecting { get; private set; }

    /// <summary>通知服务是否就绪（决定「发送测试通知」是否可点）。</summary>
    public bool IsAvailable => AppServices.Notifications.IsAvailable;

    public ICommand ReconnectCommand { get; }

    public ICommand TestNotificationCommand { get; }

    public ICommand RefreshCommand { get; }

    /// <summary>一键体检：<c>checkEnv</c> + <c>getNetworkStatus</c>。</summary>
    public ICommand RunDiagnosticsCommand { get; }

    /// <summary>同意互联隐私协议（<c>acceptPrivacyConsent</c>）。</summary>
    public ICommand AcceptPrivacyCommand { get; }

    public async Task RefreshAsync()
    {
        StatusMessage = HostStatusText;
        try
        {
            await AppServices.Clipboard.RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            AppLog.Warn($"刷新剪贴板状态失败：{ex.Message}");
        }

        await RefreshFeatureSettingsAsync().ConfigureAwait(true);
        RaiseAll();
    }

    // ---------------------------------------------------------------- 功能开关（getFeatureSettings / setFeatureSetting）

    /// <summary>读取功能设置并落到本 VM（连不上时只提示，不崩）。</summary>
    public async Task RefreshFeatureSettingsAsync()
    {
        var client = AppServices.Interconnect.Client;
        if (client is null || !AppServices.Interconnect.IsConnected)
        {
            FeatureSettingsStatus = "未连接原生宿主，功能开关不可用";
            return;
        }

        try
        {
            var settings = await client.GetFeatureSettingsAsync().ConfigureAwait(true);
            ApplyFeatureSettings(settings);
            FeatureSettingsStatus = "功能开关已同步（getFeatureSettings）";
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            FeatureSettingsStatus = $"读取功能设置失败：{ex.Message}";
        }
    }

    private void ApplyFeatureSettings(FeatureSettings settings)
    {
        _autoHideControls = settings.SharedDesktopAutoHideControls;
        _userExperienceEnabled = settings.UserExperienceProgramEnabled;
        ReceiveDirectoryText = string.IsNullOrWhiteSpace(settings.FileTransferSaveDirectory)
            ? "宿主未配置"
            : settings.FileTransferSaveDirectory;
        DownloadDirectoryText = string.IsNullOrWhiteSpace(settings.DownloadPath)
            ? "宿主未配置"
            : settings.DownloadPath;
        OnPropertyChanged(nameof(AutoHideControls));
        OnPropertyChanged(nameof(UserExperienceEnabled));
    }

    /// <summary>
    /// 写开关：setFeatureSetting → getFeatureSettings 回读确认，不一致或被拒就还原界面值。
    /// 原生写路径可能"受理了但没生效"，不回读就会留下假开关。
    /// </summary>
    private async Task PersistFeatureAsync(string key, bool value, Action rollback)
    {
        var client = AppServices.Interconnect.Client;
        if (client is null || !AppServices.Interconnect.IsConnected || _featureSettingsBusy)
        {
            rollback();
            FeatureSettingsStatus = "未连接原生宿主，改动未提交";
            return;
        }

        _featureSettingsBusy = true;
        try
        {
            var receipt = await client.SetFeatureSettingAsync(key, JsonValue.Create(value))
                .ConfigureAwait(true);
            if (!receipt.Accepted)
            {
                rollback();
                FeatureSettingsStatus = $"原生未接受 {DescribeFeatureKey(key)}：{receipt.Reason ?? "未知原因"}";
                return;
            }

            var settings = await client.GetFeatureSettingsAsync().ConfigureAwait(true);
            var actual = key switch
            {
                "sharedDesktopAutoHideControls" => settings.SharedDesktopAutoHideControls,
                "userExperienceProgramEnabled" => settings.UserExperienceProgramEnabled,
                _ => value,
            };
            if (actual != value)
            {
                rollback();
                FeatureSettingsStatus = $"{DescribeFeatureKey(key)} 写入后回读不一致，已还原";
                AppLog.Warn($"setFeatureSetting {key}={value} 回读得到 {actual}");
                return;
            }

            ApplyFeatureSettings(settings);
            FeatureSettingsStatus = $"已保存：{DescribeFeatureKey(key)}";
            AppLog.Write($"setFeatureSetting {key}={value} 已生效（回读确认）");
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            rollback();
            FeatureSettingsStatus = $"保存失败：{ex.Message}";
            AppLog.Warn($"setFeatureSetting {key} 失败：{ex.Message}");
        }
        finally
        {
            _featureSettingsBusy = false;
        }
    }

    private static string DescribeFeatureKey(string key) => key switch
    {
        "sharedDesktopAutoHideControls" => "妙享桌面自动隐藏控制条",
        "userExperienceProgramEnabled" => "用户体验改进计划",
        "crossDeviceClipboardEnabled" => "跨设备剪贴板",
        _ => key,
    };

    private void OpenReceiveFolder()
    {
        var path = _receiveDirectoryText;
        if (string.IsNullOrWhiteSpace(path) || path is "尚未读取" or "宿主未配置" || !Directory.Exists(path))
        {
            FeatureSettingsStatus = "接收目录不可用（宿主未配置或路径不存在）";
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            FeatureSettingsStatus = $"打开目录失败：{ex.Message}";
        }
    }

    private async Task ReconnectAsync()
    {
        IsReconnecting = true;
        StatusMessage = "正在重新连接 HyperConnect 原生宿主…";
        try
        {
            await AppServices.Interconnect.ReconnectAsync().ConfigureAwait(true);
            StatusMessage = HostStatusText;
            AppLog.Write($"HC 重连：{HostStatusText}");
        }
        finally
        {
            IsReconnecting = false;
            RaiseAll();
        }
    }

    /// <summary>
    /// 放行原生宿主的入站端口（手机 / 平板 → 本机的接收通道要用）。
    /// 添加规则需要管理员：走 UAC 提权，用户拒绝时给出可手动执行的 netsh 命令。
    /// </summary>
    private Task AllowReceiveAsync()
    {
        var path = AppServices.Interconnect.Location?.Path;
        if (string.IsNullOrWhiteSpace(path))
        {
            StatusMessage = "未定位到 MiPcContinuity.exe，无法放行";
            return Task.CompletedTask;
        }

        var added = NativeHostFirewall.TryAllowElevated(path, out var message);
        AppServices.Interconnect.RefreshInboundFirewall();

        StatusMessage = AppServices.Interconnect.InboundFirewall.Verdict switch
        {
            InboundFirewallVerdict.Allowed => "已放行接收：现在可以从手机 / 平板发文件过来",
            InboundFirewallVerdict.Blocked => $"放行未生效：{message}",
            _ => $"已提交放行命令，但状态仍无法读取：{message}",
        };

        AppLog.Write($"HC 接收放行：added={added} {message}");
        RaiseAll();
        return Task.CompletedTask;
    }

    /// <summary>一键体检：<c>checkEnv</c> + <c>getNetworkStatus</c>（两个都是宿主已实现的 query）。</summary>
    private async Task RunDiagnosticsAsync()
    {
        var client = AppServices.Interconnect.Client;
        if (client is null)
        {
            EnvText = AppServices.Interconnect.LastError ?? "未连接 HyperConnect 原生宿主";
            NetworkText = "未知（未连接原生宿主）";
            return;
        }

        try
        {
            EnvText = FormatEnv(await client.CheckEnvAsync().ConfigureAwait(true));
            NetworkText = FormatNetwork(await client.GetNetworkStatusAsync().ConfigureAwait(true));
            StatusMessage = "环境自检已更新";
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            EnvText = $"体检失败：{ex.Message}";
        }
    }

    private static string FormatEnv(CheckEnvStatus env)
    {
        var lines = new List<string>
        {
            env.AccountLoggedIn ? "小米账号：已登录" : "小米账号：未登录",
            env.WifiEnabled ? "Wi-Fi：已开启" : "Wi-Fi：未开启",
            env.BluetoothEnabled ? "蓝牙：已开启" : "蓝牙：未开启",
            env.InterconnectEnabled ? "互联开关：已开启" : "互联开关：未开启",
        };

        if (env.FixedItems.Count > 0)
        {
            lines.Add($"已自动修复：{string.Join("、", env.FixedItems)}");
        }

        lines.Add(env.AllReady ? "结论：环境就绪" : "结论：仍有未就绪项");
        return string.Join(Environment.NewLine, lines);
    }

    private static string FormatNetwork(NetworkStatus network)
    {
        var type = string.IsNullOrWhiteSpace(network.NetworkType) ? "未知" : network.NetworkType;
        return string.Join(
            " · ",
            $"网络：{type}（{(network.Connected ? "已连接" : "未连接")}）",
            $"局域网：{(network.LanAvailable ? "可用" : "不可用")}",
            $"热点：{(network.HotspotActive ? "已开启" : "未开启")}");
    }

    /// <summary>同意互联隐私协议（<c>acceptPrivacyConsent</c>）。</summary>
    private async Task AcceptPrivacyAsync()
    {
        var client = AppServices.Interconnect.Client;
        if (client is null)
        {
            PrivacyText = AppServices.Interconnect.LastError ?? "未连接原生宿主，无法提交";
            return;
        }

        try
        {
            var result = await client.AcceptPrivacyConsentAsync().ConfigureAwait(true);
            if (result.Accepted)
            {
                PrivacyConsentAccepted = true;
                PrivacyText = $"已同意（{DateTime.Now:HH:mm:ss} 原生已受理）";
            }
            else
            {
                PrivacyText = $"原生拒绝：{result.Reason ?? "未给出原因"}";
            }
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            PrivacyText = $"提交失败：{ex.Message}";
        }
    }

    /// <summary>撤回互联隐私协议（界面上先弹确认框，再调这里）。</summary>
    public async Task WithdrawPrivacyAsync()
    {
        var client = AppServices.Interconnect.Client;
        if (client is null)
        {
            PrivacyText = AppServices.Interconnect.LastError ?? "未连接原生宿主，无法撤回";
            return;
        }

        try
        {
            var result = await client.WithdrawPrivacyConsentAsync().ConfigureAwait(true);
            if (result.Accepted)
            {
                PrivacyConsentAccepted = false;
                PrivacyText = $"已撤回（{DateTime.Now:HH:mm:ss} 原生已受理）";
            }
            else
            {
                PrivacyText = $"原生拒绝撤回：{result.Reason ?? "未给出原因"}";
            }
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            PrivacyText = $"撤回失败：{ex.Message}";
        }
    }

    private Task TestNotificationAsync()
    {
        if (!AppServices.Notifications.IsAvailable)
        {
            NotificationText = AppServices.Notifications.LastError is { Length: > 0 } error
                ? $"通知不可用：{error}"
                : "通知不可用（系统通知未注册）";
            return Task.CompletedTask;
        }

        AppServices.Notifications.ShowTransferCompleted("测试设备", "测试文件.txt", 1024 * 1024);
        NotificationText = $"已发送测试通知（{DateTime.Now:HH:mm:ss}）";
        return Task.CompletedTask;
    }

    private void OnInterconnectStateChanged() => AppServices.Post(RaiseAll);

    private void OnLinkHealthChanged(LinkHealthSnapshot snapshot)
        => AppServices.Post(() => OnPropertyChanged(nameof(LinkHealthText)));

    private void RaiseAll()
    {
        OnPropertyChanged(nameof(HostStatusText));
        OnPropertyChanged(nameof(HostLocationText));
        OnPropertyChanged(nameof(ReceiveFirewallText));
        OnPropertyChanged(nameof(CanAllowReceive));
        OnPropertyChanged(nameof(MiServiceText));
        OnPropertyChanged(nameof(LinkHealthText));
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(HostConnected));
    }

    private void ShowError(Exception ex) => StatusMessage = ex.Message;
}
