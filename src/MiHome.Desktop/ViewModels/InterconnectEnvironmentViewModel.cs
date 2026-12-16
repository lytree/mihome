using System.ComponentModel;
using System.Text.Json.Nodes;
using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.PcBusiness;
using MiHome.Interconnect.Xpm;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 「运行环境」页：只读检测互联后端（小米电脑管家 / 小米互联服务）的安装、宿主进程与核心服务，
/// 并提供管家自身的更新检查、服务运行管理、防火墙入向放行与官方卸载入口。
/// <para>
/// 检测不改系统状态；运行管理只启停服务（被 SYSTEM 权限拒绝时走一次 UAC 提权重试）；
/// 防火墙只改三类有明确边界的规则（补放行、删指向互联程序的拦截规则、撤销本应用建的放行规则），
/// 每次变更弹一次 UAC、做完就退出；清理只调用独立产品自带的官方卸载程序，
/// 不删管家文件、不改服务注册。
/// </para>
/// </summary>
public sealed class InterconnectEnvironmentViewModel : ObservableObject
{
    private InterconnectEnvironment? _environment;
    private string _hostProductTitle = "互联服务";
    private string _hostHintText = string.Empty;
    private string _reconnectHostToolTip = "重建互联会话，并让宿主按需拉起";
    private bool _canLoginPcAccount;
    private string _xpmInstallText = "尚未检测";
    private string _xpmAccountText = "尚未检测";
    private string _hostProcessText = "尚未检测";
    private string _serviceStatusText = "尚未检测";
    private string _serviceDetailText = string.Empty;
    private string _miServiceText = "尚未检测";
    private string _hyperConnectText = "尚未检测";
    private string _aiServiceText = "尚未检测";
    private string _environmentStatusText = "正在检测互联运行环境…";
    private string _hostUpdateStatus = "尚未检查HyperConnect 更新";
    private bool _hasHostUpdate;
    private string _latestHostVersion = string.Empty;
    private bool _isCleaningUp;
    private string[] _elevationTargets = [];
    private bool _elevationStart;
    private bool _canElevateServices;
    private FirewallInboundStatus _firewall = FirewallInboundStatus.Unavailable;
    private string _firewallStatusText = "尚未检测防火墙放行状态";
    private string _firewallProgramText = string.Empty;
    private bool _isFirewallBusy;

