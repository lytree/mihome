using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.Views;

/// <summary>
/// 托盘右键菜单：复刻官方 <c>TrayPopupWindow</c> 的自绘形态（透明窗 + 140 宽菜单项），
/// 但保留本项目的开关项（勾选）与状态项（灰显）。
/// </summary>
/// <remarks>
/// 位置按屏幕光标算（右键菜单跟着托盘图标走），窗口带 10 的透明外边距给投影，
/// 因此落位时要减掉这圈边距；点窗口外由 <see cref="OnDeactivated"/> 收起。
/// </remarks>
public sealed partial class TrayMenuWindow : Window
{
    /// <summary>同时只留一个菜单：再点右键时先把上一个关掉。</summary>
    private static TrayMenuWindow? _open;

    private bool _closing;

    /// <summary>按菜单项创建浮层（由 <see cref="ShowMenu"/> 负责显示与定位）。</summary>
    public TrayMenuWindow(IReadOnlyList<TrayMenuEntry> entries)
    {
        InitializeComponent();
        BuildMenuItems(entries);
        Closed += (_, _) =>
        {
            if (_open == this)
            {
                _open = null;
            }
        };
    }

    /// <summary>在屏幕坐标 <paramref name="x"/>/<paramref name="y"/>（物理像素，鼠标位置）附近弹出菜单。</summary>
    public static void ShowMenu(IReadOnlyList<TrayMenuEntry> entries, int x, int y)
    {
        _open?.CloseSafely();
        var window = new TrayMenuWindow(entries);
        _open = window;
        window.ShowNear(x, y);
    }

    private void BuildMenuItems(IReadOnlyList<TrayMenuEntry> entries)
    {
        foreach (var entry in entries)
        {
            if (entry.IsSeparator)
            {
                MenuItems.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(8, 4, 8, 4),
                    Background = (Brush)FindResource("TrayPopupSeparatorBrush"),
                });
                continue;
            }

            if (string.IsNullOrEmpty(entry.Text))
            {
                continue;
            }

            var button = new Button
            {
                Style = (Style)FindResource("TrayMenuItemStyle"),
                Content = CreateItemContent(entry),
                IsEnabled = entry.IsEnabled,
                // 状态项不参与命中测试，避免出现悬停底色
                IsHitTestVisible = entry.IsEnabled,
                // 勾选项要占满整行，右侧的对勾才能贴到行的右边而不是压在文字上
                HorizontalContentAlignment = entry.IsChecked
                    ? HorizontalAlignment.Stretch
                    : HorizontalAlignment.Left,
            };

            if (entry.IsEnabled && entry.Invoke is not null)
            {
                var invoke = entry.Invoke;
                button.Click += (_, _) =>
                {
                    CloseSafely();
                    invoke();
                };
            }

            MenuItems.Children.Add(button);
        }
    }

    /// <summary>菜单项内容：纯文字，或「文字 + 右侧勾」。</summary>
    private FrameworkElement CreateItemContent(TrayMenuEntry entry)
    {
        var text = new TextBlock
        {
            Text = entry.Text,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        if (!entry.IsChecked)
        {
            return text;
        }

        var grid = new Grid();
        grid.Children.Add(text);
        grid.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M1,4.2 L3.6,6.8 L8,1.4"),
            Stroke = (Brush)FindResource("AccentBrush"),
            StrokeThickness = 1.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 9,
            Height = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        });
        return grid;
    }

    /// <summary>落位：右边缘贴光标右侧、底边贴光标上方；上方不够就翻到下方，并夹进工作区。</summary>
    private void ShowNear(int x, int y)
    {
        Show();
        UpdateLayout();

        var dpi = VisualTreeHelper.GetDpi(this);
        var cursor = new Point(x / dpi.DpiScaleX, y / dpi.DpiScaleY);
        var work = SystemParameters.WorkArea;

        // 窗口整体比卡片大 20（四周各 10 的透明边距），落位时按卡片边缘对齐
        const double shadowMargin = 10;
        var left = cursor.X - ActualWidth + shadowMargin + 4;
        var top = cursor.Y - ActualHeight + shadowMargin + 4;

        left = Math.Max(work.Left, Math.Min(left, work.Right - ActualWidth));
        top = Math.Max(work.Top, Math.Min(top, work.Bottom - ActualHeight));

        Left = left;
        Top = top;
        Activate();
        if (!IsActive)
        {
            ForceForeground();
        }
    }

    /// <summary>
    /// 托盘右键时前台属于资源管理器，WPF 的 <see cref="Window.Activate"/> 常被前台锁拒绝；
    /// 临时共享输入队列把菜单窗口推上前台再断开（与官方托盘菜单同样的处理），
    /// 否则点菜单外不会收起、第一下点击只做激活。
    /// </summary>
    private void ForceForeground()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var foreground = GetForegroundWindow();
        var foregroundThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, out _);
        var ownThread = GetCurrentThreadId();
        var attached = foregroundThread != 0 && foregroundThread != ownThread
            && AttachThreadInput(ownThread, foregroundThread, true);
        try
        {
            SetForegroundWindow(handle);
        }
        finally
        {
            if (attached)
            {
                AttachThreadInput(ownThread, foregroundThread, false);
            }
        }
    }

    private void OnDeactivated(object? sender, EventArgs e) => CloseSafely();

    private void CloseSafely()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        try
        {
            Close();
        }
        catch (InvalidOperationException)
        {
            // 窗口已经在关闭流程里，忽略即可
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, bool doAttach);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
