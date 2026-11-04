using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.Hosting;
using MiHome.Interconnect.SmartShare;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 设置页：账号、服务开关、环境自检、数据来源切换。
/// <para>
/// 全部走小米电脑管家的 SmartShare 管道（<see cref="SmartShareGateway"/>）：
/// 特性开关走 <c>featureSettings.getAll</c> / <c>featureSettings.setFeature</c>，
/// 接收目录走 <c>midrop.getDownloadFolder</c> / <c>midrop.setDownloadFolder</c>，
/// 环境自检走 <see cref="SmartShareEnvironmentCheck"/>。
/// </para>
/// </summary>
public sealed class InterconnectSettingsViewModel : ObservableObject
{
    /// <summary>文件互传的特性键（电脑管家口径，对应互传域 <c>miDrop</c>）。</summary>
    private const string FeatureFileTransfer = "miDrop";

    /// <summary>共享桌面的特性键（电脑管家口径，对应妙享桌面域 <c>smartDesktop</c>）。</summary>
    private const string FeatureSharedDesktop = "smartDesktop";

    /// <summary>跨设备剪贴板的特性键（电脑管家口径，对应 <c>clipboardSync</c>）。</summary>
    private const string FeatureClipboard = "clipboardSync";

    /// <summary>键鼠共享的特性键（电脑管家口径，对应平板协同域 <c>padShare</c>）。</summary>
    private const string FeatureKeyboardMouse = "padShare";

    /// <summary>剪贴板开关的设置键（电脑管家把剪贴板开关放在 settings 里，不在 features 里）。</summary>
    private const string SettingClipboardSwitch = "clipboard.switch";

    private readonly SmartShareSession _smart = AppServices.SmartShare;
    private readonly SettingsService _settings = AppServices.Settings;
    private readonly NotificationService _notifications = AppServices.Notifications;

    private FeatureStates _features = FeatureStates.Empty;
    private bool? _accountLoggedIn;
    private bool _wifiEnabled;
    private bool _globalEnabled;
    private string? _downloadFolder;
    private string _statusMessage = "就绪";
    private string _envText = string.Empty;
    private string _nativeHostText = "尚未检测";
    private bool _isBusy;
    private bool _embedMirrorWindow;
    private string _notificationText = "未初始化";
    private string _platformText = "尚未读取";
    private string _privateNetworkText = "专用网络：电脑管家侧没有查询接口";
    private string _locationText = "定位权限：电脑管家侧没有查询接口";
    private string _updateText = $"当前版本 {UpdateService.CurrentVersion}";

    public InterconnectSettingsViewModel()
    {
        _embedMirrorWindow = _settings.EmbedMirrorWindow;

        RefreshCommand = TrackAsync(RefreshAsync, () => !IsBusy, ShowError);
        CheckEnvCommand = TrackAsync(CheckEnvAsync, () => !IsBusy, ShowError);
        RepairEnvCommand = TrackAsync(RepairEnvAsync, () => !IsBusy, ShowError);
        DetectNativeHostCommand = TrackAsync(DetectNativeHostAsync, () => !IsBusy, ShowError);
        LoginCommand = TrackAsync(LoginAsync, () => !IsBusy, ShowError);
        LogoutCommand = TrackAsync(LogoutAsync, () => !IsBusy, ShowError);
        OpenAccountWebsiteCommand = TrackAsync(OpenAccountWebsiteAsync, () => !IsBusy, ShowError);
        AcceptPrivacyCommand = TrackAsync(AcceptPrivacyAsync, () => !IsBusy, ShowError);
        ReconnectCommand = TrackAsync(ReconnectAsync, () => !IsBusy, ShowError);
        ToggleFileTransferCommand = TrackAsync(() => SetFeatureAsync(FeatureFileTransfer, !FileTransferEnabled), () => !IsBusy, ShowError);
        ToggleSharedDesktopCommand = TrackAsync(() => SetFeatureAsync(FeatureSharedDesktop, !SharedDesktopEnabled), () => !IsBusy, ShowError);
        ToggleClipboardCommand = TrackAsync(() => SetFeatureAsync(FeatureClipboard, !ClipboardEnabled), () => !IsBusy, ShowError);
        ToggleKeyboardMouseCommand = TrackAsync(() => SetFeatureAsync(FeatureKeyboardMouse, !KeyboardMouseEnabled), () => !IsBusy, ShowError);
        TestNotificationCommand = TrackAsync(TestNotification, () => !IsBusy, ShowError);
        RefreshDiagnosticsCommand = TrackAsync(RefreshDiagnosticsAsync, () => !IsBusy, ShowError);
        CheckUpdateCommand = TrackAsync(CheckUpdateAsync, () => !IsBusy, ShowError);
    }

