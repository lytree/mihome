using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace MiHome.Desktop.Mvvm;

/// <summary>bool → Visibility；<see cref="Invert"/> 为 true 时反过来（用于「非空才显示」的取反场景）。</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    /// <summary>true 时折叠。</summary>
    public bool Invert { get; set; }

    /// <summary>折叠时是否用 Hidden（保留占位）而不是 Collapsed。</summary>
    public bool UseHidden { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is bool b && b;
        if (Invert)
        {
            flag = !flag;
        }

        if (flag)
        {
            return Visibility.Visible;
        }

        return UseHidden ? Visibility.Hidden : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Visibility visibility && visibility == Visibility.Visible;
}

/// <summary>取反的 bool（例如「运行中则禁用」）。</summary>
public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not bool b || !b;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not bool b || !b;
}

/// <summary>非空字符串（或集合 / 对象）→ Visible。</summary>
public sealed class NotEmptyToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var has = value switch
        {
            null => false,
            string text => text.Length > 0,
            System.Collections.ICollection collection => collection.Count > 0,
            _ => true,
        };

        if (Invert)
        {
            has = !has;
        }

        return has ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// 互联设备类型（<c>phone</c> / <c>pad</c> / <c>tv</c> …）→ Segoe Fluent Icons 字形。
/// </summary>
public sealed class DeviceTypeGlyphConverter : IValueConverter
{
    private const string DeviceGlyph = "\uE975";

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is string type
            ? type.ToLowerInvariant() switch
            {
                "phone" => "\uE8EA",
                "pad" or "tablet" => "\uE7F8",
                "tv" => "\uE7F4",
                "car" => "\uE804",
                "earphone" or "earbuds" => "\uE7F6",
                "camera" => "\uE722",
                _ => DeviceGlyph,
            }
            : DeviceGlyph;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>0～100 的进度 → 0～1 的比例（进度条 / 进度底条宽度）。</summary>
public sealed class PercentToRatioConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is double percent ? Math.Clamp(percent / 100d, 0d, 1d)
            : value is int integer ? Math.Clamp(integer / 100d, 0d, 1d)
            : 0d;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
