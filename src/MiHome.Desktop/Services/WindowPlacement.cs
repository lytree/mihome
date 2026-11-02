using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace MiHome.Desktop.Services;

/// <summary>窗口落位：统一按「所在显示器的工作区」居中，避免依赖系统给的默认位置。</summary>
internal static class WindowPlacement
{
    /// <summary>按指定尺寸居中，并把尺寸收进工作区。</summary>
    public static void Center(AppWindow appWindow, int width, int height)
    {
        var work = GetWorkArea(appWindow);
        var w = Math.Clamp(width, 1, work.Width);
        var h = Math.Clamp(height, 1, work.Height);
        appWindow.MoveAndResize(new RectInt32(
            work.X + ((work.Width - w) / 2),
            work.Y + ((work.Height - h) / 2),
            w,
            h));
    }

    private static RectInt32 GetWorkArea(AppWindow appWindow)
        => DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary).WorkArea;
}
