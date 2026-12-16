using System.Windows;

namespace MiHome.Desktop.Services;

/// <summary>窗口落位：一律按主显示器工作区居中，不依赖系统给的默认位置。</summary>
public static class WindowPlacement
{
    /// <summary>把窗口设成指定尺寸并居中到工作区（尺寸超界时就地夹紧）。</summary>
    public static void Center(Window window, double width, double height)
    {
        var area = SystemParameters.WorkArea;
        var targetWidth = Math.Clamp(width, 640, area.Width);
        var targetHeight = Math.Clamp(height, 420, area.Height);

        window.Width = targetWidth;
        window.Height = targetHeight;
        window.Left = area.Left + (area.Width - targetWidth) / 2;
        window.Top = area.Top + (area.Height - targetHeight) / 2;
    }

    /// <summary>把已有窗口摆到指定物理像素位置（控制中心贴托盘图标时用）。</summary>
    public static void PlaceAt(Window window, int x, int y)
    {
        window.Left = x;
        window.Top = y;
    }
}