    /// <summary>四个互联特性开关的当前状态（<c>null</c> = 电脑管家没返回这一项，界面显示未知）。</summary>
    public FeatureStates Features
    {
        get => _features;
        private set
        {
            if (SetProperty(ref _features, value))
            {
                OnPropertyChanged(nameof(FileTransferEnabled));
                OnPropertyChanged(nameof(SharedDesktopEnabled));
                OnPropertyChanged(nameof(ClipboardEnabled));
                OnPropertyChanged(nameof(KeyboardMouseEnabled));
                OnPropertyChanged(nameof(FileTransferOn));
                OnPropertyChanged(nameof(SharedDesktopOn));
                OnPropertyChanged(nameof(ClipboardOn));
                OnPropertyChanged(nameof(KeyboardMouseOn));
                OnPropertyChanged(nameof(ServiceDescription));
            }
        }
    }

    public bool FileTransferEnabled => _features.FileTransferEnabled ?? false;

    public bool SharedDesktopEnabled => _features.SharedDesktopEnabled ?? false;

    public bool ClipboardEnabled => _features.ClipboardEnabled ?? false;

    public bool KeyboardMouseEnabled => _features.KeyboardMouseEnabled ?? false;

    /// <summary>ToggleSwitch 双向绑定用：值变化即写回电脑管家。</summary>
    public bool FileTransferOn
    {
        get => FileTransferEnabled;
        set
        {
            if (value != FileTransferEnabled)
            {
                _ = SetFeatureAsync(FeatureFileTransfer, value);
            }
        }
    }

    public bool SharedDesktopOn
    {
        get => SharedDesktopEnabled;
        set
        {
            if (value != SharedDesktopEnabled)
            {
                _ = SetFeatureAsync(FeatureSharedDesktop, value);
            }
        }
    }

    public bool ClipboardOn
    {
        get => ClipboardEnabled;
        set
        {
            if (value != ClipboardEnabled)
            {
                _ = SetFeatureAsync(FeatureClipboard, value);
            }
        }
    }

    public bool KeyboardMouseOn
    {
        get => KeyboardMouseEnabled;
        set
        {
            if (value != KeyboardMouseEnabled)
            {
                _ = SetFeatureAsync(FeatureKeyboardMouse, value);
            }
        }
    }

    /// <summary>互联能力的来源名称。</summary>
    public string ServiceName => "小米电脑管家 · 设备互联";

    /// <summary>互联总开关与四个特性开关的当前状态摘要（电脑管家没返回的项显示「未知」）。</summary>
    public string ServiceDescription =>
        $"设备互联：{(_globalEnabled ? "已启用" : "未启用")} · 文件互传：{DescribeState(_features.FileTransferEnabled)} · " +
        $"共享桌面：{DescribeState(_features.SharedDesktopEnabled)} · 跨设备剪贴板：{DescribeState(_features.ClipboardEnabled)} · " +
        $"键鼠共享：{DescribeState(_features.KeyboardMouseEnabled)}";

    /// <summary>文件接收保存目录（电脑管家的互传接收目录）。</summary>
    public string SaveDirectory => string.IsNullOrWhiteSpace(_downloadFolder)
        ? "未设置（使用电脑管家默认目录）"
        : _downloadFolder!;

    /// <summary>账号态（电脑管家只返回布尔，不返回昵称 / 用户 id）。</summary>
    public string AccountText => _accountLoggedIn == true ? "已登录" : "未登录";

    /// <summary>无线状态（电脑管家没有「网络类型 / 热点 / SSID」那套查询，收敛成 Wi-Fi 开关）。</summary>
    public string NetworkText => $"Wi-Fi：{(_wifiEnabled ? "开" : "关")}";

