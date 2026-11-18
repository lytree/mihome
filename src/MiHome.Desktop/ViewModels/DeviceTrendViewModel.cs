using System.Windows.Media;
using System.Collections.ObjectModel;
using System.Globalization;
using MiHome.Desktop.Controls;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Spec;

namespace MiHome.Desktop.ViewModels;

/// <summary>时间窗选项（设备详情页的 6 小时 / 24 小时 / 7 天）。</summary>
/// <param name="Title">按钮文字。</param>
/// <param name="Hours">时间跨度（小时）。</param>
public sealed record TrendWindow(string Title, double Hours);

/// <summary>一条曲线的图例与统计。</summary>
public sealed class TrendSeriesViewModel
{
    /// <summary>图例标题（属性中文名）。</summary>
    public required string Label { get; init; }

    /// <summary>单位。</summary>
    public string? Unit { get; init; }

    /// <summary>采样点。</summary>
    public required IReadOnlyList<HistoryPoint> Points { get; init; }

    /// <summary>线条颜色。</summary>
    public required System.Windows.Media.Color Color { get; init; }

    /// <summary>最新值文案。</summary>
    public required string LastText { get; init; }

    /// <summary>区间文案（最小值 – 最大值）。</summary>
    public required string RangeText { get; init; }

    /// <summary>均值文案。</summary>
    public required string AverageText { get; init; }
}

/// <summary>
/// 设备详情页的趋势区：从本地历史里取时间窗数据，降采样后交给 <see cref="TrendChart"/> 画线。
/// </summary>
/// <remarks>采样是后台定时做的（见 <see cref="HistorySampler"/>），这里只负责读和展示。</remarks>
public sealed class DeviceTrendViewModel : ObservableObject
{
    private const int MaxPoints = 180;
    private const int MaxSeries = 3;

    private readonly DeviceHub _hub;
    private string _status = string.Empty;
    private TrendWindow _selectedWindow;
    private bool _isBusy;

    /// <summary>创建趋势视图模型。</summary>
    public DeviceTrendViewModel(DeviceHub hub)
    {
        _hub = hub;
        _selectedWindow = Windows[1];
    }

    /// <summary>可选时间窗。</summary>
    public IReadOnlyList<TrendWindow> Windows { get; } = new[]
    {
        new TrendWindow("6 小时", 6),
        new TrendWindow("24 小时", 24),
        new TrendWindow("7 天", 168),
    };

    /// <summary>当前时间窗。</summary>
    public TrendWindow SelectedWindow
    {
        get => _selectedWindow;
        set
        {
            if (SetProperty(ref _selectedWindow, value))
            {
                OnPropertyChanged(nameof(IsSixHours));
                OnPropertyChanged(nameof(IsDay));
                OnPropertyChanged(nameof(IsWeek));
            }
        }
    }

    /// <summary>时间窗按钮的选中态。</summary>
    public bool IsSixHours => ReferenceEquals(SelectedWindow, Windows[0]);

    /// <summary>时间窗按钮的选中态。</summary>
    public bool IsDay => ReferenceEquals(SelectedWindow, Windows[1]);

    /// <summary>时间窗按钮的选中态。</summary>
    public bool IsWeek => ReferenceEquals(SelectedWindow, Windows[2]);

    /// <summary>曲线数据。</summary>
    public ObservableCollection<TrendSeriesViewModel> Series { get; } = new();

    /// <summary>给图表控件的扁平数据。</summary>
    public IReadOnlyList<ChartSeries> ChartSeries { get; private set; } = Array.Empty<ChartSeries>();

    /// <summary>状态行：采样节奏、保留天数或「没有数据」的原因。</summary>
    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    /// <summary>是否正在读取。</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    /// <summary>是否已经有可画的曲线。</summary>
    public bool HasSeries => Series.Count > 0;

