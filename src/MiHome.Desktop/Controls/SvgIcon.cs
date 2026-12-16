using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.Controls;

/// <summary>
/// 一个 SVG 图标：<c>&lt;controls:SvgIcon Icon="btnicon/Ring" Width="20" Height="20"/&gt;</c>。
/// </summary>
/// <remarks>
/// 继承 <see cref="Image"/>，数据源是构建期生成的 <see cref="DrawingImage"/>
/// （<see cref="IconLoader"/> 查 <c>Themes/Icons.generated.xaml</c>），运行时零解析。
/// 主题切换时要换 Light / Dark 两套图标，因此用弱引用登记自己，
/// 由 <see cref="ThemeService.ThemeChanged"/> 统一通知重载（避免静态事件把页面钉住不放）。
/// </remarks>
public sealed class SvgIcon : Image
{
    private static readonly List<WeakReference<SvgIcon>> Tracked = [];
    private static bool _hooked;

    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon),
        typeof(string),
        typeof(SvgIcon),
        new PropertyMetadata(null, OnIconChanged));

    public SvgIcon()
    {
        Stretch = Stretch.Uniform;
        Focusable = false;
        IsHitTestVisible = false;

        Track();
    }

    /// <summary>图标相对名，例如 <c>btnicon/general-more</c>。</summary>
    public string? Icon
    {
        get => (string?)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    private static void OnIconChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        => ((SvgIcon)sender).Reload();

    /// <remarks>
    /// 只碰 <see cref="Image.Source"/>，**不要在这里写 <see cref="UIElement.Visibility"/>**：
    /// XAML 上很多图标把 Visibility 绑到 VM 的显隐属性（例如概览页设备大图的兜底徽标
    /// 绑 <c>ShowGenericHero</c>），而 SetValue 会顶掉那条绑定 —— 一旦主题切换或 Icon 变更触发
    /// 重新加载，图标就会被硬置为 Visible 并永久压在产品图上面。
    /// 取不到图时 Source = null 本身就不会绘制，不需要额外的可见性开关。
    /// </remarks>
    private void Reload()
    {
        Source = IconLoader.Resolve(Icon);
    }

    private void Track()
    {
        lock (Tracked)
        {
            Tracked.Add(new WeakReference<SvgIcon>(this));
            if (_hooked)
            {
                return;
            }

            _hooked = true;
        }

        ThemeService.ThemeChanged += static (_, _) =>
        {
            List<SvgIcon> alive;
            lock (Tracked)
            {
                alive = new List<SvgIcon>(Tracked.Count);
                foreach (var reference in Tracked)
                {
                    if (reference.TryGetTarget(out var icon))
                    {
                        alive.Add(icon);
                    }
                }

                Tracked.RemoveAll(reference => !reference.TryGetTarget(out _));
            }

            foreach (var icon in alive)
            {
                icon.Reload();
            }
        };

        Reload();
    }
}