    /// <summary>系统 MiService 账号通道的连通状态（账号卡片里的一行说明）。</summary>
    public string MiServiceText
    {
        get
        {
            var accounts = AppServices.Accounts;
            if (!accounts.IsAvailable)
            {
                return "系统账号通道：当前平台不支持，已跳过";
            }

            if (accounts.IsConnected)
            {
                return "系统账号通道：已连接，登录 / 退出会同步给 MiService";
            }

            if (accounts.Pipe.LastError is { Length: > 0 } reason)
            {
                // Win32 的原文可能很长，卡片里只留开头，完整原因在 Serilog 日志文件
                var brief = reason.Length > 60 ? reason[..60] + "…" : reason;
                return $"系统账号通道：未连接（{brief}），每 5 秒重试";
            }

            return "系统账号通道：未连接，每 5 秒重试";
        }
    }

    /// <summary>隐私协议的本机记录状态（电脑管家侧无隐私上报通道，纯本地状态）。</summary>
    public string PrivacyConsentText => _settings.PrivacyConsentAccepted
        ? "隐私协议：已在本机记录同意（不再向电脑管家提交）"
        : "隐私协议：未记录同意（仅在本机保存）";

    /// <summary>管道连上 / 断开后刷新状态文本（由设置控件转发，避免 VM 自己持有事件订阅）。</summary>
    public void RefreshMiServiceStatus() => OnPropertyChanged(nameof(MiServiceText));

