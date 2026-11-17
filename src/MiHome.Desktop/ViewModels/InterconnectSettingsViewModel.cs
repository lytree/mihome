using System.ComponentModel;
using System.Text.Json.Nodes;
using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Xpm;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 设置页「设备互联」区块：展示小米电脑管家后端的连接状态、宿主位置与互传目录。
/// <para>
/// 只展示后端真实提供的能力：HyperConnect 专属的隐私协议、环境体检、防火墙放行与
/// 自定义宿主路径已随原生后端一并移除。
/// </para>
/// </summary>
public sealed class InterconnectSettingsViewModel : ObservableObject
{
    private string _statusMessage = "正在读取互联服务状态…";
    private string _notificationText = "未发送测试通知";
    private string _receiveDirectoryText = "尚未读取";
    private string _downloadDirectoryText = "尚未读取";
    private string _featureSettingsStatus = "尚未读取功能设置";
    private bool _sharedDesktopTaskbarEntryEnabled;
    private bool _applyingFeatureSettings;
    private string _clipboardShortcutText = "尚未读取";
    private string _sharedDesktopBackShortcutText = "Alt+B";
    private string _sharedDesktopHomeShortcutText = "Alt+H";
    private string _sharedDesktopRecentShortcutText = "Alt+R";
    private bool _sharedDesktopWlanPreferred;
    private bool _sharedDesktopTitleVisible = true;
    private InterconnectEnvironment? _environment;
    private string _xpmInstallText = "尚未检测";
    private string _hostProcessText = "尚未检测";
    private string _serviceStatusText = "尚未检测";
    private string _serviceDetailText = string.Empty;
    private string _miServiceText = "尚未检测";
    private string _hyperConnectText = "尚未检测";
    private string _aiServiceText = "尚未检测";
    private string _environmentStatusText = "正在检测互联运行环境…";
    private string _hostUpdateStatus = "尚未检查小米电脑管家更新";
    private bool _hasHostUpdate;
    private string _latestHostVersion = string.Empty;
    private bool _isCleaningUp;

    public InterconnectSettingsViewModel()
    {
        ReconnectCommand = TrackAsync(ReconnectAsync, () => !IsReconnecting, ShowError);
        TestNotificationCommand = TrackAsync(TestNotificationAsync, () => IsAvailable, ShowError);
        RefreshCommand = TrackAsync(RefreshAsync, () => !IsReconnecting, ShowError);
        OpenReceiveFolderCommand = TrackAsync(OpenReceiveFolderAsync, () => !IsReconnecting, ShowError);
        SaveClipboardShortcutCommand = TrackAsync(SaveClipboardShortcutAsync, () => !IsReconnecting, ShowError);
        SaveSharedDesktopShortcutsCommand = TrackAsync(
            SaveSharedDesktopShortcutsAsync, () => !IsReconnecting, ShowError);
        ResetSharedDesktopShortcutsCommand = TrackAsync(
            ResetSharedDesktopShortcutsAsync, () => !IsReconnecting, ShowError);
        RefreshEnvironmentCommand = TrackAsync(RefreshEnvironmentAsync, () => true, ShowEnvironmentError);
        CheckHostUpdateCommand = TrackAsync(CheckHostUpdateAsync, () => !IsReconnecting, ShowHostUpdateError);
        DownloadHostUpdateCommand = TrackAsync(
            DownloadHostUpdateAsync, () => HasHostUpdate && !IsReconnecting, ShowHostUpdateError);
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
        AppServices.Interconnect.HostUpdateChecked -= OnHostUpdateChecked;
        AppServices.Interconnect.HostUpdateChecked += OnHostUpdateChecked;
        RaiseAll();
        _ = RefreshFeatureSettingsAsync();
        _ = RefreshEnvironmentAsync();
    }

