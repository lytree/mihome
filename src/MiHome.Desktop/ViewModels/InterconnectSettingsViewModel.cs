using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;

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

    public InterconnectSettingsViewModel()
    {
        ReconnectCommand = TrackAsync(ReconnectAsync, () => !IsReconnecting, ShowError);
        TestNotificationCommand = TrackAsync(TestNotificationAsync, () => IsAvailable, ShowError);
        RefreshCommand = TrackAsync(RefreshAsync, () => !IsReconnecting, ShowError);
        AppServices.Interconnect.StateChanged += OnInterconnectStateChanged;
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

    /// <summary>隐私同意（纯本地状态，不上报任何使用数据）。</summary>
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
            StatusMessage = value ? "已同意本地隐私说明（不上报使用数据）" : "已撤销隐私同意";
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

        RaiseAll();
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

    private void RaiseAll()
    {
        OnPropertyChanged(nameof(HostStatusText));
        OnPropertyChanged(nameof(HostLocationText));
        OnPropertyChanged(nameof(MiServiceText));
        OnPropertyChanged(nameof(IsAvailable));
    }

    private void ShowError(Exception ex) => StatusMessage = ex.Message;
}
