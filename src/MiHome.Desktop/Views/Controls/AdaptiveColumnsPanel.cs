using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace MiHome.Desktop.Views.Controls;

/// <summary>
/// 自适应列面板：可用宽度够放两列时，把子元素按累计高度均衡地分到两列（列内保持原有顺序），
/// 不够时回落成单列纵向堆叠。设置页用它让卡片跟随窗口宽度重排，不再固定成一列窄卡片。
/// </summary>
public sealed class AdaptiveColumnsPanel : Panel
{
    public static readonly DependencyProperty MinColumnWidthProperty = DependencyProperty.Register(
        nameof(MinColumnWidth), typeof(double), typeof(AdaptiveColumnsPanel),
        new PropertyMetadata(440d, OnLayoutPropertyChanged));

    /// <summary>单列允许的最小宽度；放不下两列时自动回落单列。</summary>
    public double MinColumnWidth
    {
        get => (double)GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    public static readonly DependencyProperty ColumnSpacingProperty = DependencyProperty.Register(
        nameof(ColumnSpacing), typeof(double), typeof(AdaptiveColumnsPanel),
        new PropertyMetadata(12d, OnLayoutPropertyChanged));

    /// <summary>两列之间的横向间距。</summary>
    public double ColumnSpacing
    {
        get => (double)GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public static readonly DependencyProperty RowSpacingProperty = DependencyProperty.Register(
        nameof(RowSpacing), typeof(double), typeof(AdaptiveColumnsPanel),
        new PropertyMetadata(4d, OnLayoutPropertyChanged));

    /// <summary>列内相邻子元素之间的纵向间距。</summary>
    public double RowSpacing
    {
        get => (double)GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((AdaptiveColumnsPanel)d).InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = availableSize.Width;

        // 横向不受限时无法判断能放几列，退回纯纵向堆叠，避免给文本传入无穷宽度导致不换行
        if (double.IsInfinity(width) || double.IsNaN(width) || width <= 0)
        {
            var stackedHeight = 0.0;
            var stackedWidth = 0.0;
            foreach (var child in Children)
            {
                child.Measure(availableSize);
                stackedHeight += child.DesiredSize.Height + RowSpacing;
                stackedWidth = Math.Max(stackedWidth, child.DesiredSize.Width);
            }

            return new Size(stackedWidth, Math.Max(0, stackedHeight - RowSpacing));
        }

        var columns = ColumnCount(width);
        var columnWidth = (width - ColumnSpacing * (columns - 1)) / columns;
        var heights = new double[columns];

        foreach (var child in Children)
        {
            child.Measure(new Size(columnWidth, double.PositiveInfinity));
            var column = ShortestColumn(heights);
            heights[column] += child.DesiredSize.Height + RowSpacing;
        }

        var height = 0.0;
        foreach (var value in heights)
        {
            height = Math.Max(height, value);
        }

        return new Size(width, Math.Max(0, height - RowSpacing));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = finalSize.Width;
        if (double.IsInfinity(width) || double.IsNaN(width) || width <= 0)
        {
            return finalSize;
        }

        var columns = ColumnCount(width);
        var columnWidth = (width - ColumnSpacing * (columns - 1)) / columns;
        var heights = new double[columns];

        foreach (var child in Children)
        {
            var column = ShortestColumn(heights);
            var top = heights[column];

            // 高度用测量结果，不拉伸子元素：卡片保持自然高度，列尾留白而不是互相撑高
            child.Arrange(new Rect(
                column * (columnWidth + ColumnSpacing),
                top,
                columnWidth,
                child.DesiredSize.Height));

            heights[column] = top + child.DesiredSize.Height + RowSpacing;
        }

        return finalSize;
    }

    private int ColumnCount(double width)
    {
        var min = MinColumnWidth;
        return min > 0 && width >= (min * 2) + ColumnSpacing ? 2 : 1;
    }

    private static int ShortestColumn(double[] heights)
    {
        var index = 0;
        for (var i = 1; i < heights.Length; i++)
        {
            if (heights[i] < heights[index] - 0.5)
            {
                index = i;
            }
        }

        return index;
    }
}
