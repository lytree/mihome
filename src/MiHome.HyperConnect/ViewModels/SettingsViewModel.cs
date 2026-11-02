using System.Windows.Input;
using MiHome.HyperConnect.Mvvm;
using MiHome.HyperConnect.Services;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Hosting;
using MiHome.Interconnect.Protocol;

namespace MiHome.HyperConnect.ViewModels;

/// <summary>设置页：账号、服务开关、环境自检、数据来源切换。</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly InterconnectSession _session = AppServices.Session;
    private readonly SettingsService _settings = AppServices.Settings;
    private readonly NotificationService _notifications = AppServices.Notifications;

    private FeatureSettings? _features;
    private AccountStatus? _account;
    private NetworkStatus? _network;
    private string _statusMessage = "就绪";
    private string _envText = string.Empty;
    private string _nativeHostText = "尚未检测";
    private bool _isBusy;
    private bool _useMock;
    private bool _embedMirrorWindow;
    private string _notificationText = "未初始化";
    private string _updateText = "尚未检查";
    private string _platformText = "尚未读取";
    private string _privateNetworkText = "尚未读取";
    private string _locationText = "尚未读取";

    public SettingsViewModel()
    {
        _useMock = _settings.UseMockService;
        _embedMirrorWindow = _settings.EmbedMirrorWindow;

        RefreshCommand = TrackAsync(RefreshAsync, () => !IsBusy, ShowError);
        CheckEnvCommand = TrackAsync(CheckEnvAsync, () => !IsBusy, ShowError);
        DetectNativeHostCommand = TrackAsync(DetectNativeHostAsync, () => !IsBusy, ShowError);
        LoginCommand = TrackAsync(LoginAsync, () => !IsBusy, ShowError);
        LogoutCommand = TrackAsync(LogoutAsync, () => !IsBusy, ShowError);
        AcceptPrivacyCommand = TrackAsync(AcceptPrivacyAsync, () => !IsBusy, ShowError);
        ReconnectCommand = TrackAsync(ReconnectAsync, () => !IsBusy, ShowError);
        ToggleFileTransferCommand = TrackAsync(() => SetFeatureAsync("fileTransferEnabled", !(Features?.FileTransferEnabled ?? false)), () => !IsBusy, ShowError);
        ToggleSharedDesktopCommand = TrackAsync(() => SetFeatureAsync("sharedDesktopEnabled", !(Features?.SharedDesktopEnabled ?? false)), () => !IsBusy, ShowError);
        ToggleClipboardCommand = TrackAsync(() => SetFeatureAsync("crossDeviceClipboardEnabled", !(Features?.CrossDeviceClipboardEnabled ?? false)), () => !IsBusy, ShowError);
        ToggleKeyboardMouseCommand = TrackAsync(() => SetFeatureAsync("keyboardMouseShareEnabled", !(Features?.KeyboardMouseShareEnabled ?? false)), () => !IsBusy, ShowError);
        TestNotificationCommand = TrackAsync(TestNotification, () => !IsBusy, ShowError);
        CheckUpdateCommand = TrackAsync(CheckUpdateAsync, () => !IsBusy, ShowError);
        RefreshDiagnosticsCommand = TrackAsync(RefreshDiagnosticsAsync, () => !IsBusy, ShowError);
    }

    public FeatureSettings? Features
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
                OnPropertyChanged(nameof(ServiceName));
                OnPropertyChanged(nameof(ServiceDescription));
                OnPropertyChanged(nameof(SaveDirectory));
            }
        }
    }

    public bool FileTransferEnabled => Features?.FileTransferEnabled ?? false;

    public bool SharedDesktopEnabled => Features?.SharedDesktopEnabled ?? false;

    public bool ClipboardEnabled => Features?.CrossDeviceClipboardEnabled ?? false;

    public bool KeyboardMouseEnabled => Features?.KeyboardMouseShareEnabled ?? false;

    /// <summary>ToggleSwitch 双向绑定用：值变化即写回原生设置。</summary>
    public bool FileTransferOn
    {
        get => FileTransferEnabled;
        set
        {
            if (value != FileTransferEnabled)
            {
                _ = SetFeatureAsync("fileTransferEnabled", value);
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
                _ = SetFeatureAsync("sharedDesktopEnabled", value);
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
                _ = SetFeatureAsync("crossDeviceClipboardEnabled", value);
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
                _ = SetFeatureAsync("keyboardMouseShareEnabled", value);
            }
        }
    }

    public string ServiceName => Features?.ServiceName ?? "小米互联服务";

    public string ServiceDescription => Features?.ServiceDescription ?? string.Empty;

    /// <summary>文件接收保存目录（<c>fileTransferSaveDirectory</c>）。</summary>
    public string SaveDirectory => Features?.FileTransferSaveDirectory ?? "未设置（使用原生默认目录）";

    /// <summary>由设置页的文件夹选择器调用：写回原生特性开关。</summary>
    public async Task SetSaveDirectoryAsync(string path)
    {
        var client = _session.Client;
        if (client is null)
        {
            StatusMessage = "尚未连接互联服务";
            return;
        }

        try
        {
            var result = await client
                .SetFeatureSettingAsync("fileTransferSaveDirectory", System.Text.Json.Nodes.JsonValue.Create(path))
                .ConfigureAwait(true);
            StatusMessage = result is { Accepted: true } ? $"已设置保存目录：{path}" : $"设置失败：{result?.Reason}";
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    public AccountStatus? Account
    {
        get => _account;
        private set
        {
            if (SetProperty(ref _account, value))
            {
                OnPropertyChanged(nameof(AccountText));
            }
        }
    }

    public string AccountText => Account is { LoggedIn: true }
        ? Account.DisplayName ?? Account.UserId ?? "已登录"
        : "未登录";

    public NetworkStatus? Network
    {
        get => _network;
        private set
        {
            if (SetProperty(ref _network, value))
            {
                OnPropertyChanged(nameof(NetworkText));
            }
        }
    }

    public string NetworkText => Network is null
        ? "未知"
        : $"{Network.NetworkType ?? "网络"}{(Network.HotspotActive ? "（热点）" : string.Empty)} · {Network.Ssid ?? "未连接"}";

    /// <summary>数据来源：true=Mock，false=原生管道。</summary>
    public bool UseMock
    {
        get => _useMock;
        set
        {
            if (!SetProperty(ref _useMock, value))
            {
                return;
            }

            _ = SwitchSourceAsync(value);
        }
    }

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
            App.MainWindow?.ApplyThemePreference();
            StatusMessage = mode switch
            {
                "light" => "已切换为浅色主题",
                "dark" => "已切换为深色主题",
                _ => "已切换为跟随系统主题",
            };
        }
    }

    /// <summary>电脑管家后端是否强制使用 Mock（对应 <c>settings.UseSmartShareMock</c>）。</summary>
    public bool UseSmartShareMock
    {
        get => _settings.UseSmartShareMock;
        set
        {
            if (value == _settings.UseSmartShareMock)
            {
                return;
            }

            _ = SwitchSmartShareSourceAsync(value);
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    /// <summary>原生宿主（MiPcContinuity.exe）路径与命中来源。</summary>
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

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public ICommand RefreshCommand { get; }

    public ICommand CheckEnvCommand { get; }

    public ICommand DetectNativeHostCommand { get; }

    public ICommand LoginCommand { get; }

    public ICommand LogoutCommand { get; }

    public ICommand AcceptPrivacyCommand { get; }

    public ICommand ReconnectCommand { get; }

    public ICommand ToggleFileTransferCommand { get; }

    public ICommand ToggleSharedDesktopCommand { get; }

    public ICommand ToggleClipboardCommand { get; }

    public ICommand ToggleKeyboardMouseCommand { get; }

    public ICommand TestNotificationCommand { get; }

    public ICommand CheckUpdateCommand { get; }

    public ICommand RefreshDiagnosticsCommand { get; }

    /// <summary>手机通知同步到电脑（<c>interconnect.notify.show</c>）。</summary>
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

    /// <summary>更新检查结果（原生返回体原样展示）。</summary>
    public string UpdateText
    {
        get => _updateText;
        private set => SetProperty(ref _updateText, value);
    }

    public string PlatformText
    {
        get => _platformText;
        private set => SetProperty(ref _platformText, value);
    }

    public string PrivateNetworkText
    {
        get => _privateNetworkText;
        private set => SetProperty(ref _privateNetworkText, value);
    }

    public string LocationText
    {
        get => _locationText;
        private set => SetProperty(ref _locationText, value);
    }

    public async Task RefreshAsync()
    {
        // 通知能力只依赖 WinRT 注册结果，与原生宿主是否在线无关：先刷新，断线时也能看到状态
        UpdateNotificationStatus();

        var client = _session.Client;
        if (client is null)
        {
            StatusMessage = "尚未连接互联服务";
            return;
        }

        IsBusy = true;
        try
        {
            Features = await client.GetFeatureSettingsAsync().ConfigureAwait(true);
            Account = await client.GetAccountStatusAsync().ConfigureAwait(true);
            Network = await client.GetNetworkStatusAsync().ConfigureAwait(true);
            StatusMessage = "设置已刷新";
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            NativeHostText = _session.NativeHostPath is { } path
                ? $"{path}（来源：{_session.NativeHostSource ?? "unknown"}）"
                : NativeHostText;
        }
    }

    /// <summary>系统通知可用性（WinRT 注册失败时给出原因，不影响其它设置项）。</summary>
    private void UpdateNotificationStatus()
        => NotificationText = _notifications.IsAvailable
            ? "系统通知可用"
            : $"系统通知不可用：{_notifications.LastError ?? "未注册（未打包或系统不支持）"}";

    /// <summary>重新探测 MiPcContinuity.exe（注册表 → 电脑管家安装目录 → 标准目录扫描）。</summary>
    private Task DetectNativeHostAsync()
    {
        var location = NativeHostLocator.Locate(new NativeHostLocateOptions
        {
            ConfiguredPath = _settings.NativeHostPath,
        });

        if (location is null)
        {
            NativeHostText = "未找到 MiPcContinuity.exe（请安装小米互联服务，或在设置里填写路径）";
            StatusMessage = "原生宿主未找到";
            return Task.CompletedTask;
        }

        NativeHostText = $"{location.Path}（来源：{location.Source}）";
        StatusMessage = "已定位原生宿主";
        return Task.CompletedTask;
    }

    private async Task CheckEnvAsync()
    {
        var client = _session.Client;
        if (client is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await client.CheckEnvAsync().ConfigureAwait(true);
            EnvText = result is null
                ? "未获取到环境信息"
                : $"Wi-Fi：{(result.WifiEnabled ? "开" : "关")}，蓝牙：{(result.BluetoothEnabled ? "开" : "关")}，"
                    + $"账号：{(result.AccountLoggedIn ? "已登录" : "未登录")}，互联：{(result.InterconnectEnabled ? "已启用" : "未启用")}";

            StatusMessage = result?.AllReady == true ? "环境检查通过" : "环境检查存在待修复项";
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

    private async Task LoginAsync()
    {
        var client = _session.Client;
        if (client is null)
        {
            return;
        }

        try
        {
            var result = await client.LoginAsync().ConfigureAwait(true);
            StatusMessage = result is { Accepted: true } ? "登录请求已发出" : $"登录失败：{result?.Reason}";
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private async Task LogoutAsync()
    {
        var client = _session.Client;
        if (client is null)
        {
            return;
        }

        try
        {
            var result = await client.LogoutAsync().ConfigureAwait(true);
            StatusMessage = result is { Accepted: true } ? "已退出登录" : $"退出失败：{result?.Reason}";
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private async Task AcceptPrivacyAsync()
    {
        var client = _session.Client;
        if (client is null)
        {
            return;
        }

        try
        {
            var result = await client.AcceptPrivacyConsentAsync().ConfigureAwait(true);
            StatusMessage = result is { Accepted: true } ? "已接受隐私协议" : $"提交失败：{result?.Reason}";
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private async Task SetFeatureAsync(string key, bool value)
    {
        var client = _session.Client;
        if (client is null)
        {
            return;
        }

        try
        {
            var result = await client.SetFeatureSettingAsync(key, value).ConfigureAwait(true);
            StatusMessage = result is { Accepted: true } ? $"已更新 {key}" : $"更新失败：{result?.Reason}";
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (MiHome.Interconnect.InterconnectException ex)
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

        _notifications.Show("测试通知", "小米互联服务的通知通道正常。", "test");
        NotificationText = "系统通知可用；已发送一条测试通知";
        StatusMessage = "测试通知已发送";
        return Task.CompletedTask;
    }

    /// <summary>检查更新（<c>interconnect.checkUpdate</c>，TASK 类 60s 超时）。</summary>
    private async Task CheckUpdateAsync()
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
            var result = await client.CheckUpdateAsync().ConfigureAwait(true);
            if (result is null)
            {
                UpdateText = "原生宿主未返回更新信息";
                StatusMessage = "更新检查完成";
                return;
            }

            var json = result.ToJsonString();
            UpdateText = json.Length <= 800 ? json : json[..800] + "…";
            StatusMessage = "更新检查完成";
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            UpdateText = "更新检查失败";
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>平台 / 私有网络 / 定位授权的诊断信息。</summary>
    private async Task RefreshDiagnosticsAsync()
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
            var platform = await client.GetPlatformStatusAsync().ConfigureAwait(true);
            PlatformText = platform is null
                ? "未返回平台状态"
                : $"平台：{platform.Platform} · 宿主：{platform.HostVersion} · 协议：{platform.ProtocolVersion} · "
                    + $"可用性：{platform.Availability} · 原生宿主：{(platform.NativeHostAvailable ? "可用" : "不可用")}";

            var privateNetwork = await client.GetPrivateNetworkStatusAsync().ConfigureAwait(true);
            PrivateNetworkText = privateNetwork is null
                ? "未返回私有网络状态"
                : $"类型：{privateNetwork.Type ?? "未知"} · 私有网络 A/B：{(privateNetwork.IsPrivateNetworkAorB ? "是" : "否")}";

            var location = await client.GetLocationAuthorizationStatusAsync().ConfigureAwait(true);
            LocationText = location is null
                ? "未返回定位授权状态"
                : $"授权：{location.Authorization} · 可请求：{(location.CanRequest ? "是" : "否")}";

            StatusMessage = "诊断信息已刷新";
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

    private async Task SwitchSourceAsync(bool useMock)
    {
        IsBusy = true;
        try
        {
            if (useMock)
            {
                await _session.SwitchToMockAsync().ConfigureAwait(true);
            }
            else
            {
                await _session.ReconnectNativeAsync().ConfigureAwait(true);
            }

            StatusMessage = useMock ? "已切换到 Mock 服务" : "已切换到原生服务";
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ReconnectAsync()
    {
        _useMock = _settings.UseMockService;
        OnPropertyChanged(nameof(UseMock));
        await _session.InitializeAsync().ConfigureAwait(true);
        await RefreshAsync().ConfigureAwait(true);
    }

    private async Task SwitchSmartShareSourceAsync(bool useMock)
    {
        IsBusy = true;
        try
        {
            await AppServices.SmartShare.SwitchSourceAsync(useMock).ConfigureAwait(true);
            OnPropertyChanged(nameof(UseSmartShareMock));
            StatusMessage = useMock
                ? "电脑管家数据源已切换为 Mock"
                : "电脑管家数据源已切换为原生管道";
        }
        catch (Exception ex)
        {
            OnPropertyChanged(nameof(UseSmartShareMock));
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ShowError(Exception ex) => StatusMessage = ex.Message;
}
