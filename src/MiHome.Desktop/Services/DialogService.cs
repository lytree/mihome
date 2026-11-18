using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace MiHome.Desktop.Services;

/// <summary>对话框返回值。</summary>
public enum DialogOutcome
{
    /// <summary>没点任何按钮就关掉了（Esc / 右上角关闭）。</summary>
    None,
    /// <summary>主按钮。</summary>
    Primary,
    /// <summary>次按钮。</summary>
    Secondary,
    /// <summary>关闭按钮。</summary>
    Close,
}

/// <summary>
/// 应用内对话框：WPF 没有 WinUI 的 ContentDialog，这里统一自绘一个模态小窗。
/// </summary>
/// <remarks>
/// 全部由代码构建，不单开 XAML：标题 / 正文 / 1～3 个按钮的组合足够简单，
/// 而主题资源一律走 <c>DynamicResource</c>，深浅色切换不用改代码。
/// 用 <see cref="Window.ShowDialog"/> 起嵌套消息循环，调用点保持同步语义，
/// 因此这里返回已经完成的 <see cref="Task"/> 结果由 <see cref="Show"/> 直接给出。
/// </remarks>
public static class DialogService
{
    /// <summary>确认框：主按钮 + 取消。</summary>
    public static Task<bool> ConfirmAsync(string title, string message, string primaryText = "确定", string? closeText = "取消")
        => Task.FromResult(Show(title, message, primaryText, null, closeText) == DialogOutcome.Primary);

    /// <summary>提示框：只有一个「知道了」。</summary>
    public static Task AlertAsync(string title, string message, string closeText = "知道了")
    {
        Show(title, message, null, null, closeText);
        return Task.CompletedTask;
    }

    /// <summary>带自定义内容的对话框（小爱语音、更新说明这类）。</summary>
    public static Task<DialogOutcome> ShowContentAsync(
        string title,
        FrameworkElement content,
        string? primaryText = "确定",
        string? secondaryText = null,
        string? closeText = "取消")
        => Task.FromResult(Show(title, null, primaryText, secondaryText, closeText, content, 520));

    /// <summary>同步弹出对话框并返回点了哪个按钮。</summary>
    public static DialogOutcome Show(
        string title,
        string? message,
        string? primaryText = "确定",
        string? secondaryText = null,
        string? closeText = "取消",
        FrameworkElement? content = null,
        double width = 440)
    {
        if (!Application.Current.Dispatcher.CheckAccess())
        {
            return Application.Current.Dispatcher.Invoke(
                () => Show(title, message, primaryText, secondaryText, closeText, content, width));
        }

        var window = new DialogWindow(title, message, content, primaryText, secondaryText, closeText, width);

        // 跟随当前激活窗口居中（主窗口收进托盘时没有激活窗口，就居中到屏幕）
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible && w.IsActive);
        if (owner is not null)
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        window.ShowDialog();
        return window.Result;
    }
}

/// <summary>自绘对话框窗体（无系统标题栏，1px 描边 + 圆角 14）。</summary>
internal sealed class DialogWindow : Window
{
    public DialogWindow(
        string title,
        string? message,
        FrameworkElement? content,
        string? primaryText,
        string? secondaryText,
        string? closeText,
        double width)
    {
        Result = DialogOutcome.None;

        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;

        var chrome = new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(14),
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false,
        };
        WindowChrome.SetWindowChrome(this, chrome);

        var root = new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = (Brush)Find("CardFillSolidBrush"),
            BorderBrush = (Brush)Find("CardBorderBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(22, 18, 22, 18),
        };
        root.SetResourceReference(Border.BackgroundProperty, "CardFillSolidBrush");
        root.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");

        var panel = new StackPanel();

        var titleBlock = new TextBlock
        {
            Text = title,
            FontFamily = (FontFamily)Find("MiSansDemiBold"),
            FontSize = 16,
            TextWrapping = TextWrapping.Wrap,
        };
        titleBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        panel.Children.Add(titleBlock);

        if (!string.IsNullOrEmpty(message))
        {
            var body = new TextBlock
            {
                Text = message,
                FontFamily = (FontFamily)Find("MiSans"),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 0),
                LineHeight = 21,
            };
            body.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            panel.Children.Add(body);
        }

        if (content is not null)
        {
            content.Margin = new Thickness(0, 14, 0, 0);
            panel.Children.Add(content);
        }

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0),
        };

        if (!string.IsNullOrEmpty(primaryText))
        {
            var primary = MakeButton(primaryText, "PrimaryButtonStyle");
            primary.Click += (_, _) => Finish(DialogOutcome.Primary);
            buttons.Children.Add(primary);
        }

        if (!string.IsNullOrEmpty(secondaryText))
        {
            var secondary = MakeButton(secondaryText, "BaseButtonStyle");
            secondary.Margin = new Thickness(8, 0, 0, 0);
            secondary.Click += (_, _) => Finish(DialogOutcome.Secondary);
            buttons.Children.Add(secondary);
        }

        if (!string.IsNullOrEmpty(closeText))
        {
            var close = MakeButton(closeText, "GhostButtonStyle");
            close.Margin = new Thickness(8, 0, 0, 0);
            close.Foreground = (Brush)Find("TextSecondaryBrush");
            close.Click += (_, _) => Finish(DialogOutcome.Close);
            buttons.Children.Add(close);
        }

        panel.Children.Add(buttons);
        root.Child = panel;
        Content = root;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Finish(DialogOutcome.Close);
            }
        };

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                }
                catch (InvalidOperationException)
                {
                    // 还没按下就松开了：忽略
                }
            }
        };
    }

    /// <summary>点了哪个按钮。</summary>
    public DialogOutcome Result { get; private set; }

    private void Finish(DialogOutcome result)
    {
        Result = result;
        Close();
    }

    private Button MakeButton(string text, string styleKey)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 76,
            Style = (Style)Find(styleKey),
        };
        return button;
    }

    private static object Find(string key)
        => Application.Current.TryFindResource(key)
           ?? throw new InvalidOperationException($"资源缺失：{key}");
}
