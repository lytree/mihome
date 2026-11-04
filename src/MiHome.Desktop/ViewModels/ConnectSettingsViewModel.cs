using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.ViewModels;

/// <summary>「设备互联」页的四个开关：直接读写本地设置，不依赖原生服务是否在线。</summary>
public sealed class ConnectSettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings = AppServices.Settings;

    /// <summary>优先局域网互联。</summary>
    public bool PreferLan
    {
        get => _settings.PreferLanInterconnect;
        set => SetSetting(_settings.PreferLanInterconnect, value, v => _settings.PreferLanInterconnect = v);
    }

    /// <summary>互联节能模式。</summary>
    public bool PowerSaving
    {
        get => _settings.PowerSavingInterconnect;
        set => SetSetting(_settings.PowerSavingInterconnect, value, v => _settings.PowerSavingInterconnect = v);
    }

    /// <summary>应用接续。</summary>
    public bool AppContinuity
    {
        get => _settings.AppContinuity;
        set => SetSetting(_settings.AppContinuity, value, v => _settings.AppContinuity = v);
    }

    /// <summary>跨设备低电量通知。</summary>
    public bool LowBatteryNotify
    {
        get => _settings.LowBatteryNotify;
        set => SetSetting(_settings.LowBatteryNotify, value, v => _settings.LowBatteryNotify = v);
    }

    /// <summary>自动连接汽车网络。</summary>
    public bool AutoConnectCar
    {
        get => _settings.AutoConnectCar;
        set => SetSetting(_settings.AutoConnectCar, value, v => _settings.AutoConnectCar = v);
    }

    /// <summary>底部一行：只反映 HC 会话状态（未连接时给出原因）。</summary>
    public string DataSourceText
    {
        get
        {
            var hc = AppServices.Interconnect;
            if (!hc.IsConnected)
            {
                var reason = hc.LastError ?? hc.StatusText ?? "未找到 HyperConnect 原生宿主";
                return $"未连接（{reason}）";
            }

            return string.IsNullOrWhiteSpace(hc.StatusText)
                ? "本机原生互联服务（已连接 HyperConnect）"
                : $"本机原生互联服务（{hc.StatusText}）";
        }
    }

    private void SetSetting(bool current, bool value, Action<bool> apply, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (current == value)
        {
            return;
        }

        apply(value);
        OnPropertyChanged(name);
    }
}
