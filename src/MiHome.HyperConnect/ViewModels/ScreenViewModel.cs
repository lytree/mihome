using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Input;
using MiHome.HyperConnect.Mvvm;
using MiHome.HyperConnect.Services;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;

namespace MiHome.HyperConnect.ViewModels;

/// <summary>屏幕协同页：共享桌面（扩展屏 / 镜像）的打开、激活、断开与焦点。</summary>
public sealed class ScreenViewModel : ObservableObject
{
    private readonly InterconnectSession _session = AppServices.Session;
    private readonly SettingsService _settings = AppServices.Settings;

    private InterconnectDevice? _selectedDevice;
    private string _statusMessage = "就绪";
    private string _desktopStatus = "closed";
    private bool _focused;
    private bool _isBusy;
    private string _sidebarPosition = "right";
    private bool _embedMirrorWindow;
    private string _mirrorStatusText = "未共享桌面（打开共享桌面后这里会显示投屏画面）";
    private RecentApp? _selectedRecentApp;

    public ScreenViewModel()
    {
        Devices = [];
        RecentApps = [];
        _embedMirrorWindow = _settings.EmbedMirrorWindow;
        _session.EventReceived += OnEvent;

        RefreshCommand = TrackAsync(RefreshAsync, () => !IsBusy, ShowError);
        OpenCommand = TrackAsync(OpenAsync, () => SelectedDevice is not null && !IsBusy, ShowError);
        ActivateCommand = TrackAsync(ActivateAsync, () => !IsBusy, ShowError);
        DisconnectCommand = TrackAsync(DisconnectAsync, () => !IsBusy, ShowError);
        SaveSidebarCommand = TrackAsync(SaveSidebarAsync, () => !IsBusy, ShowError);
        RefreshRecentAppsCommand = TrackAsync(RefreshRecentAppsAsync, () => SelectedDevice is not null && !IsBusy, ShowError);
        OpenRecentAppCommand = TrackAsync(OpenRecentAppAsync, () => SelectedRecentApp is not null && !IsBusy, ShowError);
        DisconnectRecentAppCommand = TrackAsync(DisconnectRecentAppAsync, () => SelectedRecentApp is not null && !IsBusy, ShowError);
        ResetShortcutsCommand = TrackAsync(ResetShortcutsAsync, null, ShowError);
    }

    public ObservableCollection<InterconnectDevice> Devices { get; }

    /// <summary>最近应用（应用接续）：原生按设备查询，打开后可断开。</summary>
    public ObservableCollection<RecentApp> RecentApps { get; }

    public RecentApp? SelectedRecentApp
    {
        get => _selectedRecentApp;
        set => SetProperty(ref _selectedRecentApp, value);
    }

    public string RecentAppsText => RecentApps.Count == 0 ? "暂无最近应用" : $"{RecentApps.Count} 个可接续应用";

    public InterconnectDevice? SelectedDevice
    {
        get => _selectedDevice;
        set => SetProperty(ref _selectedDevice, value);
    }

    public string DesktopStatus
    {
        get => _desktopStatus;
        private set
        {
            if (SetProperty(ref _desktopStatus, value))
            {
                OnPropertyChanged(nameof(DesktopStatusText));
            }
        }
    }

    /// <summary>closed / opening / open / active / interrupted / failed。</summary>
    public string DesktopStatusText => DesktopStatus switch
    {
        "closed" => "未共享",
        "opening" => "正在打开…",
        "open" => "已打开（待激活）",
        "active" => "共享中",
        "interrupted" => "已中断",
        "failed" => "打开失败",
        _ => DesktopStatus,
    };

    public bool IsFocused
    {
        get => _focused;
        private set => SetProperty(ref _focused, value);
    }

    public string SidebarPosition
    {
        get => _sidebarPosition;
        set => SetProperty(ref _sidebarPosition, value);
    }

