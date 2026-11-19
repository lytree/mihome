using System.Windows;
using System.Windows.Threading;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.Views;

/// <summary>
/// 托盘控制中心：328×568 的亚克力浮层，托盘右键 / 标题栏按钮都能打开。
/// </summary>
/// <remarks>
/// 布局照小米电脑管家的控制中心：账号头 + 设备图标行 + 四项功能宫格，
/// 点任一功能在同一个窗口里切到子页（左上角出现返回按钮），点窗口外自动收起。
/// </remarks>
public sealed partial class ControlCenterWindow : Window
{
    private readonly Stack<string> _history = new();
    private bool _suppressHide;
    private IDisposable? _navigation;
    private InterconnectHomeView? _home;

    /// <summary>创建控制中心浮层。</summary>
    public ControlCenterWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => ShowHome();
        Closed += (_, _) =>
        {
            _navigation?.Dispose();
            _navigation = null;
        };

        // 浮层只是隐藏不是关闭：隐藏时必须把 InterconnectHost 注册摘掉，
        // 否则它会一直压在栈顶，主窗口里的 Open 全部被转发进看不见的浮层。
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is false)
            {
                _navigation?.Dispose();
                _navigation = null;
            }
        };
    }

    /// <summary>贴托盘图标弹出：主屏右下角、任务栏之上；已经显示时只切回前台。</summary>
    public void ShowNearTray()
    {
        AttachHost();

        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 12;
        Top = area.Bottom - Height - 12;

        // 主题可能在运行中切过，每次弹出按当前深浅色重刷一遍 DWM 底板
        WindowBackdrop.Apply(this, ThemeService.IsDark);

        Show();
        Activate();
        Focus();
    }

    /// <inheritdoc />
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowBackdrop.Apply(this, ThemeService.IsDark);
    }

    private void ShowHome()
    {
        _history.Clear();
        BackButton.Visibility = Visibility.Collapsed;
        TitleText.Text = "控制中心";
        AttachHost();
        _home = (InterconnectHomeView)InterconnectViews.CreateOverview();
        Host.Content = _home;
    }

    private void AttachHost()
    {
        if (_navigation is null)
        {
            _navigation = InterconnectHost.Attach(OpenSub, GoHome);
        }
    }

    /// <summary>切到子页（互传 / 妙享桌面 / 设备互联 / 剪贴板 / 运行环境 / 设备详情）。</summary>
    private void OpenSub(string tag)
    {
        // 设备详情沿用首页的选中设备；首页 VM 在换页时会被摘掉订阅，这里给详情一份新 VM。
        var view = tag == "detail" && _home is not null
            ? InterconnectViews.CreateDetail(new ViewModels.DevicesViewModel(), _home.ViewModel.SelectedDevice)
            : InterconnectViews.CreateSub(tag);
        if (view is null)
        {
            return;
        }

        _history.Push(TitleText.Text);
        BackButton.Visibility = Visibility.Visible;
        TitleText.Text = tag switch
        {
            "transfers" => "小米互传",
            "screen" => "妙享桌面",
            "devices" => "设备互联",
            "clipboard" => "跨设备剪贴板",
            "environment" => "运行环境",
            "detail" => "设备详情",
            _ => "控制中心",
        };

        Host.Content = view;
    }

    private void GoHome()
    {
        if (_history.Count == 0)
        {
            ShowHome();
            return;
        }

        var title = _history.Pop();
        TitleText.Text = title;
        BackButton.Visibility = _history.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _home = (InterconnectHomeView)InterconnectViews.CreateOverview();
        Host.Content = _home;
    }

    private void OnBackClick(object sender, RoutedEventArgs e) => GoHome();

    private void OnOpenMainClick(object sender, RoutedEventArgs e)
    {
        Hide();
        App.Current.ShowMainWindow();
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        // 点窗口外收起，但对话框 / 文件选择器抢走激活时不能跟着消失
        if (_suppressHide)
        {
            return;
        }

        // 点托盘图标不算「点窗口外」：那一下要用来切换浮层显隐。
        // 若这里先隐藏，延迟一个双击间隔才到达的单击动作会看到「已隐藏」，于是又把浮层弹回来。
        if (App.Current.Tray?.IsTrayLeftClickInProgress() == true)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (IsActive)
            {
                return;
            }

            Hide();
        }, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>子页要弹对话框 / 系统选择器前调用，避免浮层被抢激活后自动收起。</summary>
    public void SuppressAutoHide() => _suppressHide = true;

    /// <summary>对话框结束后恢复自动收起。</summary>
    public void ResumeAutoHide() => _suppressHide = false;
}
