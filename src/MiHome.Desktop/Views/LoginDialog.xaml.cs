using MiHome.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views;

/// <summary>扫码登录对话框：盖在主壳上，登录成功后自己关掉；关掉「暂不登录」照样能用设备互联。</summary>
public sealed partial class LoginDialog : ContentDialog
{
    private CancellationTokenSource? _cts;

    /// <summary>创建对话框。</summary>
    public LoginDialog()
    {
        InitializeComponent();
        Opened += async (_, _) => await StartAsync();
        Closed += OnClosed;
    }

    /// <summary>这一次是否真的登录成功了（调用方据此决定要不要刷新设备目录）。</summary>
    public bool LoggedIn { get; private set; }

    private void OnClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        // 对话框关掉就没人看二维码了：停掉长轮询，避免后台还在等手机确认
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    private async Task StartAsync()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        var hub = App.Current.Hub;

        RetryButton.Visibility = Visibility.Collapsed;
        QrSpinner.IsActive = true;
        QrHost.Children.Clear();
        StatusText.Text = "正在获取二维码…";

        try
        {
            var session = await hub.Api.BeginQrLoginAsync(token);
            if (session is null)
            {
                // 凭据还有效，不需要重新扫码
                StatusText.Text = "登录状态有效…";
                LoggedIn = true;
                Hide();
                App.Current.OnLoggedIn();
                return;
            }

            QrCodePainter.Paint(QrHost, session.LoginUrl);
            QrSpinner.IsActive = false;
            StatusText.Text = "请用米家 App 扫一扫";

            await hub.Api.CompleteQrLoginAsync(session, token);
            StatusText.Text = "登录成功，正在读取设备…";
            LoggedIn = true;
            Hide();
            App.Current.OnLoggedIn();
        }
        catch (OperationCanceledException)
        {
            // 对话框已经关掉，什么都不用做
        }
        catch (Exception ex)
        {
            QrSpinner.IsActive = false;
            StatusText.Text = $"登录失败：{ex.Message}";
            RetryButton.Visibility = Visibility.Visible;
        }
    }

    private async void OnRetryClick(object sender, RoutedEventArgs e) => await StartAsync();
}
