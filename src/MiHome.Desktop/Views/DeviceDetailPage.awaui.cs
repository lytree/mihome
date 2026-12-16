using System.Collections.Specialized;
using System.ComponentModel;
using AwAUI.Svg;
using AwAUI.UI;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;
using MiHome.Interconnect.Client;

namespace MiHome.Desktop.Views;

/// <summary>设备详情页：顶部设备切换圆点、大图标与设备名、电量 / 在线状态、协同功能条。</summary>
public partial class DeviceDetailPage : AwAUI.UI.Component, IRefreshablePage
{
    private readonly State<int> _rev = new(0);
    private readonly UiTimer _toastTimer;
    private bool _mounted;
    private string? _toastText;

    /// <summary>设备互联 ViewModel。</summary>
    public DevicesViewModel ViewModel { get; } = new();

    /// <inheritdoc />
    public string PageTag => "detail";

    public DeviceDetailPage()
    {
        _toastTimer = new UiTimer(App.Current.Ui) { IsRepeating = false };
        _toastTimer.Tick += (_, _) =>
        {
            _toastText = null;
            _rev.Value++;
        };

        // 概览 / 设备列表点中的设备经 InterconnectHost 带过来（取一次即清）
        if (InterconnectHost.PendingDetailDevice is { } preferred)
        {
            ViewModel.SelectedDevice = preferred;
            InterconnectHost.PendingDetailDevice = null;
        }
    }

    protected override void OnMount()
    {
        _mounted = true;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.Devices.CollectionChanged += OnDevicesChanged;
        ViewModel.Screen.PropertyChanged += OnScreenPropertyChanged;
        ViewModel.ToastRequested += OnToastRequested;
        ViewModel.Screen.ToastRequested += OnToastRequested;
        UiTheme.Changed += OnThemeChanged;
        _ = RefreshAsync();
    }

    protected override void OnUnmount() => Detach();

    /// <inheritdoc />
    public void Refresh() => _ = RefreshAsync();

    /// <inheritdoc />
    public void Detach()
    {
        if (!_mounted)
        {
            return;
        }

        _mounted = false;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.Devices.CollectionChanged -= OnDevicesChanged;
        ViewModel.Screen.PropertyChanged -= OnScreenPropertyChanged;
        ViewModel.ToastRequested -= OnToastRequested;
        ViewModel.Screen.ToastRequested -= OnToastRequested;
        UiTheme.Changed -= OnThemeChanged;
        _toastTimer.Stop();
        ViewModel.Detach();
        ViewModel.Screen.Detach();
        ViewModel.Transfers.Detach();
    }

    private async Task RefreshAsync()
    {
        await ViewModel.RefreshAsync().ConfigureAwait(true);
        await ViewModel.Screen.RefreshAsync().ConfigureAwait(true);
        _rev.Value++;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) => _rev.Value++;

    private void OnScreenPropertyChanged(object? sender, PropertyChangedEventArgs e) => _rev.Value++;

    private void OnDevicesChanged(object? sender, NotifyCollectionChangedEventArgs e) => _rev.Value++;

    private void OnToastRequested(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        App.Current.Ui.TryEnqueue(() =>
        {
            _toastText = text;
            _toastTimer.Stop();
            _toastTimer.Interval = TimeSpan.FromSeconds(3);
            _toastTimer.Start();
            _rev.Value++;
        });
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        IconLoader.ClearCache();
        _rev.Value++;
    }

    private static bool IsSameDevice(InterconnectDevice a, InterconnectDevice? b)
        => b is not null && string.Equals(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);

    private static SvgDocument? DeviceIcon(string? type) => IconLoader.Load(type?.ToLowerInvariant() switch
    {
        "pad" or "tablet" => "btnicon/pad",
        "tv" => "btnicon/tv",
        "earphone" or "earbuds" => "btnicon/earphone",
        "pc" or "computer" or "notebook" => "btnicon/midrop_pc",
        _ => "btnicon/phone",
    });

    private void SwitchDevice(InterconnectDevice device) => ViewModel.SelectedDevice = device;

    private void OnBackToOverviewClick() => InterconnectHost.Back();

    private void OnRingClick()
    {
        if (ViewModel.RingCommand.CanExecute(null))
        {
            ViewModel.RingCommand.Execute(null);
        }
    }

    private void OnDesktopClick()
    {
        var screen = ViewModel.Screen;
        var command = screen.DesktopStatus == "open" ? screen.DisconnectCommand : screen.OpenCommand;
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }
    }

    private void OnTransfersClick() => InterconnectHost.Open("transfers");
}