    /// <summary>控件 Unloaded 时解绑。</summary>
    public void Detach()
    {
        AppServices.Interconnect.StateChanged -= OnInterconnectStateChanged;
        AppServices.Interconnect.LinkHealthChanged -= OnLinkHealthChanged;
        AppServices.Interconnect.HostUpdateChecked -= OnHostUpdateChecked;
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

    /// <summary>页头一行：互联会话状态（连接 / 未连接 + 原因）。</summary>
    public string HostStatusText => AppServices.Interconnect.IsConnected
        ? $"已连接（{AppServices.Interconnect.StatusText}）"
        : $"未连接（{AppServices.Interconnect.LastError ?? AppServices.Interconnect.StatusText}）";

    /// <summary>连接卡片标题：按实际后端显示。</summary>
    public string BackendTitle => AppServices.Interconnect.Backend switch
    {
        InterconnectBackend.Xpm => "小米电脑管家 · SmartShare 互联服务",
        _ => "互联服务（未连接）",
    };

    /// <summary>宿主路径与定位来源；未找到时给出原因。</summary>
    public string HostLocationText => AppServices.Interconnect.HostLocationDescription;

    public string PlatformText =>
        $"Windows {Environment.OSVersion.Version} · {(Environment.Is64BitProcess ? "x64" : "x86")}";

    public string LogDirectoryText => AppLog.LogDirectory;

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

    /// <summary>功能设置的最近一次读取结果。</summary>
    public string FeatureSettingsStatus
    {
        get => _featureSettingsStatus;
        private set => SetProperty(ref _featureSettingsStatus, value);
    }

    /// <summary>打开接收目录（宿主给的路径，不自己拼）。</summary>
    public ICommand OpenReceiveFolderCommand { get; }

    /// <summary>原生「打开剪贴板面板」快捷键，如 <c>Alt+V</c>（XPM state=10）。</summary>
    public string ClipboardShortcutText
    {
        get => _clipboardShortcutText;
        set => SetProperty(ref _clipboardShortcutText, value);
    }

    /// <summary>妙享桌面返回上级快捷键（默认 <c>Alt+B</c>）。</summary>
    public string SharedDesktopBackShortcutText
    {
        get => _sharedDesktopBackShortcutText;
        set => SetProperty(ref _sharedDesktopBackShortcutText, value);
    }

    /// <summary>妙享桌面回到桌面快捷键（默认 <c>Alt+H</c>）。</summary>
    public string SharedDesktopHomeShortcutText
    {
        get => _sharedDesktopHomeShortcutText;
        set => SetProperty(ref _sharedDesktopHomeShortcutText, value);
    }

    /// <summary>妙享桌面最近任务快捷键（默认 <c>Alt+R</c>）。</summary>
    public string SharedDesktopRecentShortcutText
    {
        get => _sharedDesktopRecentShortcutText;
        set => SetProperty(ref _sharedDesktopRecentShortcutText, value);
    }

    /// <summary>保存三个妙享桌面快捷键（逐个冲突校验后下发）。</summary>
    public ICommand SaveSharedDesktopShortcutsCommand { get; }

    /// <summary>妙享桌面是否优先走局域网互联（XPM <c>desktop.get/setCanSupportWlan</c>）。</summary>
    public bool SharedDesktopWlanPreferred
    {
        get => _sharedDesktopWlanPreferred;
        set
        {
            if (!SetProperty(ref _sharedDesktopWlanPreferred, value) || _applyingFeatureSettings)
            {
                return;
            }

            _ = SaveFeatureToggleAsync(
                "sharedDesktopWlanPreferred",
                JsonValue.Create(value),
                value ? "已开启优先局域网互联" : "已关闭优先局域网互联");
        }
    }

    /// <summary>妙享桌面投屏窗口是否显示标题栏（XPM <c>desktop.get/setTitleState</c>）。</summary>
    public bool SharedDesktopTitleVisible
    {
        get => _sharedDesktopTitleVisible;
        set
        {
            if (!SetProperty(ref _sharedDesktopTitleVisible, value) || _applyingFeatureSettings)
            {
                return;
            }

            _ = SaveFeatureToggleAsync(
                "sharedDesktopTitleVisible",
                JsonValue.Create(value),
                value ? "妙享桌面标题栏已显示" : "妙享桌面标题栏已隐藏");
        }
    }

    /// <summary>保存剪贴板快捷键（先做冲突校验，再下发）。</summary>
    public ICommand SaveClipboardShortcutCommand { get; }

    /// <summary>恢复妙享桌面三个快捷键的默认值。</summary>
    public ICommand ResetSharedDesktopShortcutsCommand { get; }

    /// <summary>
    /// 妙享桌面：投屏时是否在任务栏显示入口（XPM <c>desktop.get/setTaskbarSwitch</c>）。
    /// 读取时只回填，不触发写回；用户拨动才下发。
    /// </summary>
    public bool SharedDesktopTaskbarEntryEnabled
    {
        get => _sharedDesktopTaskbarEntryEnabled;
        set
        {
            if (!SetProperty(ref _sharedDesktopTaskbarEntryEnabled, value) || _applyingFeatureSettings)
            {
                return;
            }

            _ = SaveSharedDesktopTaskbarEntryAsync(value);
        }
    }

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

    /// <summary>读取功能设置并落到本 VM（连不上时只提示，不崩）。</summary>
    public async Task RefreshFeatureSettingsAsync()
    {
        var client = AppServices.Interconnect.Client;
        if (client is null || !AppServices.Interconnect.IsConnected)
        {
            FeatureSettingsStatus = "未连接互联服务，功能设置不可用";
            return;
        }

        try
        {
            var settings = await client.GetFeatureSettingsAsync().ConfigureAwait(true);
            ApplyFeatureSettings(settings);
            FeatureSettingsStatus = "功能设置已同步（getFeatureSettings）";
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            FeatureSettingsStatus = $"读取功能设置失败：{ex.Message}";
        }
    }

    private void ApplyFeatureSettings(FeatureSettings settings)
    {
        _applyingFeatureSettings = true;
        try
        {
            ReceiveDirectoryText = string.IsNullOrWhiteSpace(settings.FileTransferSaveDirectory)
                ? "宿主未配置"
                : settings.FileTransferSaveDirectory;
            DownloadDirectoryText = string.IsNullOrWhiteSpace(settings.DownloadPath)
                ? "宿主未配置"
                : settings.DownloadPath;
            SharedDesktopTaskbarEntryEnabled = settings.SharedDesktopTaskbarEntryEnabled;
            SharedDesktopWlanPreferred = settings.SharedDesktopWlanPreferred;
            SharedDesktopTitleVisible = settings.SharedDesktopTitleVisible;
            ClipboardShortcutText = string.IsNullOrWhiteSpace(settings.ClipboardShortcut)
                ? "Alt+V"
                : settings.ClipboardShortcut;
            SharedDesktopBackShortcutText = Fallback(settings.SharedDesktopBackShortcut, "Alt+B");
            SharedDesktopHomeShortcutText = Fallback(settings.SharedDesktopHomeShortcut, "Alt+H");
            SharedDesktopRecentShortcutText = Fallback(settings.SharedDesktopRecentShortcut, "Alt+R");
        }
        finally
        {
            _applyingFeatureSettings = false;
        }
    }

    private async Task SaveSharedDesktopTaskbarEntryAsync(bool enabled)
    {
        var client = AppServices.Interconnect.Client;
        if (client is null || !AppServices.Interconnect.IsConnected)
        {
            FeatureSettingsStatus = "未连接互联服务，妙享桌面设置不可用";
            return;
        }

        try
        {
            var receipt = await client.SetFeatureSettingAsync(
                "sharedDesktopTaskbarEntryEnabled",
                JsonValue.Create(enabled)).ConfigureAwait(true);
            if (receipt.Accepted)
            {
                FeatureSettingsStatus = $"妙享桌面任务栏入口已{(enabled ? "开启" : "关闭")}";
            }
            else
            {
                FeatureSettingsStatus = $"保存失败：{receipt.Reason ?? "原生未受理"}";
                _applyingFeatureSettings = true;
                try
                {
                    SharedDesktopTaskbarEntryEnabled = !enabled;
                }
                finally
                {
                    _applyingFeatureSettings = false;
                }
            }
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            FeatureSettingsStatus = $"保存失败：{ex.Message}";
        }
    }

    /// <summary>优先让宿主打开接收目录（目录由宿主配置），失败再回退到本地路径。</summary>
    private async Task OpenReceiveFolderAsync()
    {
        var client = AppServices.Interconnect.Client;
        if (client is not null && AppServices.Interconnect.IsConnected)
        {
            try
            {
                var receipt = await client.OpenFileTransferFolderAsync().ConfigureAwait(true);
                if (receipt.Accepted)
                {
                    FeatureSettingsStatus = "已请求宿主打开接收目录";
                    return;
                }
            }
            catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
            {
                AppLog.Warn($"宿主打开接收目录失败，回退本地路径：{ex.Message}");
            }
        }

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
            FeatureSettingsStatus = "已用资源管理器打开接收目录";
        }
        catch (Exception ex)
        {
            FeatureSettingsStatus = $"打开目录失败：{ex.Message}";
        }
    }

