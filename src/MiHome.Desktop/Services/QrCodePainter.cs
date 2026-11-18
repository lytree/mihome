using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;

namespace MiHome.Desktop.Services;

/// <summary>把二维码点阵直接画成位图，交给 WPF 的 Image 显示。</summary>
/// <remarks>
/// 不引入图片文件：<see cref="QRCodeData"/> 已经是黑白点阵，写一张 Bgra32 位图就够，
/// 免掉 PNG 编解码与磁盘往返。二维码永远白底黑块，深色主题下也不会因为反色而扫不出来。
/// </remarks>
public static class QrCodePainter
{
    /// <summary>生成 <paramref name="text"/> 对应的二维码位图；内容为空时返回 <c>null</c>。</summary>
    /// <param name="text">要编码的内容。</param>
    /// <param name="pixelSize">目标边长（像素），实际边长按模块数取整。</param>
    public static BitmapSource? Create(string? text, int pixelSize = 240)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var matrix = data.ModuleMatrix;

        // 静区：扫码器需要二维码四周留白，否则容易识别失败
        const int quietZone = 2;
        var total = matrix.Count + quietZone * 2;

        var module = Math.Max(1, pixelSize / total);
        var side = module * total;
        var stride = side * 4;
        var pixels = new byte[stride * side];

        // 先铺白底（BGRA，非预乘不透明）
        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index] = 0xFF;
            pixels[index + 1] = 0xFF;
            pixels[index + 2] = 0xFF;
            pixels[index + 3] = 0xFF;
        }

        for (var row = 0; row < matrix.Count; row++)
        {
            var line = matrix[row];
            for (var column = 0; column < line.Count; column++)
            {
                if (!line[column])
                {
                    continue;
                }

                var y0 = (row + quietZone) * module;
                var x0 = (column + quietZone) * module;

                for (var y = y0; y < y0 + module; y++)
                {
                    var offset = y * stride + x0 * 4;
                    for (var x = 0; x < module; x++, offset += 4)
                    {
                        pixels[offset] = 0x00;
                        pixels[offset + 1] = 0x00;
                        pixels[offset + 2] = 0x00;
                        pixels[offset + 3] = 0xFF;
                    }
                }
            }
        }

        var bitmap = BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bitmap.Freeze();
        return bitmap;
    }
}
