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
/// 只展示后端真实提供的能力：早期原生后端专属的隐私协议、环境体检、防火墙放行与
/// 自定义宿主路径已随原生后端一并移除。
/// </para>
/// </summary>
public sealed class InterconnectSettingsViewModel : ObservableObject
{
    private string _statusMessage = "正在读取互联服务状态…";
    private string _notificationText = "未发送测试通知";
    private string _receiveDirectoryText = "尚未读取";
    private string _downloadDirectoryText = "尚未读取";
    private string _localDeviceNameText = string.Empty;
    private string _fileTransferSettingsStatus = string.Empty;
    private string _featureSettingsStatus = "尚未读取功能设置";
    private bool _sharedDesktopTaskbarEntryEnabled;
    private bool _applyingFeatureSettings;
    private string _clipboardShortcutText = "尚未读取";
    private string _sharedDesktopBackShortcutText = "Alt+B";
    private string _sharedDesktopHomeShortcutText = "Alt+H";
    private string _sharedDesktopRecentShortcutText = "Alt+R";
    private bool _sharedDesktopWlanPreferred;
    private bool _sharedDesktopTitleVisible = true;

    public InterconnectSettingsViewModel()
    {
        ReconnectCommand = TrackAsync(ReconnectAsync, () => !IsReconnecting, ShowError);
        TestNotificationCommand = TrackAsync(TestNotificationAsync, () => IsAvailable, ShowError);
        RefreshCommand = TrackAsync(RefreshAsync, () => !IsReconnecting, ShowError);
        OpenReceiveFolderCommand = TrackAsync(OpenReceiveFolderAsync, () => !IsReconnecting, ShowError);
        SaveLocalDeviceNameCommand = TrackAsync(SaveLocalDeviceNameAsync, () => !IsReconnecting, ShowError);
        SaveClipboardShortcutCommand = TrackAsync(SaveClipboardShortcutAsync, () => !IsReconnecting, ShowError);
        SaveSharedDesktopShortcutsCommand = TrackAsync(
            SaveSharedDesktopShortcutsAsync, () => !IsReconnecting, ShowError);
        ResetSharedDesktopShortcutsCommand = TrackAsync(
            ResetSharedDesktopShortcutsAsync, () => !IsReconnecting, ShowError);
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

    /// <summary>本机在小米互传里显示的名称（可编辑，来源于 <c>midrop.getDeviceName</c>）。</summary>
    public string LocalDeviceNameText
    {
        get => _localDeviceNameText;
        set => SetProperty(ref _localDeviceNameText, value);
    }

    /// <summary>接收目录 / 本机名称的最近一次保存结果。</summary>
    public string FileTransferSettingsStatus
    {
        get => _fileTransferSettingsStatus;
        private set => SetProperty(ref _fileTransferSettingsStatus, value);
    }

    /// <summary>功能设置的最近一次读取结果。</summary>
    public string FeatureSettingsStatus
    {
        get => _featureSettingsStatus;
        private set => SetProperty(ref _featureSettingsStatus, value);
    }

    /// <summary>打开接收目录（宿主给的路径，不自己拼）。</summary>
    public ICommand OpenReceiveFolderCommand { get; }

    /// <summary>保存本机在小米互传里显示的名称（<c>midrop.setDeviceName</c>）。</summary>
    public ICommand SaveLocalDeviceNameCommand { get; }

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
            await RefreshDeviceNameAsync(client).ConfigureAwait(true);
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
    /// <summary>读本机互传名称；老版本宿主没有这个方法时保持空，不打扰用户。</summary>
    private async Task RefreshDeviceNameAsync(InterconnectClient client)
    {
        try
        {
            LocalDeviceNameText = await client.GetLocalDeviceNameAsync().ConfigureAwait(true) ?? string.Empty;
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            LocalDeviceNameText = string.Empty;
        }
    }

    /// <summary>保存本机在小米互传里显示的名称（<c>midrop.setDeviceName</c>）。</summary>
    private async Task SaveLocalDeviceNameAsync()
    {
        var client = AppServices.Interconnect.Client;
        if (client is null || !AppServices.Interconnect.IsConnected)
        {
            FileTransferSettingsStatus = "未连接互联服务，无法保存本机名称";
            return;
        }

        var name = LocalDeviceNameText.Trim();
        if (name.Length == 0)
        {
            FileTransferSettingsStatus = "本机名称不能为空";
            return;
        }

        try
        {
            var receipt = await client.SetLocalDeviceNameAsync(name).ConfigureAwait(true);
            FileTransferSettingsStatus = receipt.Accepted
                ? $"已保存本机名称：{name}"
                : $"保存失败：{receipt.Reason ?? "宿主拒绝"}";
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            FileTransferSettingsStatus = $"保存失败：{ex.Message}";
        }
    }

    /// <summary>改互传接收目录（设置页的目录选择器调用，<c>midrop.setDownloadFolder</c>）。</summary>
    public async Task<bool> SetReceiveFolderAsync(string folder)
    {
        var client = AppServices.Interconnect.Client;
        if (client is null || !AppServices.Interconnect.IsConnected)
        {
            FileTransferSettingsStatus = "未连接互联服务，无法修改接收目录";
            return false;
        }

        try
        {
            var receipt = await client.SetFileTransferFolderAsync(folder).ConfigureAwait(true);
            if (!receipt.Accepted)
            {
                FileTransferSettingsStatus = $"设置接收目录失败：{receipt.Reason ?? "宿主拒绝"}";
                return false;
            }

            // 宿主可能把路径规范化（去尾斜杠、换真实大小写），回读一次显示真实值
            var actual = await client.GetFileTransferFolderAsync().ConfigureAwait(true);
            ReceiveDirectoryText = string.IsNullOrWhiteSpace(actual) ? folder : actual!;
            FileTransferSettingsStatus = $"接收目录已改为：{ReceiveDirectoryText}";
            return true;
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            FileTransferSettingsStatus = $"设置接收目录失败：{ex.Message}";
            return false;
        }
    }

    private async Task OpenReceiveFolderAsync()
    {        var client = AppServices.Interconnect.Client;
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
