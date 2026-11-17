using Microsoft.UI.Xaml.Data;

namespace MiHome.Desktop.Mvvm;

/// <summary>
/// 互联设备类型（<c>phone</c> / <c>pad</c> / <c>tv</c> …）→ Segoe Fluent Icons 字形。
/// <para>
/// 设备列表按电脑管家外壳的形态做成一排小卡，每台前面放一枚品类图标；
/// 字形取值与 <c>DeviceFeatureCatalog</c> / <c>Icons.xaml</c> 保持一致，不另起一套。
/// </para>
/// </summary>
public sealed class DeviceTypeGlyphConverter : IValueConverter
{
    /// <summary>取不到类型时的通用设备字形。</summary>
    private const string DeviceGlyph = "\uE975";

    public object Convert(object value, Type targetType, object parameter, string language)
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

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}
