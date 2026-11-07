using MiHome.Spec;
using Microsoft.UI.Dispatching;

namespace MiHome.Desktop.Services;

/// <summary>
/// 定时开关：应用运行期间每 20 秒检查一次规则，到点就按规则开关设备。
/// </summary>
/// <remarks>
/// <para>只在应用开着的时候生效（最小化到任务栏也算），关掉程序不会触发——这是与米家 App 内定时最大的区别，
/// 界面上会明确写清楚。</para>
/// <para>错过时间不补执行，只提示一次：补执行会让人回到家发现灯自己亮了，比不执行更糟。</para>
/// </remarks>
public sealed class ScheduleService : IDisposable
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan LateTolerance = TimeSpan.FromMinutes(3);

    private readonly DeviceHub _hub;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _timer;
    private readonly object _gate = new();
    private bool _running;

    /// <summary>创建定时服务。</summary>
    public ScheduleService(DeviceHub hub, DispatcherQueue dispatcher)
    {
        _hub = hub;
        _dispatcher = dispatcher;
        _timer = dispatcher.CreateTimer();
        _timer.Interval = TickInterval;
        _timer.IsRepeating = true;
        _timer.Tick += async (_, _) => await TickAsync().ConfigureAwait(false);
    }

    /// <summary>需要提示给用户的提示（执行成功、失败、错过）：窗口内提示条与系统通知共用。</summary>
    public event Action<AppNotice>? Notified;

    /// <summary>规则被触发后（无论成功失败）通知界面刷新。</summary>
    public event EventHandler? RulesChanged;

    /// <summary>开始计时。</summary>
    public void Start()
    {
        if (!_timer.IsRunning)
        {
            _timer.Start();
        }
    }

    /// <summary>停止计时。</summary>
    public void Stop() => _timer.Stop();

    /// <summary>执行一次检查（测试与手动触发也用它）。</summary>
    public async Task TickAsync(DateTimeOffset? now = null)
    {
        if (_running)
        {
            return;
        }

        _running = true;
        try
        {
            var moment = now ?? DateTimeOffset.Now;
            var rules = _hub.Settings.Schedules;
            var changes = false;

            // 复制一份：执行过程中用户可能在设置页增删规则
            foreach (var rule in rules.ToList())
            {
                if (!rule.Enabled || rule.TimeOfDay is not { } target)
                {
                    continue;
                }

                var today = moment.ToString("yyyy-MM-dd");
                if (string.Equals(rule.LastRun, today, StringComparison.Ordinal))
                {
                    continue;
                }

                var todayTarget = new DateTimeOffset(moment.Year, moment.Month, moment.Day,
                    target.Hour, target.Minute, 0, moment.Offset);

                if (moment < todayTarget)
                {
                    continue;
                }

                var late = moment - todayTarget;
                rule.LastRun = today;
                changes = true;

                if (late > LateTolerance)
                {
                    Notify("定时未执行", $"错过了 {rule.Time} 的「{rule.DeviceName}」定时，未补执行", error: true);
                    continue;
                }

                await ExecuteAsync(rule).ConfigureAwait(false);
            }

            if (changes)
            {
                SettingsStore.Save(_hub.Settings);
                _dispatcher.TryEnqueue(() => RulesChanged?.Invoke(this, EventArgs.Empty));
            }
        }
        finally
        {
            _running = false;
        }
    }

    /// <summary>立即按规则执行一次（设置页的「立即试一次」）。</summary>
    public async Task<bool> RunNowAsync(ScheduleRule rule)
    {
        var ok = await ExecuteAsync(rule).ConfigureAwait(false);
        SettingsStore.Save(_hub.Settings);
        _dispatcher.TryEnqueue(() => RulesChanged?.Invoke(this, EventArgs.Empty));
        return ok;
    }

    private async Task<bool> ExecuteAsync(ScheduleRule rule)
    {
        string name = rule.DeviceName;

        try
        {
            await _hub.EnsureLoadedAsync(cancellationToken: CancellationToken.None).ConfigureAwait(false);

            var info = _hub.Devices.FirstOrDefault(d => string.Equals(d.Did, rule.Did, StringComparison.Ordinal));
            if (info is null)
            {
                Notify("定时执行失败", $"设备「{name}」已不在家庭里", error: true);
                return false;
            }

            name = info.Name ?? name;
            if (info.IsOnline == false)
            {
                Notify("定时已跳过", $"{name} 当前离线", error: true);
                return false;
            }

            var spec = _hub.FindSpec(rule.Did) ?? await _hub.LoadSpecAsync(info).ConfigureAwait(false);
            if (spec is null)
            {
                Notify("定时执行失败", $"{name} 没有可用的功能规格", error: true);
                return false;
            }

            var power = FindPowerProperty(spec);
            if (power is null)
            {
                Notify("定时执行失败", $"{name} 没有可写的开关属性", error: true);
                return false;
            }

            var result = await _hub.SetPropertyAsync(rule.Did, power, rule.TurnOn).ConfigureAwait(false);
            if (result.Code is 0 or 1)
            {
                Notify("定时已执行", $"已执行定时：{rule.Time} {name} → {(rule.TurnOn ? "开" : "关")}");
                return true;
            }

            Notify("定时执行失败", $"「{name}」返回 code={result.Code}", error: true);
            return false;
        }
        catch (Exception ex)
        {
            Notify("定时执行失败", $"{name}：{ex.Message}", error: true);
            return false;
        }
    }

    /// <summary>找到设备的电源开关属性（<c>on</c> 优先，其次第一个可写布尔属性）。</summary>
    public static MiotProperty? FindPowerProperty(MiotSpec spec)
    {
        var byName = spec.Properties.FirstOrDefault(p => p.Writable && string.Equals(p.Name, "on", StringComparison.OrdinalIgnoreCase));
        if (byName is not null)
        {
            return byName;
        }

        return spec.Properties.FirstOrDefault(p => p.Writable && p.Format == MiotFormat.Bool);
    }

    private void Notify(string title, string body, bool error = false)
    {
        var notice = new AppNotice(title, body, error);
        _dispatcher.TryEnqueue(() => Notified?.Invoke(notice));
    }

    /// <inheritdoc />
    public void Dispose() => _timer.Stop();
}
