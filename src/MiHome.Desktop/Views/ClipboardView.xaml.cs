using System.Windows;
using System.Windows.Controls;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>跨设备剪贴板子页：展示当前剪贴板内容，并在本页维护同步开关、快捷键与托盘状态。</summary>
/// <remarks>
/// 内容预览走 <see cref="ClipboardContentReader"/>：只读当前内容，不监听、不留历史、不落盘；
/// 页面打开期间每 2 秒回读一次，手机复制的内容由小米电脑管家写进本机剪贴板后能自动出现。
/// 开关与回读结果仍来自 <see cref="ClipboardSyncService"/>，开关 / 快捷键 / 托盘设置就在本页维护。
/// 既是控制中心的子页，也是主窗口的独立导航页（<see cref="IRefreshablePage"/>）。
/// </remarks>
public sealed partial class ClipboardView : UserControl, IRefreshablePage
{
    /// <summary>剪贴板内容轮询：只在本页打开时跑，卸载即停。</summary>
    private readonly DispatcherQueueTimer _contentTimer;

    private ClipboardContentPreview _lastPreview = new("empty", string.Empty, string.Empty, false);

    /// <summary>剪贴板历史窗打开中（避免连点拉起多个进程）。</summary>
    private bool _openingClipboardWindow;

    private int _historyStatusVersion;

    public ClipboardView()
    {
        InitializeComponent();
        ViewModel = new CapabilitiesViewModel();
        DataContext = ViewModel;

        _contentTimer = AppServices.Dispatcher!.CreateTimer();
        _contentTimer.Interval = TimeSpan.FromSeconds(2);
        _contentTimer.IsRepeating = true;
        _contentTimer.Tick += (_, _) => RefreshContent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>剪贴板 ViewModel（开关、快捷键、托盘回读与设置都在这里）。</summary>
    public CapabilitiesViewModel ViewModel { get; }

    /// <inheritdoc />
    public string PageTag => "clipboard";

    /// <inheritdoc />
    public void Refresh()
    {
        _ = RefreshAsync();
        RefreshContent();
    }

    /// <inheritdoc />
    public void Detach() => ViewModel.Detach();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 主窗口的剪贴板页只保留设置；当前内容预览留在控制中心子页
        var isControlCenter = Window.GetWindow(this) is ControlCenterWindow;
        if (!isControlCenter)
        {
            CurrentClipboardCard.Visibility = Visibility.Collapsed;
            CurrentClipboardCaption.Visibility = Visibility.Collapsed;
        }

        if (isControlCenter)
        {
            RefreshContent();
            _contentTimer.Start();
        }

        _ = RefreshAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        // 视图每次切页都会重建，服务是单例，不摘订阅会一直累积处理器
        _contentTimer.Stop();
        ViewModel.Detach();
    }

    private async Task RefreshAsync()
    {
        try
        {
            await ViewModel.RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"刷新跨设备剪贴板状态失败：{ex.Message}");
        }
    }

    /// <summary>回读当前剪贴板内容；内容没变就不动控件，避免每 2 秒重排一次文本。</summary>
    private void RefreshContent()
    {
        var preview = ClipboardContentReader.Read(6);
        if (preview == _lastPreview)
        {
            return;
        }

        _lastPreview = preview;
        ClipboardImage.Source = preview.Image;
        ClipboardImage.Visibility = preview.Image is null ? Visibility.Collapsed : Visibility.Visible;
        ClipboardContentText.Visibility = preview.Image is null ? Visibility.Visible : Visibility.Collapsed;
        ClipboardContentText.Text = preview.Text;
        ClipboardContentText.SetResourceReference(
            TextBlock.ForegroundProperty,
            preview.HasContent ? "TextPrimaryBrush" : "TextSecondaryBrush");
        ClipboardMetaText.Text = preview.Meta;
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => Refresh();

    /// <summary>打开官方剪贴板历史窗（XiaomiClipboard.exe），历史与缩略图都由官方组件维护。</summary>
    private async void OnOpenClipboardHistoryClick(object sender, RoutedEventArgs e)
    {
        if (_openingClipboardWindow)
        {
            return;
        }

        _openingClipboardWindow = true;
        try
        {
            var result = await OfficialClipboardWindow.OpenAsync().ConfigureAwait(true);
            ShowHistoryStatus(result switch
            {
                ClipboardWindowOpenResult.Opened or ClipboardWindowOpenResult.Started
                    => "已打开剪贴板历史窗口。",
                ClipboardWindowOpenResult.NotInstalled
                    => "未找到 XiaomiClipboard.exe：小米电脑管家未安装或缺少剪贴板组件。",
                _ => "剪贴板窗口没有响应，请确认小米电脑管家运行正常后重试。",
            });
        }
        catch (OperationCanceledException)
        {
            // 页面提前关闭，忽略
        }
        catch (Exception ex)
        {
            AppLog.Warn($"打开剪贴板历史失败：{ex.GetType().Name}: {ex.Message}");
            ShowHistoryStatus($"打开剪贴板历史失败：{ex.Message}");
        }
        finally
        {
            _openingClipboardWindow = false;
        }
    }

    /// <summary>在页头下面短暂显示一次结果，6 秒后自动收起。</summary>
    private void ShowHistoryStatus(string text)
    {
        var version = ++_historyStatusVersion;
        ClipboardHistoryStatusText.Text = text;
        ClipboardHistoryStatusText.Visibility = Visibility.Visible;
        _ = HideHistoryStatusAsync(version);
    }

    private async Task HideHistoryStatusAsync(int version)
    {
        await Task.Delay(TimeSpan.FromSeconds(6));
        if (version == _historyStatusVersion)
        {
            ClipboardHistoryStatusText.Visibility = Visibility.Collapsed;
        }
    }
}