    public InterconnectEnvironmentViewModel()
    {
        RefreshEnvironmentCommand = TrackAsync(RefreshEnvironmentAsync, () => true, ShowEnvironmentError);
        LoginPcAccountCommand = TrackAsync(LoginPcAccountAsync, () => true, ShowEnvironmentError);
        StartServicesCommand = TrackAsync(() => SetServicesAsync(start: true), () => true, ShowEnvironmentError);
        StopServicesCommand = TrackAsync(() => SetServicesAsync(start: false), () => true, ShowEnvironmentError);
        ElevateServicesCommand = TrackAsync(
            ElevateServicesAsync, () => CanElevateServices, ShowEnvironmentError);
        ReconnectHostCommand = TrackAsync(ReconnectHostAsync, () => true, ShowEnvironmentError);
        CheckHostUpdateCommand = TrackAsync(CheckHostUpdateAsync, () => true, ShowHostUpdateError);
        DownloadHostUpdateCommand = TrackAsync(
            DownloadHostUpdateAsync, () => HasHostUpdate, ShowHostUpdateError);
        RefreshFirewallCommand = TrackAsync(RefreshFirewallAsync, () => true, ShowFirewallError);
        AllowFirewallCommand = TrackAsync(
            () => RunFirewallActionAsync(FirewallElevatedAction.Allow),
            () => CanAllowFirewall,
            ShowFirewallError);
        RemoveFirewallBlocksCommand = TrackAsync(
            () => RunFirewallActionAsync(FirewallElevatedAction.Unblock),
            () => CanRemoveFirewallBlocks,
            ShowFirewallError);
        RevokeFirewallCommand = TrackAsync(
            () => RunFirewallActionAsync(FirewallElevatedAction.Revoke),
            () => CanRevokeFirewall,
            ShowFirewallError);
        ElevateFirewallCommand = TrackAsync(
            () => RunFirewallActionAsync(FirewallElevatedAction.AllowAndUnblock),
            () => CanElevateFirewall,
            ShowFirewallError);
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

    /// <summary>
    /// 用官方小米账号登录窗登录电脑管家账号（<c>request_login</c>），完成后刷新账号态。
    /// 登录界面是官方 <c>MiUserLogon.exe</c>（独立进程、网页），不打开电脑管家主程序。
    /// </summary>
    public ICommand LoginPcAccountCommand { get; }

    /// <summary>启动未运行的核心服务与管家主服务（运行状态管理，不改服务注册）。</summary>
    public ICommand StartServicesCommand { get; }

    /// <summary>停止正在运行的核心服务与管家主服务。</summary>
    public ICommand StopServicesCommand { get; }

    /// <summary>
    /// 以管理员权限重试上一轮因为「拒绝访问」而没做成的服务启停。
    /// 只有在这种失败真的发生过、且当前不是管理员身份时才可点。
    /// </summary>
    public ICommand ElevateServicesCommand { get; }

    /// <summary>
    /// 重新拉起互联宿主（<c>MiSmartShareHost.exe</c> / <c>MiPcContinuity.exe</c>）并重建会话。
    /// <para>
    /// 平时宿主断了自己会重连（管道中断会丢连接重拉一次），但会话在启动时就失败时没有任何自动重试，
    /// 界面上原本只有「设备互联设置」里有重连入口。运行环境页直接给一个：失败原因会落到状态行。
    /// </para>
    /// </summary>
    public ICommand ReconnectHostCommand { get; }

    /// <summary>是否有需要提权重试的服务（决定「以管理员权限执行」是否可点）。</summary>
    public bool CanElevateServices
    {
        get => _canElevateServices;
        private set => SetProperty(ref _canElevateServices, value);
    }

    /// <summary>当前进程的权限说明（解释为什么会「需要管理员权限才能停止」）。</summary>
    public string PrivilegeText => ElevatedServiceRunner.IsElevated()
        ? "以管理员权限运行：核心服务启停与防火墙规则变更都可直接执行，不会再弹 UAC"
        : "以普通权限运行：停止 MAFSvr、DistributedService 等 SYSTEM 服务、以及增删防火墙规则都会被拒绝，"
          + "需点对应的「以管理员权限…」按一次 UAC（一次授权只做那一件事就退出）";

    // ---------------------------------------------------------------- 防火墙放行

    /// <summary>重新读取防火墙放行状态（只读，不弹 UAC）。</summary>
    public ICommand RefreshFirewallCommand { get; }

    /// <summary>提权给缺失的互联程序补入向放行规则。</summary>
    public ICommand AllowFirewallCommand { get; }

    /// <summary>提权删除指向互联程序的入向「阻止」规则（阻止优先于允许，不清掉放行也没用）。</summary>
    public ICommand RemoveFirewallBlocksCommand { get; }

    /// <summary>提权撤销本应用创建的放行规则（不动用户自己的规则）。</summary>
    public ICommand RevokeFirewallCommand { get; }

    /// <summary>一次 UAC 授权同时完成「补放行 + 清拦截」，用于两个待处理项都存在时。</summary>
    public ICommand ElevateFirewallCommand { get; }

    /// <summary>防火墙放行状态（一行说明：生效配置、已放行数、是否被拦截、读取失败原因）。</summary>
    public string FirewallStatusText
    {
        get => _firewallStatusText;
        private set => SetProperty(ref _firewallStatusText, value);
    }

    /// <summary>逐个互联程序的放行情况（已放行 / 未放行 / 被拦截 + 完整路径）。</summary>
    public string FirewallProgramText
    {
        get => _firewallProgramText;
        private set => SetProperty(ref _firewallProgramText, value);
    }

    /// <summary>是否有待放行的互联程序（决定「放行入向流量」是否可点）。</summary>
    public bool CanAllowFirewall => !IsFirewallBusy && _firewall.NeedsAllow;

    /// <summary>是否存在入向拦截规则（决定「删除拦截规则」是否可点）。</summary>
    public bool CanRemoveFirewallBlocks => !IsFirewallBusy && _firewall.HasBlocks;

    /// <summary>是否存在本应用创建的放行规则（决定「撤销放行规则」是否可点）。</summary>
    public bool CanRevokeFirewall => !IsFirewallBusy && _firewall.HasOwnedRules;

    /// <summary>是否还有需要一次授权就处理掉的防火墙待处理项。</summary>
    public bool CanElevateFirewall => !IsFirewallBusy && (_firewall.NeedsAllow || _firewall.HasBlocks);

    /// <summary>当前进程是否已经带管理员令牌。</summary>
    public bool IsElevated => ElevatedServiceRunner.IsElevated();

    /// <summary>「以管理员权限重启」是否可点（已经是管理员就没必要重启）。</summary>
    public bool CanRestartElevated => !IsElevated;

    /// <summary>
    /// 「默认以管理员权限运行」开关：写进设置、下次启动生效（见 <see cref="ElevatedRelaunch"/>）。
    /// 打开后防火墙与 SYSTEM 服务的操作都不再逐项弹 UAC；本次进程不会因此变身份，
    /// 要立刻生效点「以管理员权限重启」。
    /// </summary>
    public bool RunElevated
    {
        get => App.Current.Settings.RunElevated;
        set
        {
            if (App.Current.Settings.RunElevated == value)
            {
                return;
            }

            App.Current.Settings.RunElevated = value;
            SettingsStore.Save(App.Current.Settings);
            OnPropertyChanged();
            OnPropertyChanged(nameof(RunElevatedHint));
            AppLog.Write($"设置：默认以管理员权限运行 = {value}");
        }
    }

    /// <summary>开关旁边的一行说明（当前身份 / 下次启动会发生什么）。</summary>
    public string RunElevatedHint
    {
        get
        {
            if (IsElevated)
            {
                return "当前已是管理员权限运行，所有需要提权的操作都不再弹 UAC";
            }

            return RunElevated
                ? "已开启：下次启动会弹一次 UAC 换成管理员实例；本次仍是普通权限，可点「以管理员权限重启」立即生效"
                : "未开启：防火墙改规则、启停 SYSTEM 服务时每个动作各弹一次 UAC；打开后可一次性提权";
        }
    }

    /// <summary>
    /// 以管理员权限重启：拉起一份提权实例后本进程退出（窗口会重新出现，设置与登录态都不变）。
    /// 返回 <c>true</c> 表示提权实例已拉起，调用方应当退出当前进程。
    /// </summary>
    public bool TryRestartElevated()
    {
        if (IsElevated)
        {
            EnvironmentStatusText = "当前已经是管理员权限，无需重启";
            return false;
        }

        if (!ElevatedRelaunch.TryStart(out var error))
        {
            EnvironmentStatusText = error ?? "提权重启失败";
            return false;
        }

        AppLog.Write("运行环境页：以管理员权限重启");
        return true;
    }

    /// <summary>防火墙操作进行中（UAC 等待期间禁用全部防火墙按钮）。</summary>
    public bool IsFirewallBusy
    {
        get => _isFirewallBusy;
        private set
        {
            if (!SetProperty(ref _isFirewallBusy, value))
            {
                return;
            }

            OnPropertyChanged(nameof(CanAllowFirewall));
            OnPropertyChanged(nameof(CanRemoveFirewallBlocks));
            OnPropertyChanged(nameof(CanRevokeFirewall));
            OnPropertyChanged(nameof(CanElevateFirewall));
        }
    }

    /// <summary>
    /// 左上卡片的标题：装的是哪套互联后端就写哪套（小米电脑管家 / 小米互联服务）。
    /// 两套安装互斥，宿主、服务、安装目录都不同，不能统一叫「小米电脑管家」。
    /// </summary>
    public string HostProductTitle
    {
        get => _hostProductTitle;
        private set => SetProperty(ref _hostProductTitle, value);
    }

    /// <summary>卡片底部说明（安装路径由谁管理、宿主什么时候退出、和官方客户端的关系）。</summary>
    public string HostHintText
    {
        get => _hostHintText;
        private set => SetProperty(ref _hostHintText, value);
    }

    /// <summary>「重新拉起宿主」按钮的提示，跟随当前后端换宿主名。</summary>
    public string ReconnectHostToolTip
    {
        get => _reconnectHostToolTip;
        private set => SetProperty(ref _reconnectHostToolTip, value);
    }

    /// <summary>
    /// 「登录小米账号」是否可点：只有小米电脑管家提供 <c>mi_pc_business_thrift</c> 登录通道；
    /// 小米互联服务由官方客户端自己管登录，本端没有可调的登录入口。
    /// </summary>
    public bool CanLoginPcAccount
    {
        get => _canLoginPcAccount;
        private set => SetProperty(ref _canLoginPcAccount, value);
    }

    /// <summary>小米电脑管家安装状态。</summary>
    public string XpmInstallText
    {
        get => _xpmInstallText;
        private set => SetProperty(ref _xpmInstallText, value);
    }

    /// <summary>
    /// 小米电脑管家账号态：登录与否 + 当前账号 uid。
    /// 宿主只给 uid（<c>getAccountInfo</c> / <c>getUserInfo</c> 都是 method not found），没有昵称和头像。
    /// </summary>
    public string XpmAccountText
    {
        get => _xpmAccountText;
        private set => SetProperty(ref _xpmAccountText, value);
    }

    /// <summary>当前后端的宿主可执行文件是否在运行。</summary>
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

    /// <summary>HyperConnect 自身更新检查的结果。</summary>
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

    /// <summary>触发 HyperConnect 自身的更新检查（结果异步回来）。</summary>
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
        RefreshFirewall();
        await ApplyAccountAsync(snapshot).ConfigureAwait(true);
    }

