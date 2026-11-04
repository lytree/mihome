using MiHome.Interconnect;
using MiHome.Interconnect.Client;

namespace MiHome.Desktop.Services;

/// <summary>
/// 跨设备剪贴板开关（HC 侧只做「控制 + 观测」）。
/// <para>
/// 链路固定为：能力位校验 → <c>setFeatureSetting{key,value}</c> → <c>getFeatureSettings</c> 回读 →
/// 状态落盘；UI 的开关与全局热键都走这里，不各自实现一套。剪贴板**内容**同步由原生
/// <c>MiSmartShareDLL.dll</c> / <c>dist_clipboard.dll</c> 负责，本层不监听剪贴板、不转发内容。
/// </para>
/// <para>
/// 是否「生效」只认原生回读值 + 当前目标设备的能力位 / 在线状态：回读为开启但设备离线或
/// 缺少 <c>clipboard</c> 能力位时，<see cref="IsEnabled"/> 保持 <c>false</c>，不显示成已开启。
/// </para>
/// </summary>
public sealed class ClipboardSyncService
{
    private readonly InterconnectSession _session;
    private readonly SettingsService _settings;
    private ClipboardSyncState _confirmed;
    private InterconnectDevice? _target;
    private string _statusText;
    private bool _busy;

    public ClipboardSyncService(InterconnectSession session, SettingsService settings)
    {
        _session = session;
        _settings = settings;
        _confirmed = settings.ClipboardSync;
        _statusText = _confirmed.Enabled
            ? $"上次为开启（{DescribeDevice(_confirmed.DeviceName)}），当前未确认"
            : "跨设备剪贴板尚未确认状态";
        _session.StateChanged += OnSessionStateChanged;
    }

    /// <summary>最近一次原生回读确认的值（不是「当前是否生效」）。</summary>
    public ClipboardSyncState Confirmed => _confirmed;

    /// <summary>当前是否真正生效：需要连接 + 原生回读为开启 + 目标在线且支持 <c>clipboard</c>。</summary>
    public bool IsEnabled => _session.IsConnected
        && _confirmed.Enabled
        && _target is { IsOnline: true, Capabilities.Clipboard: true };

    /// <summary>当前目标设备名（未解析到设备时退回上次记录的设备名）。</summary>
    public string? TargetDeviceName => _target?.DisplayName
        ?? (_confirmed.DeviceName is { Length: > 0 } name ? name : null);

    public bool IsBusy => _busy;

    /// <summary>给界面状态区用的完整说明（含未生效原因）。</summary>
    public string StatusText => _statusText;

    /// <summary>给托盘菜单用的短状态。</summary>
    public string TrayStatusText
    {
        get
        {
            if (!_session.IsConnected)
            {
                return "跨设备剪贴板：未连接";
            }

            if (IsEnabled)
            {
                return $"跨设备剪贴板：已开启（{DescribeDevice(_target?.DisplayName)}）";
            }

            return _confirmed.Enabled ? "跨设备剪贴板：已开启（未生效）" : "跨设备剪贴板：已关闭";
        }
    }

    /// <summary>每次状态（含生效判定）变化后触发，界面据此刷新开关与说明。</summary>
    public event Action? StateChanged;

    /// <summary>读回原生当前值并重新判定是否生效；不写设置。</summary>
    public async Task RefreshAsync()
    {
        if (!_session.IsConnected || _session.Client is not { } client)
        {
            _target = null;
            _statusText = _confirmed.Enabled
                ? $"上次为开启（{DescribeDevice(_confirmed.DeviceName)}），原生宿主未连接，当前状态未知"
                : "原生宿主未连接，跨设备剪贴板状态未知";
            Raise();
            return;
        }

        try
        {
            var devices = await client.ListDevicesAsync().ConfigureAwait(true);
            _target = PickTarget(devices);

            var settings = await client.GetFeatureSettingsAsync().ConfigureAwait(true);
            _confirmed = new ClipboardSyncState(
                settings.CrossDeviceClipboardEnabled,
                _target?.Id,
                _target?.DisplayName);
            _settings.ClipboardSync = _confirmed;
            _statusText = DescribeEffective();
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            _statusText = $"读取剪贴板状态失败：{ClipboardSyncPolicy.DescribeFailure(ex)}";
        }

        Raise();
    }

