using MiHome.Spec;
using Microsoft.UI.Dispatching;

namespace MiHome.Desktop.Services;

/// <summary>
/// 历史采样：应用运行期间定时把在线设备的数值属性写进 <see cref="DeviceHistory"/>，并按保留天数裁剪。
/// </summary>
/// <remarks>
/// <para>只在应用开着的时候采样（最小化到托盘也算），关掉程序就没有新点。</para>
/// <para>采样失败一律吞掉只记日志：历史数据是「尽量有」，不能因为一次读超时影响界面。</para>
/// <para>只记录数值型属性 —— 开关量、枚举、颜色不画线（把它们连成折线没有意义）。</para>
/// </remarks>
public sealed class HistorySampler : IDisposable
{
    /// <summary>首次采样延迟：启动时先把设备目录、规格与推送通道准备好。</summary>
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(20);

    /// <summary>曲线里最值得看的属性，越靠前越优先。</summary>
    private static readonly string[] ChartPriority =
    {
        "temperature",
        "relative-humidity",
        "pm2_5",
        "pm10",
        "co2",
        "illuminance",
        "electrical-power",
        "power-consumption",
        "battery-level",
        "voltage",
    };

    /// <summary>画成曲线没有意义的属性（颜色是 0xRRGGBB，纵向比较毫无意义）。</summary>
    private static readonly string[] NotChartable = { "color", "rgb", "on", "fault", "status" };

    private readonly DeviceHub _hub;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _timer;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private DateTimeOffset _lastPrune;
    private bool _sampling;