    /// <summary>是否把原生投屏窗口嵌入本窗口（关闭时使用 MiScreenShare.exe 的独立窗口）。</summary>
    public bool EmbedMirrorWindow
    {
        get => _embedMirrorWindow;
        set
        {
            if (SetProperty(ref _embedMirrorWindow, value))
            {
                _settings.EmbedMirrorWindow = value;
                UpdateMirrorStatus(value ? MirrorHostState.Waiting : MirrorHostState.Detached);
            }
        }
    }

    /// <summary>投屏画面宿主状态文案（等待窗口 / 已嵌入 / 已分离 / 失败）。</summary>
    public string MirrorStatusText
    {
        get => _mirrorStatusText;
        private set => SetProperty(ref _mirrorStatusText, value);
    }

    /// <summary>由页面上的 <c>MirrorWindowHost</c> 状态变化回调更新文案。</summary>
    public void UpdateMirrorStatus(MirrorHostState state) => MirrorStatusText = state switch
    {
        MirrorHostState.Waiting => "共享桌面已打开，正在等待投屏画面窗口…",
        MirrorHostState.Embedded => "投屏画面已嵌入当前窗口（键盘鼠标仍由原生宿主接管）",
        MirrorHostState.Detached => "使用原生投屏独立窗口（MiScreenShare.exe）",
        MirrorHostState.Failed => "投屏画面嵌入失败，已回退到原生独立窗口",
        _ => "未共享桌面（打开共享桌面后这里会显示投屏画面）",
    };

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

    public ICommand OpenCommand { get; }

    public ICommand ActivateCommand { get; }

    public ICommand DisconnectCommand { get; }

    public ICommand SaveSidebarCommand { get; }

    public ICommand RefreshRecentAppsCommand { get; }

    public ICommand OpenRecentAppCommand { get; }

    public ICommand DisconnectRecentAppCommand { get; }

    public ICommand ResetShortcutsCommand { get; }

    // ---------------------------------------------------------------- 妙享桌面设置（本地持久化）

    public bool TaskbarEntry
    {
        get => _settings.SharedDesktopTaskbarEntry;
        set
        {
            if (value == _settings.SharedDesktopTaskbarEntry)
            {
                return;
            }

            _settings.SharedDesktopTaskbarEntry = value;
            OnPropertyChanged();
        }
    }

    public bool AutoHideTitleBar
    {
        get => _settings.SharedDesktopAutoHideTitleBar;
        set
        {
            if (value == _settings.SharedDesktopAutoHideTitleBar)
            {
                return;
            }

            _settings.SharedDesktopAutoHideTitleBar = value;
            OnPropertyChanged();
        }
    }

    public string ShortcutBack
    {
        get => _settings.SharedDesktopShortcutBack;
        set => SetShortcut(_settings.SharedDesktopShortcutBack, value, v => _settings.SharedDesktopShortcutBack = v, nameof(ShortcutBack));
    }

    public string ShortcutDesktop
    {
        get => _settings.SharedDesktopShortcutDesktop;
        set => SetShortcut(_settings.SharedDesktopShortcutDesktop, value, v => _settings.SharedDesktopShortcutDesktop = v, nameof(ShortcutDesktop));
    }

    public string ShortcutRecentTask
    {
        get => _settings.SharedDesktopShortcutRecentTask;
        set => SetShortcut(_settings.SharedDesktopShortcutRecentTask, value, v => _settings.SharedDesktopShortcutRecentTask = v, nameof(ShortcutRecentTask));
    }

    // ---------------------------------------------------------------- 屏幕镜像设置

    /// <summary>控制栏位置：0 隐藏 / 1 平板上左侧显示 / 2 平板上右侧显示。</summary>
    public int ControlBarPosition
    {
        get => _settings.MirrorControlBarPosition;
        set
        {
            if (value == _settings.MirrorControlBarPosition)
            {
                return;
            }

            _settings.MirrorControlBarPosition = value;
            OnPropertyChanged();
        }
    }

    /// <summary>屏幕比例：0 与笔记本长宽比一致 / 1 填充平板。</summary>
    public int AspectMode
    {
        get => _settings.MirrorAspectMode;
        set
        {
            if (value == _settings.MirrorAspectMode)
            {
                return;
            }

            _settings.MirrorAspectMode = value;
            OnPropertyChanged();
        }
    }

