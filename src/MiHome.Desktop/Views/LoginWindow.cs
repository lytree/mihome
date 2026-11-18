using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.Views;

/// <summary>扫码登录窗口：登录成功后自己关掉；点「暂不登录」照样能用设备互联。</summary>
/// <remarks>
/// 与主窗口同一套外观：自绘边框 + 圆形卡片 + MiSans；二维码直接用
/// <see cref="QrCodePainter"/> 生成位图，不落地图片文件。
/// </remarks>
public sealed class LoginWindow : Window
{
    private readonly Image _qrHost = new() { Width = 208, Height = 208, Stretch = Stretch.Uniform };
    private readonly TextBlock _status;
    private readonly Button _retry;
    private CancellationTokenSource? _cts;

    /// <summary>创建登录窗口。</summary>
    public LoginWindow()
    {
        Title = "登录米家账号";
        Width = 360;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(14),
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false,
        });

        _status = new TextBlock
        {
            Text = "正在获取二维码…",
            Margin = new Thickness(0, 12, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        };
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        _status.SetResourceReference(TextBlock.FontFamilyProperty, "MiSans");

        _retry = new Button
        {
            Content = "重新获取二维码",
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        _retry.SetResourceReference(StyleProperty, "BaseButtonStyle");
        _retry.Click += async (_, _) => await StartAsync();

        var qrFrame = new Border
        {
            Width = 224,
            Height = 224,
            CornerRadius = new CornerRadius(12),
            Background = Brushes.White,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = _qrHost,
        };
        qrFrame.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");

        var title = new TextBlock
        {
            Text = "登录米家账号",
            FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        title.SetResourceReference(TextBlock.FontFamilyProperty, "MiSansDemiBold");
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

        var hint = new TextBlock
        {
            Text = "设备互联不需要登录；登录后可以控制米家设备、场景与自动化。",
            Margin = new Thickness(0, 8, 0, 16),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            FontSize = 12,
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        hint.SetResourceReference(TextBlock.FontFamilyProperty, "MiSans");

        var skip = new Button
        {
            Content = "暂不登录",
            Margin = new Thickness(0, 14, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        skip.SetResourceReference(StyleProperty, "GhostButtonStyle");
        skip.Click += (_, _) => Close();

        var panel = new StackPanel();
        panel.Children.Add(title);
        panel.Children.Add(hint);
        panel.Children.Add(qrFrame);
        panel.Children.Add(_status);
        panel.Children.Add(_retry);
        panel.Children.Add(skip);

        var card = new Border
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(24, 20, 24, 20),
            Child = panel,
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardFillSolidBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");

        card.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState != MouseButtonState.Pressed)
            {
                return;
            }

            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
                // 拖动过程中松开：忽略
            }
        };

        Content = card;
        Loaded += async (_, _) => await StartAsync();
        Closed += (_, _) => Cancel();
    }

    /// <summary>这一次是否真的登录成功了（调用方据此决定要不要刷新设备目录）。</summary>
    public bool LoggedIn { get; private set; }

    private void Cancel()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    private async Task StartAsync()
    {
        Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var hub = App.Current.Hub;

        _retry.Visibility = Visibility.Collapsed;
        _qrHost.Source = null;
        _status.Text = "正在获取二维码…";

        try
        {
            var session = await hub.Api.BeginQrLoginAsync(token);
            if (session is null)
            {
                // 凭据还有效，不需要重新扫码
                _status.Text = "登录状态有效…";
                LoggedIn = true;
                Finish();
                return;
            }

            _qrHost.Source = QrCodePainter.Create(session.LoginUrl, 208);
            _status.Text = "请用米家 App 扫一扫";

            await hub.Api.CompleteQrLoginAsync(session, token);
            _status.Text = "登录成功，正在读取设备…";
            LoggedIn = true;
            Finish();
        }
        catch (OperationCanceledException)
        {
            // 窗口已经关掉，什么都不用做
        }
        catch (Exception ex)
        {
            _status.Text = $"登录失败：{ex.Message}";
            _retry.Visibility = Visibility.Visible;
        }
    }

    private void Finish()
    {
        Dispatcher.BeginInvoke(() =>
        {
            Close();
            App.Current.OnLoggedIn();
        });
    }
}
