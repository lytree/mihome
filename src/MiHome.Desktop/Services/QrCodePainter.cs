using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using QRCoder;

namespace MiHome.Desktop.Services;

/// <summary>把二维码点阵直接画成 WinUI 图形。</summary>
/// <remarks>
/// 不引入图片编码：<see cref="QRCodeData"/> 已经是黑白点阵，铺一层矩形就够了，
/// 免掉 PNG 编解码与 <c>BitmapImage</c> 的异步加载，深浅色主题下也不会因为反色而扫不出来。
/// </remarks>
public static class QrCodePainter
{
    /// <summary>在 <paramref name="host"/> 里画出 <paramref name="text"/> 对应的二维码。</summary>
    /// <param name="host">绘制宿主，尺寸决定二维码大小。</param>
    /// <param name="text">要编码的内容。</param>
    /// <param name="moduleSize">模块边长；传 0（默认）时按宿主尺寸自动反算。</param>
    /// <remarks>
    /// 点阵行列数随内容变化（版本越高越多），模块边长写死会让大矩阵溢出宿主，
    /// 而宿主带 <c>CornerRadius</c> 会裁剪子元素 —— 溢出部分直接被切掉，二维码就扫不出来。
    /// 所以这里按宿主尺寸取整反算模块边长，再把余量均分成四周留白。
    /// </remarks>
    public static void Paint(Grid host, string text, double moduleSize = 0)
    {
        host.Children.Clear();
        host.RowDefinitions.Clear();
        host.ColumnDefinitions.Clear();

        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var matrix = data.ModuleMatrix;

        // 静区：扫码器需要二维码四周留白，否则容易识别失败
        const int quietZone = 2;
        var total = matrix.Count + quietZone * 2;

        var side = ResolveHostSide(host);
        var module = moduleSize > 0 ? moduleSize : Math.Max(1, Math.Floor(side / total));

        // 宿主特别小时逐步退让，保证整块点阵都画得下
        while (module > 1 && module * total > side)
        {
            module -= 1;
        }

        var drawn = module * total;
        host.Padding = new Thickness(Math.Max(0, (side - drawn) / 2));

        for (var i = 0; i < total; i++)
        {
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(module) });
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(module) });
        }

        // 二维码永远白底黑块：深色主题下也要能被手机摄像头识别
        host.Background = new SolidColorBrush(Colors.White);
        var dark = new SolidColorBrush(Colors.Black);

        for (var row = 0; row < matrix.Count; row++)
        {
            var line = matrix[row];
            for (var column = 0; column < line.Count; column++)
            {
                if (!line[column])
                {
                    continue;
                }

                var cell = new Rectangle
                {
                    Fill = dark,
                    Width = module,
                    Height = module,
                };

                Grid.SetRow(cell, row + quietZone);
                Grid.SetColumn(cell, column + quietZone);
                host.Children.Add(cell);
            }
        }
    }

    /// <summary>宿主的可用边长：优先取布局后的实际尺寸，没布局时退回声明尺寸。</summary>
    private static double ResolveHostSide(Grid host)
    {
        var side = Math.Min(
            host.ActualWidth > 0 ? host.ActualWidth : host.Width,
            host.ActualHeight > 0 ? host.ActualHeight : host.Height);

        return double.IsNaN(side) || side <= 0 ? 240 : side;
    }
}