    /// <summary>保存原生剪贴板快捷键：先做冲突校验，再下发 state=10。</summary>
    private async Task SaveClipboardShortcutAsync()
    {
        var client = AppServices.Interconnect.Client;
        if (client is null || !AppServices.Interconnect.IsConnected)
        {
            FeatureSettingsStatus = "未连接互联服务，快捷键不可修改";
            return;
        }

        var shortcut = ClipboardShortcutText.Trim();
        try
        {
            var receipt = await client.SetFeatureSettingAsync(
                "clipboardShortcut", JsonValue.Create(shortcut)).ConfigureAwait(true);
            if (!receipt.Accepted)
            {
                FeatureSettingsStatus = $"保存失败：{receipt.Reason ?? "原生未受理"}";
                return;
            }

            FeatureSettingsStatus = $"剪贴板快捷键已保存：{shortcut}";
            await RefreshFeatureSettingsAsync().ConfigureAwait(true);
        }
        catch (InterconnectException ex)
        {
            FeatureSettingsStatus = ex.Message;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException)
        {
            FeatureSettingsStatus = $"保存失败：{ex.Message}";
        }
    }

    /// <summary>保存单个开关；原生拒绝或冲突时回读一次，把界面拨回真实状态。</summary>
    private async Task SaveFeatureToggleAsync(string key, JsonNode value, string successText)
    {
        var client = AppServices.Interconnect.Client;
        if (client is null || !AppServices.Interconnect.IsConnected)
        {
            FeatureSettingsStatus = "未连接互联服务，设置不可修改";
            return;
        }

        try
        {
            var receipt = await client.SetFeatureSettingAsync(key, value).ConfigureAwait(true);
            if (receipt.Accepted)
            {
                FeatureSettingsStatus = successText;
                return;
            }

            FeatureSettingsStatus = $"保存失败：{receipt.Reason ?? "原生未受理"}";
            await RefreshFeatureSettingsAsync().ConfigureAwait(true);
        }
        catch (InterconnectException ex)
        {
            FeatureSettingsStatus = ex.Message;
            await RefreshFeatureSettingsAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException)
        {
            FeatureSettingsStatus = $"保存失败：{ex.Message}";
        }
    }

