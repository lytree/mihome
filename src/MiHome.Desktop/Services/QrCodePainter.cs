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
    public static void Paint(Grid host, string text, double moduleSize = 6)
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

        for (var i = 0; i < total; i++)
        {
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(moduleSize) });
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(moduleSize) });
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
                    Width = moduleSize,
                    Height = moduleSize,
                };

                Grid.SetRow(cell, row + quietZone);
                Grid.SetColumn(cell, column + quietZone);
                host.Children.Add(cell);
            }
        }
    }
}