    /// <summary>
    /// 打开官方小米账号登录窗并等待结果：登录窗是独立进程（<c>MiUserLogon.exe</c>，网页），
    /// 关窗或登录完成都会回包；回来后按最新回包刷新账号行。
    /// </summary>
    private async Task LoginPcAccountAsync()
    {
        // 小米互联服务的登录由官方客户端自己走，本端没有可调的登录通道，点了也没用
        if (_environment is { Backend: not InterconnectBackend.Xpm })
        {
            EnvironmentStatusText = $"{_environment.ProductName}的账号由官方客户端管理，本页不代登录";
            return;
        }

        EnvironmentStatusText = "正在打开小米账号登录窗，请在窗口中完成登录…";

        var info = await AppServices.Interconnect.RequestPcLoginAsync().ConfigureAwait(true);
        if (_environment is not null)
        {
            await ApplyAccountAsync(_environment).ConfigureAwait(true);
        }

        if (info is not { IsLoggedIn: true })
        {
            EnvironmentStatusText = "登录窗已关闭，电脑管家账号仍未登录";
            return;
        }

        // 账号刚登录成功时宿主不会立刻推设备列表事件，这里主动补一次，已打开的页随之刷新
        var deviceCount = await TryRefreshDevicesAsync().ConfigureAwait(true);
        EnvironmentStatusText = deviceCount is null
            ? "小米账号已登录，电脑管家账号态已刷新（设备列表未能刷新）"
            : $"小米账号已登录，设备列表已刷新（{deviceCount} 台）";
    }