    /// <summary>音频输出：0 平板 / 1 电脑。</summary>
    public int AudioOutput
    {
        get => _settings.MirrorAudioOutput;
        set
        {
            if (value == _settings.MirrorAudioOutput)
            {
                return;
            }

            _settings.MirrorAudioOutput = value;
            OnPropertyChanged();
        }
    }

    public bool ControlBarHidden
    {
        get => ControlBarPosition == 0;
        set
        {
            if (value)
            {
                ControlBarPosition = 0;
                NotifyControlBar();
            }
        }
    }

    public bool ControlBarLeft
    {
        get => ControlBarPosition == 1;
        set
        {
            if (value)
            {
                ControlBarPosition = 1;
                NotifyControlBar();
            }
        }
    }

    public bool ControlBarRight
    {
        get => ControlBarPosition == 2;
        set
        {
            if (value)
            {
                ControlBarPosition = 2;
                NotifyControlBar();
            }
        }
    }

    private void NotifyControlBar()
    {
        OnPropertyChanged(nameof(ControlBarPosition));
        OnPropertyChanged(nameof(ControlBarHidden));
        OnPropertyChanged(nameof(ControlBarLeft));
        OnPropertyChanged(nameof(ControlBarRight));
    }

    private void SetShortcut(string current, string value, Action<string> apply, string name)
    {
        if (value == current)
        {
            return;
        }

        apply(value);
        OnPropertyChanged(name);
    }

    private Task ResetShortcutsAsync()
    {
        _settings.SharedDesktopShortcutBack = "Alt+B";
        _settings.SharedDesktopShortcutDesktop = "Alt+H";
        _settings.SharedDesktopShortcutRecentTask = "Alt+R";
        OnPropertyChanged(nameof(ShortcutBack));
        OnPropertyChanged(nameof(ShortcutDesktop));
        OnPropertyChanged(nameof(ShortcutRecentTask));
        StatusMessage = "快捷键已恢复默认";
        return Task.CompletedTask;
    }

    /// <summary>页面卸载时解绑会话事件，避免重复订阅。</summary>
    public void Detach() => _session.EventReceived -= OnEvent;

    public async Task RefreshAsync()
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
            var devices = await client.ListDevicesAsync().ConfigureAwait(true);
            Devices.Clear();
            foreach (var device in devices.Where(d => d.Capabilities.SharedDesktop || d.Capabilities.ScreenMirroring))
            {
                Devices.Add(device);
            }

            SelectedDevice ??= Devices.FirstOrDefault();
            var status = await client.GetSharedDesktopStatusAsync().ConfigureAwait(true);
            DesktopStatus = status?.Status ?? "closed";

            var focus = await client.GetSharedDesktopFocusAsync().ConfigureAwait(true);
            IsFocused = focus?.Focused ?? false;

            await RefreshRecentAppsInternalAsync(client).ConfigureAwait(true);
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

