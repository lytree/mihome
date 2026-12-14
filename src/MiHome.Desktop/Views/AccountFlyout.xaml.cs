using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using MiHome.Desktop.Services;
using MiHome.Interconnect.PcBusiness;

namespace MiHome.Desktop.Views;

/// <summary>
/// 顶栏账号详情浮层：头像 / 昵称 / 小米ID / 登录状态 + 账号管理、退出登录。
/// </summary>
/// <remarks>
/// 数据与顶栏同源（<c>get_login_info</c>），由 <see cref="Apply"/> 从 <c>MainWindow.RefreshAccountAsync</c>
/// 推进来，不自己打管道 —— 这样弹层和顶栏永远不会显示两份不一致的账号态。
/// <para>
/// 登录 / 退出都走官方宿主的 <c>request_login</c> / <c>request_logout</c>，
/// 成功后抛 <see cref="AccountChanged"/> 让主窗口清缓存重读。
/// </para>
/// </remarks>
public partial class AccountFlyout : UserControl
{
    /// <summary>账号态发生变化（登录成功 / 退出成功），主窗口据此重读账号。</summary>
    public event EventHandler? AccountChanged;

    /// <summary>操作完成后希望收起浮层（例如打开了外部浏览器）。</summary>
    public event EventHandler? CloseRequested;

    private string? _avatarUrl;
    private bool _busy;

    public AccountFlyout()
    {
        InitializeComponent();
    }

    /// <summary>
    /// 刷新显示。参数由主窗口算好：<paramref name="loggedIn"/> 已包含「业务管道失败、
    /// 但互联宿主说已登录」的兜底结论，<paramref name="hostAvailable"/> 用于区分
    /// 「没登录」和「账号服务不可用」。
    /// </summary>
    public void Apply(PcAccountInfo? account, bool loggedIn, string? userId, bool hostAvailable)
    {
        var nickName = loggedIn ? account?.NickName : null;
        var hasNick = !string.IsNullOrWhiteSpace(nickName);

        SignedInPanel.Visibility = loggedIn ? Visibility.Visible : Visibility.Collapsed;
        ActionsPanel.Visibility = loggedIn ? Visibility.Visible : Visibility.Collapsed;
        SignedOutPanel.Visibility = loggedIn ? Visibility.Collapsed : Visibility.Visible;

        if (loggedIn)
        {
            LogoutButton.IsEnabled = hostAvailable;
            LogoutConfirm.Visibility = Visibility.Collapsed;
            NameText.Text = hasNick ? nickName! : "已登录";
            SubText.Text = "已登录";
            UidText.Text = string.IsNullOrWhiteSpace(userId) ? "—" : userId!;
            CopyButton.IsEnabled = !string.IsNullOrWhiteSpace(userId);
            StateText.Text = "已登录";
            AvatarInitial.Text = hasNick ? System.Globalization.StringInfo.GetNextTextElement(nickName!) : "米";
        }
        else
        {
            LoginButton.IsEnabled = hostAvailable && !_busy;
            SignedOutTitle.Text = account is null ? "账号状态未知" : "未登录";
            LoginHint.Text = hostAvailable ? "点击登录小米账号" : "请在运行环境中检查账号服务";
            AvatarInitial.Text = "米";
        }

        UpdateAvatar(loggedIn, account?.AvatarUrl);
    }

    /// <summary>账号变化后清掉本地头像缓存，下次 <see cref="Apply"/> 会重新下载。</summary>
    public void ResetAvatar()
    {
        _avatarUrl = null;
        AvatarBrush.ImageSource = null;
    }

    private void UpdateAvatar(bool loggedIn, string? avatarUrl)
    {
        if (!loggedIn || string.IsNullOrWhiteSpace(avatarUrl))
        {
            AvatarInitial.Visibility = Visibility.Visible;
            AvatarHost.Visibility = Visibility.Collapsed;
            return;
        }

        AvatarInitial.Visibility = Visibility.Collapsed;
        AvatarHost.Visibility = Visibility.Visible;

        if (avatarUrl == _avatarUrl)
        {
            return;
        }

        try
        {
            // 浮层里是 44px 圆，按 2 倍屏给 88
            var image = new BitmapImage();
            image.BeginInit();
            image.DecodePixelWidth = 88;
            image.UriSource = new Uri(avatarUrl!, UriKind.Absolute);
            image.EndInit();

            AvatarBrush.ImageSource = image;
            _avatarUrl = avatarUrl;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException)
        {
            AppLog.Warn($"账号详情头像加载失败：{ex.Message}");
        }
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        var uid = UidText.Text;
        if (string.IsNullOrWhiteSpace(uid) || uid == "—")
        {
            return;
        }

        try
        {
            Clipboard.SetText(uid);
            ShowHint("小米ID 已复制");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // 剪贴板被别的进程占着时 SetText 会抛，重试意义不大
            ShowHint("复制失败，剪贴板正被其他程序占用");
        }
    }

    private void OnManageClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://account.xiaomi.com/") { UseShellExecute = true });
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowHint("打开浏览器失败");
            AppLog.Warn($"打开小米账号页失败：{ex.Message}");
        }
    }

    private void OnLogoutClick(object sender, RoutedEventArgs e)
        => LogoutConfirm.Visibility = LogoutConfirm.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;

    private void OnCancelLogoutClick(object sender, RoutedEventArgs e)
        => LogoutConfirm.Visibility = Visibility.Collapsed;

    private async void OnConfirmLogoutClick(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        ConfirmLogoutButton.IsEnabled = false;
        ShowHint("正在退出登录…");

        try
        {
            var ok = await AppServices.Interconnect.RequestPcLogoutAsync();
            if (ok)
            {
                LogoutConfirm.Visibility = Visibility.Collapsed;
                ShowHint("已退出登录");
                ResetAvatar();
                AccountChanged?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                ShowHint("退出失败：小米电脑管家可能未运行，或账号仍处于登录态");
            }
        }
        finally
        {
            _busy = false;
            ConfirmLogoutButton.IsEnabled = true;
        }
    }

    private async void OnLoginClick(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        LoginButton.IsEnabled = false;
        ShowHint("正在打开小米账号登录窗口，完成登录后会自动刷新…");

        try
        {
            // 官方登录窗（MiUserLogon.exe）关掉或超时才回包，这里最长等 3.5 分钟
            var result = await AppServices.Interconnect.RequestPcLoginAsync();
            if (result?.IsLoggedIn == true)
            {
                ShowHint("登录成功");
                AccountChanged?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                ShowHint(result is null ? "登录窗口已关闭，未完成登录" : "账号仍未登录");
            }
        }
        finally
        {
            _busy = false;
            LoginButton.IsEnabled = true;
        }
    }

    private void ShowHint(string text)
    {
        HintText.Text = text;
        HintText.Visibility = Visibility.Visible;
    }
}