    /// <summary>登录成功后补拉一次设备列表；失败只降级文案，不影响「已登录」这个结果。</summary>
    private static async Task<int?> TryRefreshDevicesAsync()
    {
        try
        {
            var devices = await AppServices.Interconnect.RefreshDevicesAsync().ConfigureAwait(true);
            return devices?.Count;
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException
            or OperationCanceledException or InvalidOperationException)
        {
            AppLog.Warn($"运行环境页：登录后刷新设备列表失败（{ex.Message}）");
            return null;
        }
    }

    // ---------------------------------------------------------------- 防火墙放行处理

    /// <summary>
    /// 只读刷新防火墙状态。规则枚举走 <c>HNetCfg.FwPolicy2</c>，普通权限即可，
    /// 失败时把原因写进状态行（不会让整页环境检测失败）。
    /// </summary>
    private Task RefreshFirewallAsync()
    {
        RefreshFirewall();
        return Task.CompletedTask;
    }

    private void RefreshFirewall() => ApplyFirewall(InterconnectFirewall.Check(_environment?.HostPath));

    private void ApplyFirewall(FirewallInboundStatus status)
    {
        _firewall = status;
        FirewallStatusText = status.Detail;
        FirewallProgramText = status.Programs.Count == 0
            ? "互联程序：未定位（先确认互联后端已安装）"
            : string.Join(
                Environment.NewLine,
                status.Programs.Select(program =>
                {
                    var state = status.BlockedPrograms.Contains(program, StringComparer.OrdinalIgnoreCase)
                        ? "被拦截"
                        : status.AllowedPrograms.Contains(program, StringComparer.OrdinalIgnoreCase)
                            ? "已放行"
                            : "未放行";
                    return $"{state}  {program}";
                }));

        OnPropertyChanged(nameof(CanAllowFirewall));
        OnPropertyChanged(nameof(CanRemoveFirewallBlocks));
        OnPropertyChanged(nameof(CanRevokeFirewall));
        OnPropertyChanged(nameof(CanElevateFirewall));
    }