    /// <summary>逐个保存三个妙享桌面快捷键；任一冲突即停止并回读真实值。</summary>
    private async Task SaveSharedDesktopShortcutsAsync()
    {
        var client = AppServices.Interconnect.Client;
        if (client is null || !AppServices.Interconnect.IsConnected)
        {
            FeatureSettingsStatus = "未连接互联服务，快捷键不可修改";
            return;
        }

        (string Key, string Text)[] entries =
        [
            ("sharedDesktopBackShortcut", SharedDesktopBackShortcutText),
            ("sharedDesktopHomeShortcut", SharedDesktopHomeShortcutText),
            ("sharedDesktopRecentShortcut", SharedDesktopRecentShortcutText),
        ];

        try
        {
            foreach (var (key, text) in entries)
            {
                var receipt = await client.SetFeatureSettingAsync(
                    key, JsonValue.Create(text.Trim())).ConfigureAwait(true);
                if (!receipt.Accepted)
                {
                    FeatureSettingsStatus = $"保存失败：{receipt.Reason ?? "原生未受理"}";
                    await RefreshFeatureSettingsAsync().ConfigureAwait(true);
                    return;
                }
            }

            FeatureSettingsStatus = "妙享桌面快捷键已保存";
            await RefreshFeatureSettingsAsync().ConfigureAwait(true);
        }
        catch (InterconnectException ex)
        {
            FeatureSettingsStatus = ex.Message;
            await RefreshFeatureSettingsAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException)
        {
            FeatureSettingsStatus = $"保存失败：{ex.Message}";
        }
    }

