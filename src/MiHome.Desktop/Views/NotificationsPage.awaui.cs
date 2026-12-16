using AwAUI.Svg;
using AwAUI.UI;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.Views;

/// <summary>「通知」页：应用内通知中心（互传 / 设备 / 系统）。</summary>
/// <remarks>
/// 进入页面即全部标为已读，所以「已读 / 未读」样式主要给页面打开期间新到的记录用。
/// 集合本身是常驻的 <see cref="NotificationCenter.Entries"/>，这里只订阅 <c>Changed</c> 维护空态。
/// </remarks>
public partial class NotificationsPage : Component, IRefreshablePage
{
    private readonly State<int> _rev = new(0);
    private bool _loaded;

    /// <summary>应用内通知中心。</summary>
    public NotificationCenter Center => App.Current.NotificationCenter;

    /// <inheritdoc />
    public string PageTag => "notifications";

    protected override void OnMount()
    {
        Center.Changed += OnCenterChanged;
        UiTheme.Changed += OnThemeChanged;
        if (!_loaded)
        {
            _loaded = true;
            Refresh();
        }
    }

    protected override void OnUnmount() => Detach();

    /// <inheritdoc />
    public void Refresh()
    {
        Center.MarkAllRead();
        _rev.Value++;
    }

    /// <inheritdoc />
    public void Detach()
    {
        Center.Changed -= OnCenterChanged;
        UiTheme.Changed -= OnThemeChanged;
    }

    private void OnCenterChanged() => _rev.Value++;

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        IconLoader.ClearCache();
        _rev.Value++;
    }

    private static SvgDocument? CategoryIcon(string category) => IconLoader.Load(category switch
    {
        NotificationCategory.Transfer => "btnicon/midrop_normal",
        NotificationCategory.Device => "btnicon/deviceCenterLogo",
        _ => "btnicon/warning_blue",
    });

    private void OnEntryClick(NotificationEntry entry) => Center.MarkRead(entry);

    private void MarkEntryRead(NotificationEntry entry) => Center.MarkRead(entry);

    private void OnMarkAllReadClick() => Center.MarkAllRead();

    private void OnClearClick() => Center.Clear();
}