    /// <summary>
    /// 一次提权（UAC）执行一个防火墙动作：拉起第二份 MiHome 只改规则就退出，
    /// 结果回来后重新读一遍状态（结论以复查为准，不信提权进程的自述）。
    /// </summary>
    private async Task RunFirewallActionAsync(FirewallElevatedAction action)
    {
        var (running, done, cancelled) = DescribeFirewallAction(action);

        IsFirewallBusy = true;
        try
        {
            FirewallStatusText = running;
            var outcome = await InterconnectFirewall.RunElevatedAsync(action).ConfigureAwait(true);
            RefreshFirewall();

            if (outcome.Cancelled)
            {
                FirewallStatusText = cancelled;
                return;
            }

            if (outcome.Error is { Length: > 0 } error)
            {
                FirewallStatusText = error;
                AppLog.Warn($"运行环境页：{done}失败（{error}）");
                return;
            }

            var summary = action switch
            {
                FirewallElevatedAction.Allow => $"已新增 {outcome.Allowed} 条入向放行规则",
                FirewallElevatedAction.Unblock => $"已删除 {outcome.Unblocked} 条入向拦截规则",
                FirewallElevatedAction.Revoke => $"已撤销 {outcome.Revoked} 条放行规则",
                _ => $"已新增 {outcome.Allowed} 条入向放行规则，删除 {outcome.Unblocked} 条入向拦截规则",
            };

            AppLog.Write($"运行环境页：{summary}");
            FirewallStatusText = $"{summary}。当前状态：{_firewall.Detail}";
        }
        finally
        {
            IsFirewallBusy = false;
        }
    }

    /// <summary>三个动作的三段文案：进行中 / 完成 / 被取消。</summary>
    private static (string Running, string Done, string Cancelled) DescribeFirewallAction(
        FirewallElevatedAction action) => action switch
    {
        FirewallElevatedAction.Allow => (
            "正在申请管理员权限添加入向放行规则…",
            "放行互联入向流量",
            "已取消管理员授权，未添加放行规则"),
        FirewallElevatedAction.Unblock => (
            "正在申请管理员权限删除入向拦截规则…",
            "删除入向拦截规则",
            "已取消管理员授权，拦截规则未修改"),
        FirewallElevatedAction.Revoke => (
            "正在申请管理员权限撤销放行规则…",
            "撤销放行规则",
            "已取消管理员授权，放行规则未修改"),
        _ => (
            "正在申请管理员权限放行入向流量并清理拦截规则…",
            "放行并清理拦截规则",
            "已取消管理员授权，防火墙规则未修改"),
    };

    /// <summary>
    /// 读电脑管家账号态并拼一行文案。两条链路，前者是管家 WPF 外壳自己的取法：
    /// <list type="number">
    /// <item><c>mi_pc_business_thrift</c> 的 <c>get_login_info</c> —— 有昵称、头像地址、uid；</item>
    /// <item>Thrift 宿主的 <c>interconnect.getAccountStatus</c> —— 只有登录态与 uid。</item>
    /// </list>
    /// 读不到不算错误：账号只是展示信息，失败时说明原因，不影响环境检测的其余部分。
    /// </summary>
    private async Task ApplyAccountAsync(InterconnectEnvironment environment)
    {
        if (environment.HostVersion is null)
        {
            XpmAccountText = "小米账号：未检测到互联服务，无法读取";
            return;
        }

        var label = environment.Backend == InterconnectBackend.Xpm ? "小米电脑管家账号" : "小米账号";
        var pcAccount = await TryGetPcAccountAsync().ConfigureAwait(true);
        if (pcAccount is not null)
        {
            XpmAccountText = pcAccount.IsLoggedIn
                ? DescribePcAccount(pcAccount, label)
                : $"{label}：未登录（互联只对同一账号的设备可用）";
            return;
        }

        AccountStatus? status;
        try
        {
            status = await AppServices.Interconnect.GetAccountStatusAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException
            or OperationCanceledException or InvalidOperationException)
        {
            XpmAccountText = $"{label}：读取失败（{ex.Message}）";
            return;
        }

        if (status is null)
        {
            XpmAccountText = $"{label}：未连接互联服务，无法读取";
            return;
        }

        if (!status.LoggedIn)
        {
            XpmAccountText = $"{label}：未登录（互联只对同一账号的设备可用）";
            return;
        }

        XpmAccountText = status.UserId.Length == 0
            ? $"{label}：已登录（宿主没有返回账号 ID）"
            : $"{label}：已登录（ID {status.UserId}）";
    }

