using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Input;
using AwAUI.Svg;
using AwAUI.UI;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;
using MiHome.Interconnect.Client;

namespace MiHome.Desktop.Views;

/// <summary>设备互联页：设备卡片列表、常用分组与置顶（68 高圆角卡片行）。</summary>
public partial class DeviceCenterPage : AwAUI.UI.Component, IRefreshablePage
{
    private readonly State<int> _rev = new(0);
    private bool _mounted;

    /// <summary>设备互联 ViewModel。</summary>
    public DevicesViewModel ViewModel { get; } = new();

    /// <inheritdoc />
    public string PageTag => "devices";

    protected override void OnMount()
    {
        _mounted = true;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.Devices.CollectionChanged += OnDevicesChanged;
        ViewModel.ToastRequested += OnToastRequested;
        UiTheme.Changed += OnThemeChanged;
        Refresh();
    }

    protected override void OnUnmount() => Detach();

    /// <inheritdoc />
    public void Refresh() => _ = ViewModel.RefreshAsync();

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
        ViewModel.ToastRequested -= OnToastRequested;
        UiTheme.Changed -= OnThemeChanged;
        ViewModel.Detach();
        ViewModel.Screen.Detach();
        ViewModel.Transfers.Detach();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) => _rev.Value++;

    private void OnDevicesChanged(object? sender, NotifyCollectionChangedEventArgs e) => _rev.Value++;

    private void OnToastRequested(string text)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            App.Current.Notify(text);
        }
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        IconLoader.ClearCache();
        _rev.Value++;
    }

    private IReadOnlyList<InterconnectDevice> PinnedDevices => ViewModel.Devices.Where(d => d.Selected).ToArray();

    private IReadOnlyList<InterconnectDevice> OtherDevices => ViewModel.Devices.Where(d => !d.Selected).ToArray();

    private static SvgDocument? DeviceIcon(InterconnectDevice? device) => IconLoader.Load(device?.Type.ToLowerInvariant() switch
    {
        "pad" or "tablet" => "btnicon/pad",
        "tv" => "btnicon/tv",
        "earphone" or "earbuds" => "btnicon/earphone",
        "pc" or "computer" or "notebook" => "btnicon/midrop_pc",
        _ => "btnicon/phone",
    });

    private static string DeviceSubtitle(InterconnectDevice device)
    {
        var state = device.IsOnline ? "在线" : "离线";
        return $"{state} · {device.CapabilitiesText}";
    }

    private void SelectDevice(InterconnectDevice device) => ViewModel.SelectedDevice = device;

    private void Pin(InterconnectDevice device) => _ = PinAsync(device);

    private async Task PinAsync(InterconnectDevice device)
    {
        try
        {
            await ViewModel.PinDeviceAsync(device).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ViewModel.ReportError(ex);
        }
    }

    private void RunCommand(ICommand? command)
    {
        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
        }
    }
}