    /// <summary>恢复妙享桌面三个快捷键默认值，再回读一次。</summary>
    private async Task ResetSharedDesktopShortcutsAsync()
    {
        var client = AppServices.Interconnect.Client;
        if (client is null || !AppServices.Interconnect.IsConnected)
        {
            FeatureSettingsStatus = "未连接互联服务，快捷键不可修改";
            return;
        }

        try
        {
            var receipt = await client.ResetSharedDesktopShortcutsAsync().ConfigureAwait(true);
            if (!receipt.Accepted)
            {
                FeatureSettingsStatus = $"恢复失败：{receipt.Reason ?? "原生未受理"}";
                return;
            }

            FeatureSettingsStatus = "妙享桌面快捷键已恢复默认";
            await RefreshFeatureSettingsAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            FeatureSettingsStatus = $"恢复失败：{ex.Message}";
        }
    }

    /// <summary>刷新运行环境监测（只读，不修改系统状态）。</summary>
    public ICommand RefreshEnvironmentCommand { get; }

    /// <summary>小米电脑管家安装状态。</summary>
    public string XpmInstallText
    {
        get => _xpmInstallText;
        private set => SetProperty(ref _xpmInstallText, value);
    }

    /// <summary><c>MiSmartShareHost.exe</c> 是否在运行。</summary>
    public string HostProcessText
    {
        get => _hostProcessText;
        private set => SetProperty(ref _hostProcessText, value);
    }

    /// <summary>6 个核心服务的运行汇总。</summary>
    public string ServiceStatusText
    {
        get => _serviceStatusText;
        private set => SetProperty(ref _serviceStatusText, value);
    }

    /// <summary>6 个核心服务的逐项状态。</summary>
    public string ServiceDetailText
    {
        get => _serviceDetailText;
        private set => SetProperty(ref _serviceDetailText, value);
    }

    /// <summary>基础服务（账号 / 管家主服务）状态。</summary>
    public string MiServiceText
    {
        get => _miServiceText;
        private set => SetProperty(ref _miServiceText, value);
    }

    /// <summary>小米互联服务（HyperConnect）安装状态；未安装时不可卸载。</summary>
    public string HyperConnectText
    {
        get => _hyperConnectText;
        private set => SetProperty(ref _hyperConnectText, value);
    }

    /// <summary>AIService 安装状态；未安装时不可卸载。</summary>
    public string AiServiceText
    {
        get => _aiServiceText;
        private set => SetProperty(ref _aiServiceText, value);
    }

    /// <summary>环境监测 / 清理的结果提示。</summary>
    public string EnvironmentStatusText
    {
        get => _environmentStatusText;
        private set => SetProperty(ref _environmentStatusText, value);
    }

    /// <summary>小米电脑管家自身更新检查的结果。</summary>
    public string HostUpdateStatusText
    {
        get => _hostUpdateStatus;
        private set => SetProperty(ref _hostUpdateStatus, value);
    }

    /// <summary>远端是否返回了比本机更新的管家版本（决定「下载更新」是否可点）。</summary>
    public bool HasHostUpdate
    {
        get => _hasHostUpdate;
        private set
        {
            if (SetProperty(ref _hasHostUpdate, value))
            {
                OnPropertyChanged(nameof(CanDownloadHostUpdate));
            }
        }
    }

    public bool CanDownloadHostUpdate => HasHostUpdate;

    /// <summary>触发小米电脑管家自身的更新检查（结果异步回来）。</summary>
    public ICommand CheckHostUpdateCommand { get; }

    /// <summary>请求小米电脑管家下载已发现的新版本安装包。</summary>
    public ICommand DownloadHostUpdateCommand { get; }

    /// <summary>是否正在执行官方卸载程序（执行期间禁用清理按钮）。</summary>
    public bool IsCleaningUp
    {
        get => _isCleaningUp;
        private set
        {
            if (!SetProperty(ref _isCleaningUp, value))
            {
                return;
            }

            OnPropertyChanged(nameof(CanUninstallHyperConnect));
            OnPropertyChanged(nameof(CanUninstallAiService));
        }
    }

