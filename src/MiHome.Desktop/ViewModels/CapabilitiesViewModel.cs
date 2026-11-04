using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 「跨设备剪贴板」页：只做 HC 原生支持的开关与快捷键。
/// <para>
/// 链路固定为：<c>setFeatureSetting{crossDeviceClipboardEnabled}</c> → <c>getFeatureSettings</c> 回读 → 落盘，
/// 全部交给 <see cref="ClipboardSyncService"/>；内容同步本身由原生宿主负责，本层不维护条目历史。
/// </para>
/// </summary>
public sealed class CapabilitiesViewModel : ObservableObject
{
    private readonly SettingsService _settings = AppServices.Settings;
    private string _statusMessage = "正在读取跨设备剪贴板状态…";
    private bool _busy;

    public CapabilitiesViewModel()
    {
        RefreshCommand = TrackAsync(RefreshAsync, () => !IsBusy, ShowError);
        AppServices.Clipboard.StateChanged += OnClipboardStateChanged;
        AppServices.Interconnect.StateChanged += OnClipboardStateChanged;
        _ = RefreshAsync();
    }

    /// <summary>页头的 HC 会话状态。</summary>
    public string HostStatusText => AppServices.Interconnect.StatusText;

    /// <summary>当前是否真正生效（开关 + 目标在线 + 能力位）。</summary>
    public bool ClipboardSyncOn
    {
        get => AppServices.Clipboard.IsEnabled;
        set
        {
            if (value == AppServices.Clipboard.IsEnabled || IsBusy)
            {
                return;
            }

            _ = SetClipboardAsync(value);
        }
    }

    /// <summary>未生效原因（离线 / 能力位缺失 / 回读不一致）。</summary>
    public string ClipboardSyncStatusText => AppServices.Clipboard.StatusText;

    /// <summary>托盘入口的短状态。</summary>
    public string ClipboardTrayStatusText => AppServices.Clipboard.TrayStatusText;

    /// <summary>同步开关全局热键的注册结果。</summary>
    public string ClipboardHotkeyStatusText => AppServices.ClipboardHotkeys.StatusText;

    /// <summary>同步开关全局热键写法（如 <c>Ctrl+Alt+V</c>）。</summary>
    public string ClipboardToggleShortcut
    {
        get => _settings.ClipboardToggleShortcut;
        set
        {
            if (value == _settings.ClipboardToggleShortcut)
            {
                return;
            }

            _settings.ClipboardToggleShortcut = value;
            OnPropertyChanged();
            App.Current.ApplyClipboardHotkey();
            OnPropertyChanged(nameof(ClipboardHotkeyStatusText));
            StatusMessage = string.IsNullOrWhiteSpace(value) ? "已清空同步快捷键" : $"已保存同步快捷键 {value}";
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsBusy
    {
        get => _busy;
        private set => SetProperty(ref _busy, value);
    }

    public ICommand RefreshCommand { get; }

    /// <summary>页面卸载时解绑事件（页面每次导航都会新建）。</summary>
    public void Detach()
    {
        AppServices.Clipboard.StateChanged -= OnClipboardStateChanged;
        AppServices.Interconnect.StateChanged -= OnClipboardStateChanged;
    }

    public async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            await AppServices.Clipboard.RefreshAsync().ConfigureAwait(true);
            StatusMessage = AppServices.Clipboard.StatusText;
        }
        finally
        {
            IsBusy = false;
            RaiseClipboardState();
        }
    }

    private async Task SetClipboardAsync(bool enabled)
    {
        IsBusy = true;
        try
        {
            await AppServices.Clipboard.SetEnabledAsync(enabled).ConfigureAwait(true);
            StatusMessage = AppServices.Clipboard.StatusText;
        }
        finally
        {
            IsBusy = false;
            RaiseClipboardState();
        }
    }

    private void OnClipboardStateChanged() => AppServices.Post(RaiseClipboardState);

    private void RaiseClipboardState()
    {
        OnPropertyChanged(nameof(HostStatusText));
        OnPropertyChanged(nameof(ClipboardSyncOn));
        OnPropertyChanged(nameof(ClipboardSyncStatusText));
        OnPropertyChanged(nameof(ClipboardTrayStatusText));
        OnPropertyChanged(nameof(ClipboardHotkeyStatusText));
    }

    private void ShowError(Exception ex) => StatusMessage = ex.Message;
}