    private async Task OpenAsync()
    {
        var client = _session.Client;
        var device = SelectedDevice;
        if (client is null || device is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await client.OpenSharedDesktopAsync(device.Id).ConfigureAwait(true);
            StatusMessage = result is { Accepted: true }
                ? $"正在与 {device.DisplayName} 建立共享桌面"
                : $"打开失败：{result?.Reason}";

            DesktopStatus = "opening";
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

    private async Task ActivateAsync()
    {
        var client = _session.Client;
        if (client is null)
        {
            return;
        }

        try
        {
            var result = await client.ActivateSharedDesktopAsync().ConfigureAwait(true);
            StatusMessage = result is { Accepted: true } ? "共享桌面已激活" : $"激活失败：{result?.Reason}";
            DesktopStatus = "active";
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private async Task DisconnectAsync()
    {
        var client = _session.Client;
        if (client is null)
        {
            return;
        }

        try
        {
            await client.DisconnectSharedDesktopAsync("user").ConfigureAwait(true);
            DesktopStatus = "closed";
            StatusMessage = "已断开共享桌面";
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private async Task SaveSidebarAsync()
    {
        var client = _session.Client;
        if (client is null)
        {
            return;
        }

        try
        {
            var result = await client.UpdateScreenExtensionSidebarPositionAsync(new JsonObject
            {
                ["position"] = SidebarPosition,
            }).ConfigureAwait(true);

            StatusMessage = result is { Persisted: true }
                ? $"侧栏位置已保存：{result.Position}"
                : "侧栏位置未保存";
        }
        catch (MiHome.Interconnect.InterconnectException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private async Task RefreshRecentAppsInternalAsync(InterconnectClient client)
    {
        var device = SelectedDevice;
        if (device is null)
        {
            RecentApps.Clear();
            SelectedRecentApp = null;
            OnPropertyChanged(nameof(RecentAppsText));
            return;
        }

        var apps = await client.GetRecentAppsAsync(device.Id).ConfigureAwait(true);
        RecentApps.Clear();
        foreach (var app in apps)
        {
            RecentApps.Add(app);
        }

        SelectedRecentApp = RecentApps.FirstOrDefault();
        OnPropertyChanged(nameof(RecentAppsText));
    }

    private async Task RefreshRecentAppsAsync()
    {
        var client = _session.Client;
        if (client is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await RefreshRecentAppsInternalAsync(client).ConfigureAwait(true);
            StatusMessage = RecentApps.Count == 0 ? "没有可接续的最近应用" : $"已加载 {RecentApps.Count} 个最近应用";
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

    /// <summary>
    /// 投屏导航：<c>sendNavigationCommand</c> 的 <c>command</c> 为 <c>"back"</c>（渲染层模板证据），
    /// <c>down</c> 区分按下/抬起；一次点击补发一对，等价于一次完整按键。
    /// </summary>
    public async Task SendBackKeyAsync()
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
            var down = await client.SendNavigationCommandAsync("back", down: true).ConfigureAwait(true);
            var up = await client.SendNavigationCommandAsync("back", down: false).ConfigureAwait(true);
            StatusMessage = down is { Accepted: true } && up is { Accepted: true }
                ? "已发送返回键"
                : $"返回键发送失败：{down?.Reason ?? up?.Reason ?? "未知原因"}";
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

    private async Task OpenRecentAppAsync()
    {
        var client = _session.Client;
        var device = SelectedDevice;
        var app = SelectedRecentApp;
        if (client is null || device is null || app is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await client.OpenRecentAppAsync(device.Id, app.Id).ConfigureAwait(true);
            StatusMessage = result is { Accepted: true }
                ? $"已请求打开 {app.Name}"
                : $"打开失败：{result?.Reason}";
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

    private async Task DisconnectRecentAppAsync()
    {
        var client = _session.Client;
        var device = SelectedDevice;
        var app = SelectedRecentApp;
        if (client is null || device is null || app is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await client.DisconnectRecentAppAsync(device.Id, app.Id).ConfigureAwait(true);
            StatusMessage = result is { Accepted: true }
                ? $"已断开接续：{app.Name}"
                : $"断开失败：{result?.Reason}";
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

    private void OnEvent(string topic, JsonNode? payload)
    {
        if (topic == InterconnectEvents.RecentAppsChanged)
        {
            AppServices.Post(() => _ = RefreshRecentAppsAsync());
            return;
        }

        if (topic != InterconnectEvents.SharedDesktopStatus)
        {
            return;
        }

        AppServices.Post(() =>
        {
            var status = payload?.Deserialize<SharedDesktopStatus>(InterconnectJson.Options);
            if (status is null)
            {
                return;
            }

            DesktopStatus = status.Status;
            StatusMessage = status.Status switch
            {
                "active" => "共享桌面已激活",
                "interrupted" => $"共享桌面被中断（{status.Reason ?? "未知原因"}）",
                "closed" => "共享桌面已关闭",
                _ => StatusMessage,
            };
        });
    }

    private void ShowError(Exception ex) => StatusMessage = ex.Message;
}
