using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace MiHome.Desktop.Controls;

/// <summary>
/// 界面缩放宿主：按倍数重排子元素并做渲染变换，布局尺寸也按倍数换算，
/// 所以缩放后滚动区域与命中测试仍然正确（不是简单的视觉拉伸）。
/// </summary>
public sealed class ScaleHost : Panel
{
    private double _scale = 1;

    /// <summary>缩放倍数（1 表示 100%）。</summary>
    public double ScaleFactor
    {
        get => _scale;
        set
        {
            var clamped = Math.Clamp(value, 0.5, 2.0);
            if (Math.Abs(_scale - clamped) < 0.001)
            {
                return;
            }

            _scale = clamped;
            RenderTransformOrigin = new Point(0, 0);
            RenderTransform = new ScaleTransform { ScaleX = _scale, ScaleY = _scale };
            InvalidateMeasure();
            InvalidateArrange();
        }
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0)
        {
            return default;
        }

        var child = Children[0];
        var inverse = 1 / _scale;
        var available = new Size(
            double.IsInfinity(availableSize.Width) ? double.PositiveInfinity : availableSize.Width * inverse,
            double.IsInfinity(availableSize.Height) ? double.PositiveInfinity : availableSize.Height * inverse);

        child.Measure(available);
        return new Size(child.DesiredSize.Width * _scale, child.DesiredSize.Height * _scale);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0)
        {
            return finalSize;
        }

        Children[0].Arrange(new Rect(0, 0, finalSize.Width / _scale, finalSize.Height / _scale));
        return finalSize;
    }
}