    public bool CanUninstallHyperConnect => _environment?.HyperConnect is not null && !IsCleaningUp;

    public bool CanUninstallAiService => _environment?.AiService is not null && !IsCleaningUp;

    /// <summary>重新检测运行环境（服务查询走 SCM，组件只认官方安装目录）。</summary>
    public async Task RefreshEnvironmentAsync()
    {
        var snapshot = await Task.Run(InterconnectEnvironmentProbe.Probe).ConfigureAwait(true);
        _environment = snapshot;
        ApplyEnvironment(snapshot);
    }

    /// <summary>触发小米电脑管家更新检查；最新版本异步从会话的 HostUpdateChecked 回来。</summary>
    private async Task CheckHostUpdateAsync()
    {
        HostUpdateStatusText = "正在检查小米电脑管家更新…";
        HasHostUpdate = false;
        _latestHostVersion = string.Empty;

        // 当前版本来自环境探测；首次进入页面还没探测完时先补一次
        if (_environment is null)
        {
            await RefreshEnvironmentAsync().ConfigureAwait(true);
        }

        await AppServices.Interconnect.CheckHostUpdateAsync().ConfigureAwait(true);
        HostUpdateStatusText = "已发起更新检查，等待小米电脑管家返回最新版本…";
    }

    /// <summary>请求官方下载更新包；下载与安装都由小米电脑管家自己完成。</summary>
    private async Task DownloadHostUpdateAsync()
    {
        if (!HasHostUpdate)
        {
            return;
        }

        var version = _latestHostVersion;
        HostUpdateStatusText = $"正在请求小米电脑管家下载 {version}…";
        await AppServices.Interconnect.RequestHostUpdatePackageAsync().ConfigureAwait(true);
        HasHostUpdate = false;
        HostUpdateStatusText = $"已请求小米电脑管家下载 {version}，下载与安装由官方流程完成";
    }

    private void OnHostUpdateChecked(JsonNode? parameters)
        => AppServices.Post(() => ApplyHostUpdate(parameters));

    private void ApplyHostUpdate(JsonNode? parameters)
    {
        if (XpmCallbackServer.ParseHostUpdate(parameters) is not { } update)
        {
            HostUpdateStatusText = "更新检查超时，小米电脑管家未返回版本信息";
            return;
        }

        _latestHostVersion = update.Version;
        var current = _environment?.XpmVersion;
        var newer = !string.IsNullOrWhiteSpace(current) && UpdateService.IsNewer(update.Version, current);
        HasHostUpdate = newer;
        HostUpdateStatusText = newer
            ? $"发现新版本 {update.Version}（当前 {current}），可请求官方下载更新包"
            : $"已是最新版本（{update.Version}）";

        if (!string.IsNullOrWhiteSpace(update.ChangeLogs))
        {
            var logs = update.ChangeLogs!;
            HostUpdateStatusText += $"\n更新说明：{(logs.Length <= 300 ? logs : logs[..300] + "…")}";
        }
    }

    /// <summary>卸载小米互联服务（HyperConnect）：只调用它自带的卸载程序。</summary>
    public Task UninstallHyperConnectAsync() => UninstallProductAsync(_environment?.HyperConnect);

    /// <summary>卸载 AIService：只调用它自带的卸载程序。</summary>
    public Task UninstallAiServiceAsync() => UninstallProductAsync(_environment?.AiService);

    private void ApplyEnvironment(InterconnectEnvironment environment)
    {
        XpmInstallText = environment.XpmVersion is null
            ? "未检测到小米电脑管家（互联不可用）"
            : $"小米电脑管家 {environment.XpmVersion}";
        HostProcessText = environment.HostPath is null
            ? "MiSmartShareHost：不可用（未安装）"
            : environment.HostProcessId is { } processId
                ? $"MiSmartShareHost：运行中（PID {processId}）"
                : "MiSmartShareHost：未运行（连接时由 MiHome 自动拉起）";
        ServiceStatusText = $"核心服务：{environment.RunningCoreServiceCount} / {environment.CoreServices.Count} 运行中";
        ServiceDetailText = string.Join(
            Environment.NewLine,
            environment.CoreServices.Select(FormatService));
        MiServiceText =
            $"{FormatService(environment.MiService)}\n{FormatService(environment.MainService)}";
        HyperConnectText = DescribeProduct(environment.HyperConnect);
        AiServiceText = DescribeProduct(environment.AiService);
        EnvironmentStatusText = environment.AllCoreServicesRunning
            ? "核心服务齐全（连接时会由宿主按需修复缺失项）"
            : "存在未运行的核心服务：MiHome 会在连接时拉起宿主，缺失服务由宿主尝试修复";
        OnPropertyChanged(nameof(CanUninstallHyperConnect));
        OnPropertyChanged(nameof(CanUninstallAiService));
    }

