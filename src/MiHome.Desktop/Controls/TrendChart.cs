using MiHome.Desktop.Services;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace MiHome.Desktop.Controls;

/// <summary>一条曲线：标签、单位、采样点与颜色。</summary>
/// <param name="Label">属性名（中文优先）。</param>
/// <param name="Unit">单位（可空）。</param>
/// <param name="Points">按时间升序的采样点。</param>
/// <param name="Color">线条颜色。</param>
public sealed record ChartSeries(string Label, string? Unit, IReadOnlyList<HistoryPoint> Points, Windows.UI.Color Color);

/// <summary>
/// 轻量趋势图：把若干条曲线画在同一块画布上，横轴时间、纵轴数值。
/// </summary>
/// <remarks>
/// <para>不引图表库：只需要折线 + 几条网格线 + 两三个刻度，自绘比拉一个依赖更省。</para>
/// <para>颜色用中间调，浅色与深色主题下都能看清；网格与文字跟随主题资源。</para>
/// </remarks>
public sealed class TrendChart : Canvas
{
    private static readonly Windows.UI.Color[] Palette =
    {
        Windows.UI.Color.FromArgb(255, 0x0F, 0x6C, 0xBD),   // 蓝
        Windows.UI.Color.FromArgb(255, 0x0F, 0x7B, 0x6C),   // 青
        Windows.UI.Color.FromArgb(255, 0xC2, 0x39, 0xB3),   // 品红
    };

    private const double LeftPadding = 2;
    private const double RightPadding = 46;
    private const double TopPadding = 10;
    private const double BottomPadding = 18;

    private IReadOnlyList<ChartSeries> _series = Array.Empty<ChartSeries>();

    /// <summary>创建趋势图画布。</summary>
    public TrendChart()
    {
        MinHeight = 120;
        SizeChanged += (_, _) => Redraw();
    }

    /// <summary>给第 <paramref name="index"/> 条曲线分配的颜色。</summary>
    public static Windows.UI.Color ColorFor(int index) => Palette[index % Palette.Length];

    /// <summary>设置数据并重绘（最多画三条，超出的在调用方截断）。</summary>
    public void SetSeries(IReadOnlyList<ChartSeries> series)
    {
        _series = series;
        Redraw();
    }

    private void Redraw()
    {
        Children.Clear();

        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 40 || height < 40)
        {
            return;
        }

        var plotWidth = width - LeftPadding - RightPadding;
        var plotHeight = height - TopPadding - BottomPadding;
        if (plotWidth <= 10 || plotHeight <= 10)
        {
            return;
        }

        var points = _series.SelectMany(series => series.Points).ToList();
        if (points.Count == 0)
        {
            Children.Add(Caption("暂无采样数据", LeftPadding + 4, TopPadding + plotHeight / 2 - 8));
            return;
        }

        var from = points.Min(point => point.Time);
        var to = points.Max(point => point.Time);
        var min = points.Min(point => point.Value);
        var max = points.Max(point => point.Value);

        if (Math.Abs(max - min) < 0.0001)
        {
            // 一条水平线画在正中间更有信息量，同时避免除零
            var padding = Math.Abs(max) < 0.0001 ? 1 : Math.Abs(max) * 0.1;
            min -= padding;
            max += padding;
        }

        DrawGrid(plotWidth, plotHeight, min, max);
        DrawTimeAxis(plotWidth, plotHeight, from, to);

        foreach (var (series, index) in _series.Select((value, i) => (value, i)))
        {
            if (series.Points.Count == 0)
            {
                continue;
            }

            var line = new Polyline
            {
                Stroke = new SolidColorBrush(series.Color),
                StrokeThickness = 1.6,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
            };

            foreach (var point in series.Points)
            {
                line.Points.Add(new Windows.Foundation.Point(
                    LeftPadding + ScaleX(point.Time, from, to, plotWidth),
                    TopPadding + ScaleY(point.Value, min, max, plotHeight)));
            }

            Children.Add(line);
        }
    }

    private void DrawGrid(double plotWidth, double plotHeight, double min, double max)
    {
        var grid = new SolidColorBrush(Colors.Gray) { Opacity = 0.28 };
        var label = new SolidColorBrush(Colors.Gray) { Opacity = 0.9 };

        for (var i = 0; i < 3; i += 1)
        {
            var ratio = i / 2.0;
            var y = TopPadding + plotHeight * ratio;

            var line = new Line
            {
                X1 = LeftPadding,
                X2 = LeftPadding + plotWidth,
                Y1 = y,
                Y2 = y,
                Stroke = grid,
                StrokeThickness = 1,
            };

            if (i == 1)
            {
                line.StrokeDashArray = new DoubleCollection { 4, 3 };
            }

            Children.Add(line);

            var value = max - (max - min) * ratio;
            var text = Caption(FormatValue(value), LeftPadding + plotWidth + 6, y - 8);
            text.Foreground = label;
            Children.Add(text);
        }
    }

    private void DrawTimeAxis(double plotWidth, double plotHeight, long from, long to)
    {
        var brush = new SolidColorBrush(Colors.Gray) { Opacity = 0.9 };

        var start = Caption(FormatTime(from), LeftPadding, TopPadding + plotHeight + 2);
        start.Foreground = brush;
        Children.Add(start);

        var end = Caption(FormatTime(to), 0, TopPadding + plotHeight + 2);
        end.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        end.Foreground = brush;
        var endWidth = end.DesiredSize.Width;
        SetLeft(end, LeftPadding + plotWidth - endWidth);
        Children.Add(end);
    }

    private TextBlock Caption(string text, double left, double top)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = 11,
            FontWeight = FontWeights.Normal,
            Foreground = new SolidColorBrush(Colors.Gray),
            IsHitTestVisible = false,
        };

        SetLeft(block, left);
        SetTop(block, top);
        return block;
    }

    private static double ScaleX(long time, long from, long to, double width)
        => to <= from ? 0 : (time - from) * width / (to - from);

    private static double ScaleY(double value, double min, double max, double height)
        => max <= min ? height / 2 : height - (value - min) * height / (max - min);

    private static string FormatValue(double value)
        => Math.Abs(value) >= 1000
            ? value.ToString("0")
            : Math.Abs(value) >= 10 ? value.ToString("0.#") : value.ToString("0.##");

    private static string FormatTime(long time)
    {
        var local = DateTimeOffset.FromUnixTimeMilliseconds(time).ToLocalTime();
        return local.Date == DateTimeOffset.Now.Date ? local.ToString("HH:mm") : local.ToString("MM-dd HH:mm");
    }
}
