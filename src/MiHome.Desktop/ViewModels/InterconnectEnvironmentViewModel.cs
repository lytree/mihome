using System.ComponentModel;
using System.Text.Json.Nodes;
using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect.Xpm;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 「运行环境」页：只读检测小米电脑管家的安装、宿主进程与 6 个互联核心服务，
/// 并提供管家自身的更新检查与官方卸载入口。
/// <para>
/// 检测不改系统状态；清理只调用独立产品自带的官方卸载程序，不删管家文件、不改服务注册。
/// </para>
/// </summary>
public sealed class InterconnectEnvironmentViewModel : ObservableObject
{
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

    public InterconnectEnvironmentViewModel()
    {
        RefreshEnvironmentCommand = TrackAsync(RefreshEnvironmentAsync, () => true, ShowEnvironmentError);
        CheckHostUpdateCommand = TrackAsync(CheckHostUpdateAsync, () => true, ShowHostUpdateError);
        DownloadHostUpdateCommand = TrackAsync(
            DownloadHostUpdateAsync, () => HasHostUpdate, ShowHostUpdateError);
    }

    /// <summary>
    /// 控件 Loaded 时订阅更新检查结果并做一次环境探测。会话是单例，
    /// 页面每次导航都会重建，不在这里配对解绑就会一直累积处理器。
    /// </summary>
    public void Attach()
    {
        AppServices.Interconnect.HostUpdateChecked -= OnHostUpdateChecked;
        AppServices.Interconnect.HostUpdateChecked += OnHostUpdateChecked;
        _ = RefreshEnvironmentAsync();
    }

    /// <summary>控件 Unloaded 时解绑。</summary>
    public void Detach()
    {
        AppServices.Interconnect.HostUpdateChecked -= OnHostUpdateChecked;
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
}