    /// <summary>创建采样服务。</summary>
    public HistorySampler(DeviceHub hub, DispatcherQueue dispatcher)
    {
        _hub = hub;
        _dispatcher = dispatcher;

        Store = new DeviceHistory(SettingsStore.DataDirectory, hub.Settings.HistoryDays);

        _timer = dispatcher.CreateTimer();
        _timer.Interval = ResolveInterval(hub.Settings);
        _timer.IsRepeating = true;
        _timer.Tick += async (_, _) => await SampleOnceAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>历史存储（界面查曲线用）。</summary>
    public DeviceHistory Store { get; private set; }

    /// <summary>是否启用采样。</summary>
    public bool Enabled => _hub.Settings.HistoryEnabled;

    /// <summary>采样间隔。</summary>
    public TimeSpan Interval => ResolveInterval(_hub.Settings);

    /// <summary>采样完成（写入设备数 &gt; 0）后触发，界面刷新曲线用。</summary>
    public event EventHandler? Sampled;

    /// <summary>开始计时（首次采样晚 20 秒）。</summary>
    public void Start()
    {
        if (_hub.Settings.HistoryEnabled && !_timer.IsRunning)
        {
            _timer.Start();
            _ = Task.Delay(StartupDelay).ContinueWith(
                _ => _ = SampleOnceAsync(CancellationToken.None),
                TaskScheduler.Default);
        }
    }

    /// <summary>停止计时。</summary>
    public void Stop() => _timer.Stop();

    /// <summary>设置变更后重新套用间隔与保留天数（采样开关关掉时停表）。</summary>
    public void ApplySettings()
    {
        var settings = _hub.Settings;
        _timer.Interval = ResolveInterval(settings);

        if (Store.RetentionDays != Math.Clamp(settings.HistoryDays, 1, 90))
        {
            Store = new DeviceHistory(SettingsStore.DataDirectory, settings.HistoryDays);
        }

        if (!settings.HistoryEnabled)
        {
            _timer.Stop();
            return;
        }

        if (!_timer.IsRunning)
        {
            _timer.Start();
        }
    }

    /// <summary>采样一次，返回写入的设备数。</summary>
    public async Task<int> SampleOnceAsync(CancellationToken cancellationToken)
    {
        if (!_hub.Settings.HistoryEnabled || _sampling)
        {
            return 0;
        }

        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return 0;
        }

        _sampling = true;
        try
        {
            if (!_hub.HasCredentials && _hub.Devices.Count == 0)
            {
                return 0;
            }

            await _hub.EnsureLoadedAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

            var dids = _hub.Devices
                .Where(device => !string.IsNullOrEmpty(device.Did) && device.IsOnline != false)
                .Select(device => device.Did!)
                .Take(40)
                .ToList();

            if (dids.Count == 0)
            {
                return 0;
            }

            try
            {
                await _hub.ReadValuesAsync(dids, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 读值失败也照样把缓存里已有的值写下来，聊胜于无
                AppLog.Write($"历史采样读值失败：{ex.Message}");
            }

            var at = DateTimeOffset.UtcNow;
            var written = 0;

            foreach (var did in dids)
            {
                var points = Collect(did);
                if (points.Count > 0 && Store.Record(did, points, at))
                {
                    written++;
                }
            }

            PruneIfNeeded(at);

            if (written > 0)
            {
                _dispatcher.TryEnqueue(() => Sampled?.Invoke(this, EventArgs.Empty));
            }

            return written;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception ex)
        {
            AppLog.Write($"历史采样失败：{ex.Message}");
            return 0;
        }
        finally
        {
            _sampling = false;
            _gate.Release();
        }
    }

    /// <summary>取一台设备当前缓存里的可画属性值。</summary>
    private List<KeyValuePair<string, double>> Collect(string did)
    {
        var spec = _hub.FindSpec(did);
        if (spec is null)
        {
            return new List<KeyValuePair<string, double>>();
        }

        var values = _hub.Snapshot(did);
        var points = new List<KeyValuePair<string, double>>();

        foreach (var property in Chartable(spec))
        {
            var key = DeviceHub.PropertyKey(property.Service.Iid, property.Iid);
            var raw = values.TryGetValue(key, out var byKey)
                ? byKey
                : values.TryGetValue(property.Name, out var byName) ? byName : null;

            if (raw is null)
            {
                continue;
            }

            var number = ControlFormatter.SafeNumber(raw);
            if (double.IsFinite(number))
            {
                points.Add(new KeyValuePair<string, double>(key, number));
            }
        }

        return points;
    }

    /// <summary>能画成曲线的属性，按「最值得看」排序。</summary>
    public static IReadOnlyList<MiotProperty> Chartable(MiotSpec spec) => spec.Properties
        .Where(property => property.Readable)
        .Where(property => property.ValueList.Count == 0)
        .Where(property => property.Format is MiotFormat.Int or MiotFormat.UInt or MiotFormat.Float)
        .Where(property => Array.IndexOf(NotChartable, property.Name) < 0)
        .OrderBy(ChartRank)
        .ThenBy(property => property.Service.Iid)
        .ThenBy(property => property.Iid)
        .ToList();

    /// <summary>曲线的优先级（越小越先画）。</summary>
    public static int ChartRank(MiotProperty? property)
    {
        if (property is null)
        {
            return 99;
        }

        var index = Array.IndexOf(ChartPriority, property.Name);
        return index >= 0 ? index : 50;
    }

    /// <summary>裁掉过期历史；每小时最多跑一次。</summary>
    private void PruneIfNeeded(DateTimeOffset now)
    {
        if (_lastPrune != default && now - _lastPrune < TimeSpan.FromHours(1))
        {
            return;
        }

        _lastPrune = now;
        var removed = Store.Prune(now);
        if (removed > 0)
        {
            AppLog.Write($"历史数据裁剪：移除 {removed} 条超过 {Store.RetentionDays} 天的记录");
        }
    }

    private static TimeSpan ResolveInterval(AppSettings settings)
    {
        var minutes = Math.Clamp(settings.HistoryIntervalMinutes, 1, 60);
        return TimeSpan.FromMinutes(minutes);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _timer.Stop();
        _gate.Dispose();
    }
}
