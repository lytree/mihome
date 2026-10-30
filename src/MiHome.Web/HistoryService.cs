using System.Globalization;

namespace MiHome.Web;

/// <summary>
/// 历史采样服务：定时把设备的数值属性写进 <see cref="HistoryStore"/>，并按保留天数裁剪。
/// </summary>
/// <remarks>
/// <para>用 <see cref="Timer"/> 而不是 <c>BackgroundService</c>：平台里已经有 RuleEngine 用同一套写法，
/// 且采样任务不该阻止应用启动（未登录时第一次 tick 会自己跳过）。</para>
/// <para>采样失败一律吞掉只记日志：历史数据是「尽量有」，绝不能因为一次读超时影响页面。</para>
/// </remarks>
public sealed class HistoryService : IDisposable
{
    private readonly PlatformService _platform;
    private readonly PlatformOptions _options;
    private readonly ILogger<HistoryService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Timer? _timer;

    private DateTimeOffset _lastPrune;
    private bool _seeded;

    public HistoryService(PlatformService platform, PlatformOptions options, ILogger<HistoryService> logger)
    {
        _platform = platform;
        _options = options;
        _logger = logger;
        Store = new HistoryStore(platform.DataDirectory, options.HistoryDays);

        if (!options.EnableHistory)
        {
            return;
        }

        // 首次采样晚十几秒：启动时先把设备目录、规格与推送通道准备好
        var due = TimeSpan.FromSeconds(options.Demo ? 2 : 15);
        _timer = new Timer(_ => _ = SampleOnceAsync(CancellationToken.None), null, due, options.HistoryInterval);
    }

    /// <summary>历史存储。</summary>
    public HistoryStore Store { get; }

    /// <summary>是否启用历史采样。</summary>
    public bool Enabled => _options.EnableHistory;

    /// <summary>采样间隔。</summary>
    public TimeSpan Interval => _options.HistoryInterval;

    /// <summary>采样一次，返回写入的设备数。</summary>
    public async Task<int> SampleOnceAsync(CancellationToken cancellationToken)
    {
        if (!_options.EnableHistory)
        {
            return 0;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_options.Demo && !_platform.Api.HasCredentials)
            {
                return 0;
            }

            if (_options.Demo)
            {
                SeedDemoHistory();
            }

            var samples = await _platform.SampleAsync(cancellationToken).ConfigureAwait(false);
            var at = DateTimeOffset.UtcNow;
            var written = 0;
            foreach (var sample in samples)
            {
                if (Store.Record(sample.Did, sample.Values, at))
                {
                    written++;
                }
            }

            if (written > 0)
            {
                _logger.LogDebug("历史采样写入 {Count} 台设备", written);
            }

            PruneIfNeeded(at);
            return written;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "历史采样失败");
            return 0;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>查询某台设备的曲线数据（按属性分组、降采样、带区间统计）。</summary>
    public async Task<HistoryDto> GetSeriesAsync(string did, double hours, int maxPoints, CancellationToken cancellationToken)
    {
        await _platform.EnsureLoadedAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        var info = _platform.Devices.FirstOrDefault(d => string.Equals(d.Did, did, StringComparison.Ordinal))
                   ?? throw new PlatformException(404, $"设备不存在：{did}");

        var span = TimeSpan.FromHours(Math.Clamp(hours, 1, Math.Max(1, Store.RetentionDays * 24)));
        var to = DateTimeOffset.UtcNow;
        var from = to - span;

        var raw = _options.EnableHistory
            ? Store.Read(did, from, maxPoints)
            : new Dictionary<string, List<HistoryPoint>>(StringComparer.Ordinal);

        var spec = _platform.FindSpec(did);
        var series = new List<(int Rank, HistorySeriesDto Dto)>();

        foreach (var (key, points) in raw)
        {
            if (points.Count == 0 || !TryParseKey(key, out var siid, out var piid))
            {
                continue;
            }

            var property = spec?.GetProperty(siid, piid);
            var values = points.Select(p => p.Value).ToList();
            var last = values[^1];
            var change = values.Count > 1 ? last - values[0] : 0;

            var dto = new HistorySeriesDto(
                Key: key,
                Name: property?.Name ?? key,
                Label: property is null ? key : ControlModel.LabelFor(property),
                Unit: property is null ? null : ControlModel.UnitFor(property),
                Points: points.Select(p => new HistoryPointDto(p.Time, p.Value)).ToList(),
                Min: values.Min(),
                Max: values.Max(),
                Avg: Math.Round(values.Average(), 2),
                Last: last,
                Change: Math.Round(change, 2));

            series.Add((ControlModel.ChartRank(property), dto));
        }

        return new HistoryDto(
            info.Did ?? did,
            _platform.DescribeDevice(did),
            Enabled: _options.EnableHistory,
            IntervalSeconds: (int)Math.Round(_options.HistoryInterval.TotalSeconds),
            RetentionDays: Store.RetentionDays,
            From: from,
            To: to,
            Series: series
                .OrderBy(item => item.Rank)
                .ThenByDescending(item => Math.Abs(item.Dto.Change ?? 0))
                .Take(6)
                .Select(item => item.Dto)
                .ToList());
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
            _logger.LogInformation("历史数据裁剪：移除 {Count} 条超过 {Days} 天的记录", removed, Store.RetentionDays);
        }
    }

    /// <summary>
    /// 演示模式补一段合成曲线。
    /// </summary>
    /// <remarks>
    /// 没有账号时设备值不会变化，曲线会是几条直线，看不出前端在做什么。
    /// 只在历史文件不存在时补一次，重启不会重复叠加。
    /// </remarks>
    private void SeedDemoHistory()
    {
        if (_seeded)
        {
            return;
        }

        _seeded = true;
        if (Store.HasHistory("demo-ht") || Store.HasHistory("demo-plug"))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var start = now.AddHours(-6);

        // 10 分钟一个点，覆盖最近 6 小时（与默认的 24 小时视图对得上）
        for (var i = 0; i <= 36; i++)
        {
            var at = start.AddMinutes(i * 10);
            var hour = at.Hour + at.Minute / 60.0;
            var temperature = 22.4 + 1.8 * Math.Sin((hour - 9) / 24 * Math.Tau) + 0.2 * Math.Sin(i * 1.7);
            var humidity = 55 + 6 * Math.Sin((hour - 13) / 24 * Math.Tau) + 1.2 * Math.Cos(i * 0.9);

            Store.Record(
                "demo-ht",
                new[]
                {
                    new HistoryValue("2.1", Math.Round(temperature, 1)),
                    new HistoryValue("2.2", Math.Round(humidity, 1)),
                    new HistoryValue("4.1", 88),
                },
                at);

            Store.Record(
                "demo-plug",
                new[]
                {
                    new HistoryValue("2.2", Math.Round(11.5 + 4.5 * Math.Sin(i * 0.55) + 1.1 * Math.Sin(i * 2.3), 1)),
                    new HistoryValue("3.1", Math.Round(0.35 + i * 0.004, 3)),
                },
                at);
        }

        _logger.LogInformation("演示模式已生成示例曲线（demo-ht / demo-plug，最近 6 小时）");
    }

    private static bool TryParseKey(string key, out int siid, out int piid)
    {
        siid = 0;
        piid = 0;
        var dot = key.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0 || dot == key.Length - 1)
        {
            return false;
        }

        return int.TryParse(key.AsSpan(0, dot), NumberStyles.Integer, CultureInfo.InvariantCulture, out siid)
               && int.TryParse(key.AsSpan(dot + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out piid);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _timer?.Dispose();
        _gate.Dispose();
    }
}