    /// <summary>取管家自己的账号信息（<c>get_login_info</c>）；管道不通时返回 <c>null</c>，由调用方降级。</summary>
    private static async Task<PcAccountInfo?> TryGetPcAccountAsync()
    {
        try
        {
            return await AppServices.Interconnect.GetPcAccountAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 管家主机没跑 / 管道被拒：不是错误，走降级链路
            return null;
        }
    }

    /// <summary>已登录时的一行文案：昵称（ID）。</summary>
    private static string DescribePcAccount(PcAccountInfo account, string label)
    {
        var name = string.IsNullOrWhiteSpace(account.NickName) ? "已登录" : account.NickName!;
        var suffix = string.IsNullOrWhiteSpace(account.UserId)
            ? "（未取到账号 ID）"
            : $"（ID {account.UserId}）";

        return $"{label}：{name}{suffix}";
    }

    /// <summary>触发HyperConnect 更新检查；最新版本异步从会话的 HostUpdateChecked 回来。</summary>
    private async Task CheckHostUpdateAsync()
    {
        HostUpdateStatusText = "正在检查HyperConnect 更新…";
        HasHostUpdate = false;
        _latestHostVersion = string.Empty;

        // 当前版本来自环境探测；首次进入页面还没探测完时先补一次
        if (_environment is null)
        {
            await RefreshEnvironmentAsync().ConfigureAwait(true);
        }

        await AppServices.Interconnect.CheckHostUpdateAsync().ConfigureAwait(true);
        HostUpdateStatusText = "已发起更新检查，等待 HyperConnect 返回最新版本…";
    }

    /// <summary>请求官方下载更新包；下载与安装都由 HyperConnect 自己完成。</summary>
    private async Task DownloadHostUpdateAsync()
    {
        if (!HasHostUpdate)
        {
            return;
        }

        var version = _latestHostVersion;
        HostUpdateStatusText = $"正在请求 HyperConnect 下载 {version}…";
        await AppServices.Interconnect.RequestHostUpdatePackageAsync().ConfigureAwait(true);
        HasHostUpdate = false;
        HostUpdateStatusText = $"已请求 HyperConnect 下载 {version}，下载与安装由官方流程完成";
    }

    private void OnHostUpdateChecked(JsonNode? parameters)
        => AppServices.Post(() => ApplyHostUpdate(parameters));

