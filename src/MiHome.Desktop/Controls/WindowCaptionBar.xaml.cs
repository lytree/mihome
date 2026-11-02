using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MiHome.Desktop.Controls;

/// <summary>
/// 自绘标题栏：品牌标记 + 标题 + 登录头像 + 最小化 / 最大化 / 关闭三枚按钮。
///
/// 只负责外观与点击意图，窗口动作由 <see cref="MainWindow"/> 决定；
/// 拖动、双击最大化、贴边吸附、右键系统菜单由 <c>WindowChrome</c> 的命中测试交给系统处理，
/// 所以这里不需要任何指针捕获代码。
/// </summary>
public sealed partial class WindowCaptionBar : UserControl
{
    private bool _isMaximized;
    private bool _signedIn;
    private string? _avatarPath;
    private string? _nickName;

    /// <summary>创建标题栏。</summary>
    public WindowCaptionBar()
    {
        InitializeComponent();
    }

    /// <summary>点击最小化。</summary>
    public event EventHandler? MinimizeRequested;

    /// <summary>点击最大化 / 还原。</summary>
    public event EventHandler? MaximizeRestoreRequested;

    /// <summary>点击关闭。</summary>
    public event EventHandler? CloseRequested;

    /// <summary>未登录时点击登录状态（去扫码登录）。</summary>
    public event EventHandler? LoginStatusRequested;

    /// <summary>账号面板里点「账号设置」。</summary>
    public event EventHandler? AccountSettingsRequested;

    /// <summary>账号面板里点「退出登录」。</summary>
    public event EventHandler? SignOutRequested;

    /// <summary>标题文本。</summary>
    public string Title
    {
        get => TitleText.Text;
        set => TitleText.Text = value;
    }

    /// <summary>右侧按钮容器（窗口命中测试用它把按钮区从拖动区里排除）。</summary>
    public FrameworkElement ButtonZone => ButtonPanel;

    /// <summary>是否处于最大化（决定按钮图标与提示文案）。</summary>
    public bool IsMaximized
    {
        get => _isMaximized;
        set
        {
            if (_isMaximized == value)
            {
                return;
            }

            _isMaximized = value;
            MaximizeGlyph.Glyph = value ? "\uE923" : "\uE922";
            var text = value ? "还原" : "最大化";
            ToolTipService.SetToolTip(MaximizeButton, text);
            AutomationProperties.SetName(MaximizeButton, text);
        }
    }

    /// <summary>刷新登录状态指示（头像 / 文案 / 提示）。</summary>
    /// <param name="signedIn">米家凭据是否可用。</param>
    /// <param name="hint">悬停提示；为空时按登录态给默认文案。</param>
    /// <param name="nickName">账号昵称；已登录时用作胶囊文案。</param>
    /// <param name="avatarPath">本地头像文件路径；为空或文件不存在时回退昵称首字。</param>
    public void SetLoginStatus(bool signedIn, string? hint = null, string? nickName = null, string? avatarPath = null)
    {
        _signedIn = signedIn;
        _nickName = nickName;
        _avatarPath = avatarPath;

        var initial = FirstLetter(nickName);
        var hasAvatar = signedIn && !string.IsNullOrEmpty(avatarPath) && File.Exists(avatarPath);

        LoginStatusText.Text = signedIn
            ? (string.IsNullOrWhiteSpace(nickName) ? "已登录" : nickName!)
            : "未登录";

        // 已登录时标题栏只留圆形头像（对照电脑管家右上角）；昵称放在账号面板里
        LoginStatusText.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;

        SignedOutDot.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
        AvatarFallback.Visibility = signedIn && !hasAvatar ? Visibility.Visible : Visibility.Collapsed;
        AvatarInitial.Visibility = signedIn && !hasAvatar ? Visibility.Visible : Visibility.Collapsed;
        AvatarInitial.Text = initial;
        AvatarRing.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        AvatarBrush.ImageSource = hasAvatar ? LoadBitmap(avatarPath!) : null;

        var text = hint is { Length: > 0 }
            ? hint
            : signedIn ? "米家账号已登录，点击打开账号面板" : "米家账号未登录，点击扫码登录";
        ToolTipService.SetToolTip(LoginStatusButton, text);
        AutomationProperties.SetName(LoginStatusButton, $"米家登录状态：{LoginStatusText.Text}");

        UpdateFlyout(initial, hasAvatar, avatarPath);
    }

    /// <summary>账号面板里的资料与按钮状态（未登录时面板不会弹出，这里只做兜底填充）。</summary>
    private void UpdateFlyout(string initial, bool hasAvatar, string? avatarPath)
    {
        FlyoutName.Text = string.IsNullOrWhiteSpace(_nickName) ? "米家账号" : _nickName;
        FlyoutAccount.Text = _signedIn ? "小米账号" : "未登录";
        FlyoutInitial.Text = initial;
        FlyoutAvatarBrush.ImageSource = hasAvatar ? LoadBitmap(avatarPath!) : null;
    }

    /// <summary>补一条账号标识（形如「ID …1234」）到面板副标题。</summary>
    public void SetAccountDetail(string? detail)
    {
        if (!_signedIn)
        {
            return;
        }

        FlyoutAccount.Text = string.IsNullOrWhiteSpace(detail) ? "小米账号" : detail;
    }

    private static BitmapImage? LoadBitmap(string path)
    {
        try
        {
            return new BitmapImage(new Uri(Path.GetFullPath(path), UriKind.Absolute));
        }
        catch (Exception)
        {
            // 头像坏了不该让标题栏崩，回退首字
            return null;
        }
    }

    /// <summary>昵称首字（中文取第一个字，英文取首字母大写）；没有昵称时用「米」。</summary>
    private static string FirstLetter(string? nickName)
    {
        if (string.IsNullOrWhiteSpace(nickName))
        {
            return "米";
        }

        var text = nickName.Trim();
        var first = char.ToUpperInvariant(text[0]);
        return first.ToString();
    }

    private void OnLoginStatusClick(object sender, RoutedEventArgs e)
    {
        if (!_signedIn)
        {
            // 未登录：直接走扫码，不弹空面板
            LoginStatusRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        AccountFlyout.ShowAt(LoginStatusButton);
    }

    private void OnAccountSettingsClick(object sender, RoutedEventArgs e)
    {
        AccountFlyout.Hide();
        AccountSettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnSignOutClick(object sender, RoutedEventArgs e)
    {
        AccountFlyout.Hide();
        SignOutRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => MinimizeRequested?.Invoke(this, EventArgs.Empty);

    private void OnMaximizeClick(object sender, RoutedEventArgs e) => MaximizeRestoreRequested?.Invoke(this, EventArgs.Empty);

    private void OnCloseClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
}
