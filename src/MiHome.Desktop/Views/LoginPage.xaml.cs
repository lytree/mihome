using MiHome.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MiHome.Desktop.Views;

/// <summary>扫码登录页：拿到登录链接后画二维码，再长轮询等手机确认。</summary>
public sealed partial class LoginPage : Page
{
    private CancellationTokenSource? _cts;

    /// <summary>创建页面。</summary>
    public LoginPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await StartAsync();
    }

    /// <inheritdoc />
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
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
        FooterText.Text = $"数据目录：{SettingsStore.DataDirectory}\n凭据文件：{hub.AuthFilePath}";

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
                StatusText.Text = "登录状态有效，正在进入…";
                GoToShell();
                return;
            }

            QrCodePainter.Paint(QrHost, session.LoginUrl);
            QrSpinner.IsActive = false;
            StatusText.Text = "请用米家 App 扫一扫";

            await hub.Api.CompleteQrLoginAsync(session, token);
            StatusText.Text = "登录成功，正在读取设备…";
            GoToShell();
        }
        catch (OperationCanceledException)
        {
            // 页面已经离开，什么都不用做
        }
        catch (Exception ex)
        {
            QrSpinner.IsActive = false;
            StatusText.Text = $"登录失败：{ex.Message}";
            RetryButton.Visibility = Visibility.Visible;
        }
    }

    private void GoToShell()
    {
        // 登录页挂在主窗口的根 Frame 上，登录成功后整页换成主壳
        App.Current.Window.RootFrameHost.Navigate(typeof(ShellPage));
    }

    private async void OnRetryClick(object sender, RoutedEventArgs e) => await StartAsync();

    /// <summary>不登录米家账号也能用设备互联：直接进主壳并停在「概览」。</summary>
    private void OnSkipLoginClick(object sender, RoutedEventArgs e)
    {
        App.Current.StartOnInterconnect = true;
        App.Current.Window.RootFrameHost.Navigate(typeof(ShellPage));
    }
}
