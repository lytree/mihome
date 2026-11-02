using System.Runtime.InteropServices;
using MiHome.Desktop.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace MiHome.Desktop.Views;

/// <summary>
/// 托盘左键的快捷控制窗 / 常驻桌面的挂件窗。两者共用同一个内容页，
/// 差别只在置顶、透明度和初始位置。
/// </summary>
public sealed partial class BoardWindow : Window
{
    private const int ExpandedHeight = 340;
    private const int CollapsedHeight = 64;
    private const int WindowWidth = 430;

    private readonly BoardPage _page;
    private readonly bool _widget;

    /// <summary>创建面板窗口。</summary>
    public BoardWindow(DeviceHub hub, AppSettings settings, DispatcherQueue dispatcher, bool widget)
    {
        InitializeComponent();
        _widget = widget;

        Title = widget ? "米家挂件" : "快捷控制";
        _page = new BoardPage(hub, settings, dispatcher);
        RootGrid.Children.Add(_page);

        RootGrid.Opacity = widget ? Math.Clamp(settings.BoardOpacity, 20, 100) / 100.0 : 1;

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = widget ? settings.BoardTopMost : true;
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }

        _page.CollapseChanged += OnCollapseChanged;
        _page.HideRequested += HideWindow;
        _page.OpenMainRequested += () => App.Current.ShowMainWindow();

        if (widget)
        {
            AppWindow.IsShownInSwitchers = false;
        }
    }

    /// <summary>窗口当前是否可见。</summary>
    public bool IsVisible => AppWindow.IsVisible;

    /// <summary>隐藏窗口（不销毁，托盘可再次唤出）。</summary>
    public void HideWindow() => AppWindow.Hide();

    /// <summary>按设置刷新透明度与置顶。</summary>
    public void ApplySettings(AppSettings settings)
    {
        RootGrid.Opacity = _widget ? Math.Clamp(settings.BoardOpacity, 20, 100) / 100.0 : 1;

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = _widget ? settings.BoardTopMost : true;
        }
    }

    /// <summary>显示窗口；<paramref name="atCursor"/> 为真时贴在鼠标位置（托盘快捷面板用）。</summary>
    public void ShowWindow(bool atCursor)
    {
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = Math.Min(WindowWidth, work.Width);
        var height = Math.Min(ExpandedHeight, work.Height);

        var x = work.X + work.Width - width - 24;
        var y = work.Y + work.Height - height - 72;

        if (atCursor && TryGetCursor(out var cursor))
        {
            x = cursor.X - width / 2;
            y = cursor.Y - height / 2;
        }

        x = Math.Clamp(x, work.X, work.X + work.Width - width);
        y = Math.Clamp(y, work.Y, work.Y + work.Height - height);

        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
        AppWindow.Show();
        Activate();
    }

    private void OnCollapseChanged(bool collapsed)
    {
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = Math.Min(WindowWidth, work.Width);
        var height = collapsed ? CollapsedHeight : Math.Min(ExpandedHeight, work.Height);
        AppWindow.Resize(new SizeInt32(width, height));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    private static bool TryGetCursor(out NativePoint point) => GetCursorPos(out point);
}
