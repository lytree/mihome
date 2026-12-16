using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace MiHome.Desktop.Services;

/// <summary>窗口落位：一律按主显示器工作区居中，不依赖系统给的默认位置。</summary>
public static class WindowPlacement
{
    /// <summary>把窗口设成指定尺寸并居中到工作区（尺寸超界时就地夹紧）。</summary>
    public static void Center(Window window, double width, double height)
    {
        var area = App.Current?.Platform.Screens?.Primary.WorkingArea ?? new Rect(0, 0, 1920, 1080);
        var targetWidth = Math.Clamp(width, 640, area.Width);
        var targetHeight = Math.Clamp(height, 420, area.Height);

        window.Options.Size = new Size((float)targetWidth, (float)targetHeight);
        window.Options.Position = new Point(
            (float)(area.X + (area.Width - targetWidth) / 2),
            (float)(area.Y + (area.Height - targetHeight) / 2));
        window.StartupLocation = WindowStartupLocation.Manual;
    }

    /// <summary>把已有窗口摆到指定物理像素位置（控制中心贴托盘图标时用）。</summary>
    public static void PlaceAt(Window window, int x, int y)
    {
        window.Position = new Point(x, y);
    }
}
