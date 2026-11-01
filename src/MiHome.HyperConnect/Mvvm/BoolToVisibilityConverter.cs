using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace MiHome.HyperConnect.Mvvm;

/// <summary>bool → Visibility（WinUI 没有内置转换器，这里补一个最常用的）。</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    /// <summary>true 时折叠（用于"运行中禁用"之类的反向场景）。</summary>
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var flag = value is bool b && b;
        if (Invert)
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => value is Visibility visibility && visibility == Visibility.Visible;
}
