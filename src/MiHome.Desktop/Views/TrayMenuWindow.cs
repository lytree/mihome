using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.Views;

/// <summary>托盘右键菜单浮层（自绘，按屏幕光标坐标弹出）。</summary>
public static class TrayMenuWindow
{
    private static Window? _current;

    public static void ShowMenu(IReadOnlyList<TrayMenuEntry> entries, int x, int y)
    {
        _current?.Close();
        Window? window = null;
        window = new Window(new WindowOptions
        {
            Title = "菜单",
            Size = new Size(200, 8 + entries.Count * 36 + entries.Count(e => e.IsSeparator) * 8),
            Resizable = false,
            ShowInTaskbar = false,
            Decorations = WindowDecorations.None,
            StartupLocation = WindowStartupLocation.Manual,
            ShowActivated = true,
        })
        {
            Content = new TrayMenuView(entries, () => window?.Close()),
        };
        window.Deactivated += _ => window.Close();
        window.Closed += _ =>
        {
            if (ReferenceEquals(_current, window))
            {
                _current = null;
            }
        };
        window.Position = new Point(x, y);
        _current = window;
        window.Show();
    }

    private sealed class TrayMenuView : Component
    {
        private readonly IReadOnlyList<TrayMenuEntry> _entries;
        private readonly Action _close;

        public TrayMenuView(IReadOnlyList<TrayMenuEntry> entries, Action close)
        {
            _entries = entries;
            _close = close;
        }

        protected override Node Build()
        {
            var root = new Div
            {
                Style = "width:100%;height:100%;padding:4px;display:flex;flex-direction:column;"
                    + "background-color:var(--tray-bg);border:1px solid var(--card-border);border-radius:8px;"
                    + "color:var(--tray-primary);font-family:MiSans;font-size:13px;" + UiTheme.CssVariables,
            };

            foreach (var entry in _entries)
            {
                if (entry.IsSeparator)
                {
                    root.Children.Add(new Div { Style = "height:1px;background-color:var(--divider);margin:4px 8px" });
                    continue;
                }

                var action = entry;
                root.Children.Add(new Button
                {
                    Style = "height:36px;padding:0 14px;justify-content:flex-start;align-items:center;border-radius:6px;"
                        + "background-color:transparent;color:var(--tray-primary);font-size:13px;display:flex",
                    OnClick = _ =>
                    {
                        _close();
                        action.Invoke?.Invoke();
                    },
                    Children = { new Text(action.Text) },
                });
            }

            return root;
        }
    }
}