    /// <summary>开启 / 关闭：能力位校验 → 写入 → 回读 → 落盘。返回是否与请求一致。</summary>
    public async Task<bool> SetEnabledAsync(bool enabled)
    {
        if (_busy)
        {
            _statusText = "上一次剪贴板开关还未完成，请稍后重试";
            Raise();
            return false;
        }

        if (!_session.IsConnected || _session.Client is not { } client)
        {
            _statusText = "HyperConnect 原生宿主未连接，无法写入剪贴板开关";
            Raise();
            return false;
        }

        _busy = true;
        try
        {
            try
            {
                var devices = await client.ListDevicesAsync().ConfigureAwait(true);
                _target = PickTarget(devices);
            }
            catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
            {
                _statusText = $"读取互联设备失败：{ClipboardSyncPolicy.DescribeFailure(ex)}";
                return false;
            }

            // 关闭只要求连接：设备离线 / 不支持能力位时仍允许把原生总开关关掉。
            if (enabled)
            {
                var check = ClipboardSyncPolicy.Evaluate(new ClipboardSyncContext
                {
                    IsConnected = true,
                    HasTargetDevice = _target is not null,
                    TargetExists = _target is not null,
                    TargetOnline = _target?.IsOnline ?? false,
                    SupportsClipboard = _target?.Capabilities.Clipboard ?? false,
                    TargetName = _target?.DisplayName,
                });

                if (!check.Allowed)
                {
                    _statusText = check.Message;
                    return false;
                }
            }

            NativeReceipt receipt;
            try
            {
                receipt = await client.SetFeatureSettingAsync(
                    ClipboardSyncPolicy.SettingKey,
                    enabled).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
            {
                _statusText = ClipboardSyncPolicy.DescribeFailure(ex);
                return false;
            }

            if (!receipt.Accepted)
            {
                _statusText = receipt.Reason is { Length: > 0 } reason
                    ? $"原生拒绝剪贴板开关：{reason}"
                    : "原生拒绝剪贴板开关（回执 accepted=false，未说明原因）";
                AppLog.Warn($"HC 剪贴板开关被拒：{receipt.Raw?.ToJsonString()}");
                return false;
            }

            FeatureSettings readBack;
            try
            {
                readBack = await client.GetFeatureSettingsAsync().ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
            {
                _statusText = $"写入已受理，但读回失败：{ClipboardSyncPolicy.DescribeFailure(ex)}";
                return false;
            }

            var confirmation = ClipboardSyncPolicy.Confirm(enabled, readBack.CrossDeviceClipboardEnabled);
            _confirmed = new ClipboardSyncState(
                readBack.CrossDeviceClipboardEnabled,
                _target?.Id,
                _target?.DisplayName);
            _settings.ClipboardSync = _confirmed;

            var matched = readBack.CrossDeviceClipboardEnabled == enabled;
            _statusText = matched ? DescribeEffective() : confirmation.Message;

            AppLog.Write(
                $"HC 跨设备剪贴板：请求={enabled}，回读={readBack.CrossDeviceClipboardEnabled}，" +
                $"设备={_target?.DisplayName ?? "无"}");
            return matched;
        }
        finally
        {
            _busy = false;
            Raise();
        }
    }

    /// <summary>全局热键用：按原生总开关取反，不按「是否生效」取反（设备离线时仍能关掉）。</summary>
    public Task<bool> ToggleAsync() => SetEnabledAsync(!_confirmed.Enabled);

    private string DescribeEffective()
    {
        if (!_confirmed.Enabled)
        {
            return "已关闭跨设备剪贴板";
        }

        if (_target is null)
        {
            return "原生回读为开启，但没有互联赛道的目标设备，暂不生效";
        }

        var name = DescribeDevice(_target.DisplayName);
        if (!_target.Capabilities.Clipboard)
        {
            return $"原生回读为开启，但{name}不支持跨设备剪贴板，暂不生效";
        }

        return _target.IsOnline
            ? $"已开启：对{name}生效"
            : $"原生回读为开启，但{name}当前离线，暂不生效";
    }

    private void OnSessionStateChanged()
    {
        if (_session.IsConnected)
        {
            // 连接 / 重连完成后回读一次，托盘与状态区才不会沿用断开时的旧结论
            AppServices.Post(() => _ = RefreshAsync());
            return;
        }

        AppServices.Post(() =>
        {
            _target = null;
            _statusText = _confirmed.Enabled
                ? $"与原生宿主断开，上次为开启（{DescribeDevice(_confirmed.DeviceName)}）"
                : "与原生宿主断开，跨设备剪贴板状态未知";
            Raise();
        });
    }

    private void Raise() => StateChanged?.Invoke();

    private static InterconnectDevice? PickTarget(IReadOnlyList<InterconnectDevice> devices)
        => devices.FirstOrDefault(d => d.Selected && d.Capabilities.Clipboard)
            ?? devices.FirstOrDefault(d => d.Selected)
            ?? devices.FirstOrDefault(d => d.IsOnline && d.Capabilities.Clipboard)
            ?? devices.FirstOrDefault(d => d.IsOnline)
            ?? devices.FirstOrDefault();

    private static string DescribeDevice(string? name)
        => string.IsNullOrWhiteSpace(name) ? "目标设备" : $"「{name}」";
}