    /// <summary>界面主题：0 跟随系统 / 1 浅色 / 2 深色。</summary>
    public int ThemeIndex
    {
        get => _settings.ThemeMode switch
        {
            "light" => 1,
            "dark" => 2,
            _ => 0,
        };
        set
        {
            var mode = value switch
            {
                1 => "light",
                2 => "dark",
                _ => "system",
            };

            if (mode == _settings.ThemeMode)
            {
                return;
            }

            _settings.ThemeMode = mode;
            OnPropertyChanged();
            App.Current.ApplyTheme(mode);
            StatusMessage = mode switch
            {
                "light" => "已切换为浅色主题",
                "dark" => "已切换为深色主题",
                _ => "已切换为跟随系统主题",
            };
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    /// <summary>互联宿主（MiSmartShareHost.exe）路径与命中来源。</summary>
    public string NativeHostText
    {
        get => _nativeHostText;
        private set => SetProperty(ref _nativeHostText, value);
    }

    /// <summary>把原生投屏窗口嵌入本窗口（关闭时使用原生独立窗口）。</summary>
    public bool EmbedMirrorWindow
    {
        get => _embedMirrorWindow;
        set
        {
            if (SetProperty(ref _embedMirrorWindow, value))
            {
                _settings.EmbedMirrorWindow = value;
            }
        }
    }

    public string EnvText
    {
        get => _envText;
        private set => SetProperty(ref _envText, value);
    }

    /// <summary>本机平台信息（诊断卡片）。</summary>
    public string PlatformText
    {
        get => _platformText;
        private set => SetProperty(ref _platformText, value);
    }

    /// <summary>专用网络状态（电脑管家只提供 <c>serviceChecker.repairService</c>，没有查询接口）。</summary>
    public string PrivateNetworkText
    {
        get => _privateNetworkText;
        private set => SetProperty(ref _privateNetworkText, value);
    }

    /// <summary>定位权限（电脑管家侧由宿主自行处理 WLAN 扫描，不向客户端暴露）。</summary>
    public string LocationText
    {
        get => _locationText;
        private set => SetProperty(ref _locationText, value);
    }

    /// <summary>检查更新结果。</summary>
    public string UpdateText
    {
        get => _updateText;
        private set => SetProperty(ref _updateText, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public ICommand RefreshCommand { get; }

    public ICommand CheckEnvCommand { get; }

    /// <summary>请求电脑管家修复互联服务（对应旧实现的 checkEnv 自动修复）。</summary>
    public ICommand RepairEnvCommand { get; }

    public ICommand DetectNativeHostCommand { get; }

    public ICommand LoginCommand { get; }

    public ICommand LogoutCommand { get; }

    /// <summary>打开小米账号网页（电脑管家不返回账号昵称，账号信息只能走网页侧）。</summary>
    public ICommand OpenAccountWebsiteCommand { get; }

    public ICommand AcceptPrivacyCommand { get; }

    public ICommand ReconnectCommand { get; }

    public ICommand ToggleFileTransferCommand { get; }

    public ICommand ToggleSharedDesktopCommand { get; }

    public ICommand ToggleClipboardCommand { get; }

    public ICommand ToggleKeyboardMouseCommand { get; }

    public ICommand TestNotificationCommand { get; }

    public ICommand RefreshDiagnosticsCommand { get; }

    public ICommand CheckUpdateCommand { get; }

    /// <summary>手机通知同步到电脑。</summary>
    public bool NotifyPhoneNotificationOn
    {
        get => _settings.NotifyOnPhoneNotification;
        set
        {
            if (value == _settings.NotifyOnPhoneNotification)
            {
                return;
            }

            _settings.NotifyOnPhoneNotification = value;
            OnPropertyChanged();
            StatusMessage = value ? "已开启手机通知同步" : "已关闭手机通知同步";
        }
    }

    /// <summary>系统通知可用性与失败原因（对应上游 notification 权限检查）。</summary>
    public string NotificationText
    {
        get => _notificationText;
        private set => SetProperty(ref _notificationText, value);
    }

    /// <summary>由设置页的文件夹选择器调用：写回电脑管家的互传接收目录。</summary>
    public async Task SetSaveDirectoryAsync(string path)
    {
        var gateway = await EnsureGatewayAsync().ConfigureAwait(true);
        if (gateway is null)
        {
            StatusMessage = "尚未连接小米电脑管家";
            return;
        }

        try
        {
            var ok = await gateway.SetDownloadFolderAsync(path).ConfigureAwait(true);
            StatusMessage = ok ? $"已设置接收目录：{path}" : "设置接收目录失败";
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    /// <summary>刷新特性开关、账号、无线与接收目录。</summary>
    public async Task RefreshAsync()
    {
        // 通知能力只依赖 WinRT 注册结果，与电脑管家是否在线无关：先刷新，断线时也能看到状态
        UpdateNotificationStatus();
        RefreshMiServiceStatus();

        var gateway = await EnsureGatewayAsync().ConfigureAwait(true);
        if (gateway is null)
        {
            StatusMessage = "尚未连接小米电脑管家";
            return;
        }

        IsBusy = true;
        try
        {
            Features = await ReadFeaturesAsync(gateway).ConfigureAwait(true);
            _accountLoggedIn = await gateway.GetAccountLoginStatusAsync().ConfigureAwait(true);
            _wifiEnabled = await gateway.GetRadioStateAsync(HwRadioType.Wifi).ConfigureAwait(true);
            _globalEnabled = await gateway.GetGlobalFeatureEnabledAsync().ConfigureAwait(true);
            _downloadFolder = await gateway.GetDownloadFolderAsync().ConfigureAwait(true);

            OnPropertyChanged(nameof(ServiceDescription));
            OnPropertyChanged(nameof(AccountText));
            OnPropertyChanged(nameof(NetworkText));
            OnPropertyChanged(nameof(SaveDirectory));
            StatusMessage = "设置已刷新";
        }
        catch (InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            UpdateNativeHostText();
        }
    }

    /// <summary>系统通知可用性（WinRT 注册失败时给出原因，不影响其它设置项）。</summary>
    private void UpdateNotificationStatus()
        => NotificationText = _notifications.IsAvailable
            ? "系统通知可用"
            : $"系统通知不可用：{_notifications.LastError ?? "未注册（未打包或系统不支持）"}";

    /// <summary>重新探测 MiSmartShareHost.exe（随包目录 → 已安装的小米电脑管家）。</summary>
    private Task DetectNativeHostAsync()
    {
        var location = SmartShareHostLocator.Locate();
        if (location is null)
        {
            NativeHostText = "未找到 MiSmartShareHost.exe（请安装小米电脑管家，或确认产物里带 smartshare/ 目录）";
            StatusMessage = "互联宿主未找到";
            return Task.CompletedTask;
        }

        NativeHostText = $"{location.Path}（来源：{DescribeHostSource(location.Source)}）";
        StatusMessage = "已定位互联宿主";
        return Task.CompletedTask;
    }

    /// <summary>环境体检：Wi-Fi / 蓝牙 / 账号 / 互联总开关。</summary>
    private async Task CheckEnvAsync()
    {
        var gateway = await EnsureGatewayAsync().ConfigureAwait(true);
        if (gateway is null)
        {
            StatusMessage = "尚未连接小米电脑管家";
            return;
        }

        IsBusy = true;
        try
        {
            var report = await SmartShareEnvironmentCheck.InspectAsync(gateway).ConfigureAwait(true);
            EnvText = $"Wi-Fi：{(report.WifiEnabled ? "开" : "关")}，蓝牙：{(report.BluetoothEnabled ? "开" : "关")}，"
                + $"账号：{(report.AccountLoggedIn ? "已登录" : "未登录")}，互联：{(report.InterconnectEnabled ? "已启用" : "未启用")}";

            StatusMessage = report.AllReady ? "环境检查通过" : $"环境检查存在待修复项：{report.Summary}";
        }
        catch (InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>请求电脑管家修复互联服务，修完再体检一次。</summary>
    private async Task RepairEnvAsync()
    {
        var gateway = await EnsureGatewayAsync().ConfigureAwait(true);
        if (gateway is null)
        {
            StatusMessage = "尚未连接小米电脑管家";
            return;
        }

        IsBusy = true;
        try
        {
            var repaired = await SmartShareEnvironmentCheck.RepairAsync(gateway).ConfigureAwait(true);
            StatusMessage = repaired ? "已请求电脑管家修复互联服务" : "电脑管家未接受修复请求";
        }
        catch (InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }

        await CheckEnvAsync().ConfigureAwait(true);
    }

    /// <summary>登录：电脑管家的账号登录由宿主自己弹窗完成，这里只发请求并回读账号态。</summary>
    private async Task LoginAsync()
    {
        var gateway = await EnsureGatewayAsync().ConfigureAwait(true);
        if (gateway is null)
        {
            StatusMessage = "尚未连接小米电脑管家";
            return;
        }

        try
        {
            await gateway.LoginAccountAsync().ConfigureAwait(true);
            StatusMessage = "已请求电脑管家登录";
            await RefreshAsync().ConfigureAwait(true);
            await SyncAccountAsync().ConfigureAwait(true);
        }
        catch (InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    /// <summary>退出登录。</summary>
    private async Task LogoutAsync()
    {
        var gateway = await EnsureGatewayAsync().ConfigureAwait(true);
        if (gateway is null)
        {
            StatusMessage = "尚未连接小米电脑管家";
            return;
        }

        try
        {
            await gateway.LogoutAccountAsync().ConfigureAwait(true);
            StatusMessage = "已退出登录";
            await RefreshAsync().ConfigureAwait(true);
            await SyncAccountAsync().ConfigureAwait(true);
        }
        catch (InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    /// <summary>打开小米账号网页（电脑管家不返回账号昵称，只能走网页侧）。</summary>
    private async Task OpenAccountWebsiteAsync()
    {
        var gateway = await EnsureGatewayAsync().ConfigureAwait(true);
        if (gateway is null)
        {
            StatusMessage = "尚未连接小米电脑管家";
            return;
        }

        try
        {
            await gateway.OpenAccountWebsiteAsync().ConfigureAwait(true);
            StatusMessage = "已打开小米账号网页";
        }
        catch (InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    /// <summary>互联账号态变化后统一交给账号门面（由它合并米家账号并决定是否通知 MiService）。</summary>
    private async Task SyncAccountAsync()
    {
        try
        {
            await AppServices.Accounts
                .ReportAsync(MiAccountSource.Interconnect, _accountLoggedIn == true)
                .ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // 账号通道只是同步给系统服务，失败不该盖掉页面上的登录结果
            AppLog.Error("同步互联账号态到 MiService 失败", ex);
        }
    }

    /// <summary>隐私同意：纯本地状态，不再向电脑管家提交。</summary>
    private Task AcceptPrivacyAsync()
    {
        _settings.PrivacyConsentAccepted = true;
        OnPropertyChanged(nameof(PrivacyConsentText));
        StatusMessage = "已在本机记录隐私协议同意";
        return Task.CompletedTask;
    }

    /// <summary>写回一个特性开关（键名与电脑管家一致）。</summary>
    private async Task SetFeatureAsync(string key, bool value)
    {
        var gateway = await EnsureGatewayAsync().ConfigureAwait(true);
        if (gateway is null)
        {
            StatusMessage = "尚未连接小米电脑管家";
            return;
        }

        try
        {
            await gateway.SetFeatureSettingAsync(key, value).ConfigureAwait(true);
            StatusMessage = $"已更新 {key}";
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private Task TestNotification()
    {
        if (!_notifications.IsAvailable)
        {
            NotificationText = $"系统通知不可用：{_notifications.LastError ?? "未注册（未打包或系统不支持）"}";
            StatusMessage = "系统通知不可用";
            return Task.CompletedTask;
        }

        _notifications.Show("测试通知", "小米互传的通知通道正常。", "test");
        NotificationText = "系统通知可用；已发送一条测试通知";
        StatusMessage = "测试通知已发送";
        return Task.CompletedTask;
    }

    private void ShowError(Exception ex) => StatusMessage = ex.Message;

    /// <summary>诊断卡片：本机平台 + 电脑管家不暴露的两项（专用网络 / 定位）的说明。</summary>
    private Task RefreshDiagnosticsAsync()
    {
        PlatformText = $"{Environment.MachineName} · {RuntimeInformation.OSDescription} · "
            + $"{RuntimeInformation.ProcessArchitecture} · .NET {Environment.Version}；日志目录：{AppLog.LogDirectory}";
        PrivateNetworkText = "专用网络：电脑管家没有查询接口（可在「检查环境」后按提示修复互联服务）";
        LocationText = "定位权限：电脑管家不向客户端暴露定位授权（WLAN 扫描由宿主自行处理）";
        StatusMessage = "诊断信息已刷新";
        return Task.CompletedTask;
    }

    /// <summary>应用自身的版本检查（电脑管家的 <c>update.*</c> 属于管家安装包更新，不在本产品线内）。</summary>
    private async Task CheckUpdateAsync()
    {
        IsBusy = true;
        try
        {
            var result = await UpdateService.CheckAsync().ConfigureAwait(true);
            if (result.Error is { Length: > 0 } error)
            {
                UpdateText = $"检查失败：{error}";
                StatusMessage = "检查更新失败";
                return;
            }

            UpdateText = result.HasUpdate
                ? $"发现新版本 {result.LatestVersion}（当前 {result.CurrentVersion}）"
                : $"已是最新版本（{result.CurrentVersion}）";
            StatusMessage = result.HasUpdate ? "发现新版本" : "已是最新版本";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>重连：拆掉当前后端再重新初始化。</summary>
    private async Task ReconnectAsync()
    {
        await _smart.ReconnectAsync().ConfigureAwait(true);
        StatusMessage = _smart.StatusText;
        await RefreshAsync().ConfigureAwait(true);
    }

    /// <summary>取到电脑管家的网关（没连上时先尝试连一次，<see cref="SmartShareSession.InitializeAsync"/> 幂等）。</summary>
    private async Task<SmartShareGateway?> EnsureGatewayAsync()
    {
        if (_smart.Gateway is not null)
        {
            return _smart.Gateway;
        }

        await _smart.InitializeAsync().ConfigureAwait(true);
        return _smart.Gateway;
    }

    /// <summary>读四个特性开关：<c>featureSettings.getAll</c> 的 features / settings 两段都要看。</summary>
    private static async Task<FeatureStates> ReadFeaturesAsync(SmartShareGateway gateway)
    {
        var payload = await gateway.GetAllFeatureSettingsAsync().ConfigureAwait(true);
        return FeatureStates.Parse(payload);
    }

    /// <summary>会话里已经连上的宿主路径（没连上时保留上一次探测结果）。</summary>
    private void UpdateNativeHostText()
    {
        if (_smart.HostPath is { Length: > 0 } path)
        {
            NativeHostText = $"{path}（来源：{DescribeHostSource(_smart.HostSource)}）";
        }
    }

    /// <summary>三态描述：null = 电脑管家没返回这一项。</summary>
    private static string DescribeState(bool? state) => state switch
    {
        true => "开",
        false => "关",
        null => "未知",
    };

    /// <summary>宿主来源文案（bundled = 随包产物，installed = 已装的小米电脑管家）。</summary>
    private static string DescribeHostSource(string? source) => source switch
    {
        SmartShareHostLocator.BundledSource => "随包产物",
        SmartShareHostLocator.InstalledSource => "小米电脑管家",
        _ => "未知",
    };

    /// <summary>
    /// 四个互联特性开关的快照（来自电脑管家的 <c>featureSettings.getAll</c>）。
    /// <para>
    /// 电脑管家把开关分散在两处：<c>features[]</c> 里是 <c>{key, enabled}</c> 数组，
    /// <c>settings</c> 里是按设置键分组的开关（如 <c>clipboard.switch</c>）。
    /// 读不到的项保持 <c>null</c>，界面上显示「未知」而不是当成关闭。
    /// </para>
    /// </summary>
    public sealed class FeatureStates
    {
        private FeatureStates(
            bool? fileTransferEnabled,
            bool? sharedDesktopEnabled,
            bool? clipboardEnabled,
            bool? keyboardMouseEnabled)
        {
            FileTransferEnabled = fileTransferEnabled;
            SharedDesktopEnabled = sharedDesktopEnabled;
            ClipboardEnabled = clipboardEnabled;
            KeyboardMouseEnabled = keyboardMouseEnabled;
        }

        /// <summary>全未知（还没读过电脑管家）。</summary>
        public static FeatureStates Empty { get; } = new(null, null, null, null);

        /// <summary>文件互传开关。</summary>
        public bool? FileTransferEnabled { get; }

        /// <summary>共享桌面开关。</summary>
        public bool? SharedDesktopEnabled { get; }

        /// <summary>跨设备剪贴板开关。</summary>
        public bool? ClipboardEnabled { get; }

        /// <summary>键鼠共享开关。</summary>
        public bool? KeyboardMouseEnabled { get; }

        /// <summary>解析 <c>featureSettings.getAll</c> 的返回体。</summary>
        public static FeatureStates Parse(JsonNode? payload)
        {
            var features = new Dictionary<string, bool>(StringComparer.Ordinal);
            var settings = new Dictionary<string, bool>(StringComparer.Ordinal);
            bool? globalEnabled = null;

            foreach (var node in EnumeratePayloads(payload))
            {
                if (globalEnabled is null && node["globalEnabled"] is not null)
                {
                    globalEnabled = SmartShareJson.ReadToggle(node, "globalEnabled");
                }

                if (node["features"] is JsonArray array)
                {
                    foreach (var item in array)
                    {
                        if (item is not JsonObject entry || entry["enabled"] is null)
                        {
                            continue;
                        }

                        var key = ReadText(entry["key"]);
                        if (!string.IsNullOrWhiteSpace(key))
                        {
                            features[key] = SmartShareJson.ReadToggle(entry, "enabled");
                        }
                    }
                }

                if (node["settings"] is JsonObject map)
                {
                    foreach (var pair in map)
                    {
                        if (pair.Value is not JsonObject entry || entry["enabled"] is null)
                        {
                            continue;
                        }

                        settings[pair.Key] = SmartShareJson.ReadToggle(entry, "enabled");
                    }
                }
            }

            // 电脑管家的剪贴板口径：剪贴板同步 = 互联总开关 && clipboard.switch
            bool? clipboard = null;
            if (settings.TryGetValue(SettingClipboardSwitch, out var clipboardSwitch))
            {
                clipboard = (globalEnabled ?? true) && clipboardSwitch;
            }

            return new FeatureStates(
                Lookup(features, FeatureFileTransfer),
                Lookup(features, FeatureSharedDesktop),
                clipboard ?? Lookup(features, FeatureClipboard),
                Lookup(features, FeatureKeyboardMouse));
        }

        /// <summary>取一个开关；读不到返回 null（界面显示未知）。</summary>
        private static bool? Lookup(IReadOnlyDictionary<string, bool> features, string key)
            => features.TryGetValue(key, out var enabled) ? enabled : null;

        /// <summary>
        /// 电脑管家可能把内容放在根 / result / data / result.data 四个位置，逐个看
        /// （与 <c>InterconnectFeatureSettingsProtocol.EnumeratePayloads</c> 同一口径）。
        /// </summary>
        private static IEnumerable<JsonObject> EnumeratePayloads(JsonNode? payload)
        {
            if (payload is not JsonObject root)
            {
                yield break;
            }

            yield return root;

            if (root["result"] is JsonObject result)
            {
                yield return result;

                if (result["data"] is JsonObject nested)
                {
                    yield return nested;
                }
            }

            if (root["data"] is JsonObject data)
            {
                yield return data;
            }
        }

        /// <summary>读字符串字段（值不是字符串时按空处理）。</summary>
        private static string? ReadText(JsonNode? node)
            => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    }
}