    private void ApplyHostUpdate(JsonNode? parameters)
    {
        if (XpmCallbackServer.ParseHostUpdate(parameters) is not { } update)
        {
            HostUpdateStatusText = "更新检查超时，HyperConnect 未返回版本信息";
            return;
        }

        _latestHostVersion = update.Version;
        var current = _environment?.HostVersion;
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

    /// <summary>
    /// 运行管理：批量启动 / 停止互联核心服务与管家主服务。
    /// 只改运行状态（StartService / ControlService），不碰服务注册与安装目录；
    /// 这些服务是 SYSTEM 身份，非管理员会逐项收到「需要管理员权限」——
    /// 这种情况下把失败项记下来，由 <see cref="ElevateServicesAsync"/> 走 UAC 重试。
    /// </summary>
    private async Task SetServicesAsync(bool start)
    {
        var environment = _environment;
        if (environment is null)
        {
            EnvironmentStatusText = "尚未检测运行环境，请先刷新环境";
            return;
        }

        var targets = environment.CoreServices
            .Append(environment.MainService)
            .Where(service => service.Installed && service.Running != start)
            .ToArray();

        if (targets.Length == 0)
        {
            EnvironmentStatusText = start ? "核心服务已全部在运行" : "没有正在运行的核心服务";
            return;
        }

        EnvironmentStatusText = start
            ? $"正在启动 {targets.Length} 项服务…"
            : $"正在停止 {targets.Length} 项服务…";

        var failures = new List<ServiceOperationResult>();
        foreach (var service in targets)
        {
            var result = await Task
                .Run(() => InterconnectEnvironmentProbe.SetServiceRunning(service.Name, start))
                .ConfigureAwait(true);
            if (!result.Success)
            {
                failures.Add(result);
            }
        }

        await RefreshEnvironmentAsync().ConfigureAwait(true);

        var succeeded = targets.Length - failures.Count;
        SetElevationTargets(failures, start);

        if (failures.Count > 0)
        {
            AppLog.Warn(
                $"服务{(start ? "启动" : "停止")}失败 {failures.Count} 项："
                + string.Join("；", failures.Select(failure => failure.Message)));
        }

        EnvironmentStatusText = failures.Count == 0
            ? $"已{(start ? "启动" : "停止")} {succeeded} 项服务"
            : $"已{(start ? "启动" : "停止")} {succeeded} 项，{failures.Count} 项失败：\n"
              + string.Join("\n", failures.Select(failure => failure.Message))
              + (CanElevateServices ? "\n点「以管理员权限执行」可以提权重试这些服务" : string.Empty);
    }

    /// <summary>
    /// 以管理员权限重试上一轮被拒绝的启停：由 <see cref="ElevatedServiceRunner"/> 拉起一份
    /// 带 UAC 的 MiHome 子进程去做（只启停服务，不改服务注册），结果回来后再刷新环境。
    /// </summary>
    private async Task ElevateServicesAsync()
    {
        var targets = _elevationTargets;
        if (targets.Length == 0)
        {
            EnvironmentStatusText = "没有需要提权处理的服务";
            return;
        }

        var start = _elevationStart;
        var action = start ? "启动" : "停止";
        CanElevateServices = false;
        EnvironmentStatusText = $"正在申请管理员权限，准备{action} {targets.Length} 项服务…";

        var outcome = await ElevatedServiceRunner.RunAsync(targets, start).ConfigureAwait(true);
        AppLog.Write(
            $"提权启停结果：取消={outcome.Cancelled}，成功 {outcome.Results.Count(result => result.Success)} / "
            + $"{outcome.Results.Count} 项，退出码 {outcome.ExitCode}，错误={outcome.Error ?? "无"}");

        if (outcome.Cancelled)
        {
            CanElevateServices = true;
            EnvironmentStatusText = $"已取消管理员授权，{targets.Length} 项服务未{action}";
            return;
        }

        if (outcome.Error is { Length: > 0 } error)
        {
            CanElevateServices = true;
            EnvironmentStatusText = error;
            return;
        }

        await RefreshEnvironmentAsync().ConfigureAwait(true);

        var succeeded = outcome.Results.Count(result => result.Success);
        var failed = outcome.Results.Where(result => !result.Success).ToArray();
        _elevationTargets = failed.Select(result => result.Name).ToArray();
        _elevationStart = start;
        CanElevateServices = failed.Length > 0;

        EnvironmentStatusText = failed.Length == 0
            ? $"已用管理员权限{action} {succeeded} 项服务"
            : $"管理员权限下已{action} {succeeded} 项，{failed.Length} 项失败：\n"
              + string.Join("\n", failed.Select(result => result.Message));
    }

    /// <summary>
    /// 重新拉起宿主并重建会话：走与「设备互联设置 → 重新连接」同一条会话链路，
    /// 成功与否都刷新一次环境，宿主 PID 会直接显示在「MiSmartShareHost」行上。
    /// </summary>
    private async Task ReconnectHostAsync()
    {
        var hostName = _environment?.HostProcessName ?? "互联宿主";
        EnvironmentStatusText = $"正在重新拉起 {hostName}…";
        try
        {
            await AppServices.Interconnect.ReconnectAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppLog.Error("运行环境页重新连接失败", ex);
            EnvironmentStatusText = $"重新连接失败：{ex.Message}";
            return;
        }

        await RefreshEnvironmentAsync().ConfigureAwait(true);

        var session = AppServices.Interconnect;
        AppLog.Write($"运行环境页重连：连接={session.IsConnected}，{session.StatusText}");
        EnvironmentStatusText = session.IsConnected
            ? $"已重新连接{session.BackendDisplayName}，宿主按需拉起"
            : $"未能连上宿主：{session.LastError ?? session.StatusText}";
    }

    /// <summary>
    /// 记下这次因为权限被拒的服务；已经是管理员说明提权也解决不了，不再提示。
    /// </summary>
    private void SetElevationTargets(IReadOnlyList<ServiceOperationResult> failures, bool start)
    {
        var denied = failures
            .Where(failure => failure.AccessDenied)
            .Select(failure => failure.Name)
            .ToArray();

        _elevationTargets = ElevatedServiceRunner.IsElevated() ? [] : denied;
        _elevationStart = start;
        CanElevateServices = _elevationTargets.Length > 0;
    }

    private void ApplyEnvironment(InterconnectEnvironment environment)
    {
        var product = environment.ProductName;
        var isXpm = environment.Backend == InterconnectBackend.Xpm;
        var hostName = environment.HostProcessName;

        HostProductTitle = product;
        XpmInstallText = environment.HostVersion is null
            ? "未检测到小米电脑管家 / 小米互联服务（互联不可用）"
            : $"{product} {environment.HostVersion}";
        HostProcessText = environment.HostPath is null
            ? $"{hostName}：不可用（未安装）"
            : environment.HostProcessId is { } processId
                ? $"{hostName}：运行中（PID {processId}）"
                : $"{hostName}：未运行（连接时由 MiHome 自动拉起）";
        ServiceStatusText =
            $"核心服务：{environment.RunningCoreServiceCount} / {environment.CoreServices.Count} 运行中";
        ServiceDetailText = string.Join(
            Environment.NewLine,
            environment.CoreServices.Select(FormatService));
        MiServiceText = DescribeAuxiliaryServices(environment);
        HyperConnectText = DescribeProduct(environment.HyperConnect);
        AiServiceText = DescribeProduct(environment.AiService);

        CanLoginPcAccount = isXpm;
        ReconnectHostToolTip = $"重建互联会话，并让 {hostName} 按需拉起";
        HostHintText = isXpm
            ? "安装路径由小米电脑管家自身管理，本页只读版本与宿主状态。未检测到时先安装小米电脑管家，"
              + "再点「刷新环境」；宿主 MiSmartShareHost 空闲会自行退出，连接时由 MiHome 拉起。"
            : "安装路径由小米互联服务自身管理，本页只读版本与宿主状态。未检测到时先安装小米互联服务，"
              + "再点「刷新环境」；宿主 MiPcContinuity 空闲会自行退出，连接时由 MiHome 拉起。"
              + "宿主是全局单实例：官方客户端在本机运行时，MiHome 连不上，反之亦然。";

        EnvironmentStatusText = environment.AllCoreServicesRunning
            ? "核心服务齐全（连接时会由宿主按需修复缺失项）"
            : $"存在未运行的核心服务：MiHome 会在连接时拉起宿主，缺失服务由宿主尝试修复";
        OnPropertyChanged(nameof(CanUninstallHyperConnect));
        OnPropertyChanged(nameof(CanUninstallAiService));
    }

    /// <summary>
    /// 账号 / 主机服务那两行：只列实际装了的那几个。
    /// 小米互联服务的安装里没有 MiService / XiaomiService，全列出来只会是一片「未安装」。
    /// </summary>
    private static string DescribeAuxiliaryServices(InterconnectEnvironment environment)
    {
        var installed = new[] { environment.MiService, environment.MainService }
            .Where(service => service.Installed)
            .ToArray();

        return installed.Length == 0
            ? "账号 / 主机服务：未安装"
            : string.Join(Environment.NewLine, installed.Select(FormatService));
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

    private void ShowFirewallError(Exception ex) => FirewallStatusText = ex.Message;

    private void ShowHostUpdateError(Exception ex) => HostUpdateStatusText = ex.Message;
}