    private async Task UninstallProductAsync(InterconnectProductInfo? product)
    {
        if (product is null)
        {
            EnvironmentStatusText = "未检测到可卸载的官方组件，请先刷新环境";
            return;
        }

        IsCleaningUp = true;
        EnvironmentStatusText = $"正在启动{product.DisplayName}官方卸载程序…";
        try
        {
            var process = InterconnectEnvironmentProbe.LaunchOfficialUninstaller(product);
            EnvironmentStatusText = $"已启动{product.DisplayName}官方卸载程序，请在弹出的窗口中完成卸载…";
            await process.WaitForExitAsync().ConfigureAwait(true);
            EnvironmentStatusText = $"{product.DisplayName}卸载程序已退出（代码 {process.ExitCode}），正在刷新环境…";
            await RefreshEnvironmentAsync().ConfigureAwait(true);
            EnvironmentStatusText = $"{product.DisplayName}清理完成，环境已刷新";
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            EnvironmentStatusText = "已取消管理员授权，未执行卸载";
        }
        catch (Exception ex)
        {
            EnvironmentStatusText = $"卸载失败：{ex.Message}";
        }
        finally
        {
            IsCleaningUp = false;
        }
    }

    private static string FormatService(InterconnectServiceState service) => service switch
    {
        { Installed: false } => $"{service.Name}：未安装",
        { Running: true } => $"{service.Name}：运行中",
        _ => $"{service.Name}：已安装，未运行",
    };

    private static string DescribeProduct(InterconnectProductInfo? product)
        => product is null ? "未安装" : $"{product.DisplayName} {product.Version}";

    private void ShowEnvironmentError(Exception ex) => EnvironmentStatusText = ex.Message;

    private void ShowHostUpdateError(Exception ex) => HostUpdateStatusText = ex.Message;

    private static string Fallback(string value, string fallback)
        => string.IsNullOrWhiteSpace(value) ? fallback : value;

    private async Task ReconnectAsync()
    {
        IsReconnecting = true;
        StatusMessage = $"正在重新连接{AppServices.Interconnect.BackendDisplayName}…";
        try
        {
            await AppServices.Interconnect.ReconnectAsync().ConfigureAwait(true);
            StatusMessage = HostStatusText;
            AppLog.Write($"互联重连：{HostStatusText}");
        }
        finally
        {
            IsReconnecting = false;
            RaiseAll();
        }
    }

    private Task TestNotificationAsync()
    {
        // 测试通知绕开「互传通知」开关，直接验证系统通知链路（含管理员权限 / 通知被关闭两种情况）
        var notifications = AppServices.Notifications;
        notifications.ShowTest();
        NotificationText = notifications.IsAvailable
            ? $"已发送测试通知（{DateTime.Now:HH:mm:ss}）"
            : $"系统通知不可用：{notifications.LastError ?? "未注册"}；已改用托盘气泡提示";
        return Task.CompletedTask;
    }

    private void OnInterconnectStateChanged() => AppServices.Post(RaiseAll);

    private void OnLinkHealthChanged(LinkHealthSnapshot snapshot)
        => AppServices.Post(() => OnPropertyChanged(nameof(LinkHealthText)));

    private void RaiseAll()
    {
        OnPropertyChanged(nameof(BackendTitle));
        OnPropertyChanged(nameof(HostStatusText));
        OnPropertyChanged(nameof(HostLocationText));
        OnPropertyChanged(nameof(LinkHealthText));
        OnPropertyChanged(nameof(IsAvailable));
    }

    private void ShowError(Exception ex) => StatusMessage = ex.Message;
}