    /// <summary>读取某台设备的曲线。</summary>
    public void Load(string did)
    {
        IsBusy = true;
        try
        {
            Series.Clear();
            ChartSeries = Array.Empty<ChartSeries>();

            var settings = _hub.Settings;
            if (!settings.HistoryEnabled)
            {
                Status = "历史采样已关闭（设置 → 历史曲线里可以打开）";
                OnPropertyChanged(nameof(HasSeries));
                return;
            }

            var store = App.Current.History?.Store;
            if (store is null)
            {
                Status = "历史采样服务尚未就绪";
                OnPropertyChanged(nameof(HasSeries));
                return;
            }

            var to = DateTimeOffset.UtcNow;
            var from = to.AddHours(-SelectedWindow.Hours);
            var raw = store.Read(did, from, MaxPoints);
            var spec = _hub.FindSpec(did);

            var built = new List<(int Rank, TrendSeriesViewModel Series)>();

            foreach (var (key, points) in raw)
            {
                if (points.Count == 0 || !TryParseKey(key, out var siid, out var piid))
                {
                    continue;
                }

                var property = spec?.GetProperty(siid, piid);
                var values = points.Select(point => point.Value).ToList();

                built.Add((HistorySampler.ChartRank(property), new TrendSeriesViewModel
                {
                    Label = property is null ? key : ControlFormatter.Label(property),
                    Unit = property is null ? null : ControlFormatter.Unit(property),
                    Points = points,
                    Color = TrendChart.ColorFor(0),
                    LastText = Format(values[^1], property),
                    RangeText = $"{ControlFormatter.Number(values.Min())} – {ControlFormatter.Number(values.Max())}",
                    AverageText = ControlFormatter.Number(Math.Round(values.Average(), 2)),
                }));
            }

            var ordered = built
                .OrderBy(item => item.Rank)
                .ThenByDescending(item => Math.Abs(item.Series.Points[^1].Value - item.Series.Points[0].Value))
                .Take(MaxSeries)
                .Select(item => item.Series)
                .ToList();

            for (var i = 0; i < ordered.Count; i += 1)
            {
                var item = ordered[i];
                Series.Add(new TrendSeriesViewModel
                {
                    Label = item.Label,
                    Unit = item.Unit,
                    Points = item.Points,
                    Color = TrendChart.ColorFor(i),
                    LastText = item.LastText,
                    RangeText = item.RangeText,
                    AverageText = item.AverageText,
                });
            }

            ChartSeries = Series
                .Select(item => new ChartSeries(item.Label, item.Unit, item.Points, item.Color))
                .ToList();

            if (Series.Count == 0)
            {
                Status = store.HasHistory(did)
                    ? $"这个时间窗内没有采样点，换个窗口看看（每 {settings.HistoryIntervalMinutes} 分钟采样一次）"
                    : $"还没有采样记录：应用运行期间每 {settings.HistoryIntervalMinutes} 分钟记一次，保留 {store.RetentionDays} 天";
            }
            else
            {
                Status = $"每 {settings.HistoryIntervalMinutes} 分钟采样一次 · 保留 {store.RetentionDays} 天 · 最多画 {MaxSeries} 条";
            }

            OnPropertyChanged(nameof(HasSeries));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>导出当前时间窗的原始采样（不降采样）为 CSV。</summary>
    public (string FileName, string Content, int Rows, int Columns)? ExportCsv(string did)
    {
        var store = App.Current.History?.Store;
        if (store is null)
        {
            return null;
        }

        var to = DateTimeOffset.UtcNow;
        var from = to.AddHours(-SelectedWindow.Hours);
        var rows = store.ReadRows(did, from);

        if (rows.Count == 0)
        {
            return null;
        }

        var spec = _hub.FindSpec(did);
        var columns = rows
            .SelectMany(row => row.Values.Keys)
            .Distinct(StringComparer.Ordinal)
            .Select(key =>
            {
                var property = TryParseKey(key, out var siid, out var piid) ? spec?.GetProperty(siid, piid) : null;
                var title = property is null
                    ? key
                    : string.IsNullOrEmpty(ControlFormatter.Unit(property))
                        ? ControlFormatter.Label(property)
                        : $"{ControlFormatter.Label(property)}({ControlFormatter.Unit(property)})";

                return (Key: key, Title: title, Rank: HistorySampler.ChartRank(property));
            })
            .OrderBy(column => column.Rank)
            .ThenBy(column => column.Key, StringComparer.Ordinal)
            .Select(column => (column.Key, column.Title))
            .ToList();

        var name = _hub.DisplayName(did);
        var content = HistoryCsv.Build(rows, columns);
        var fileName = $"{HistoryCsv.SafeFileName(name)}-{to.ToLocalTime():yyyyMMdd-HHmm}.csv";
        return (fileName, content, rows.Count, columns.Count);
    }

    private static string Format(double value, MiotProperty? property)
    {
        var text = ControlFormatter.Number(value);
        var unit = property is null ? null : ControlFormatter.Unit(property);
        return string.IsNullOrEmpty(unit) ? text : $"{text} {unit}";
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
}
