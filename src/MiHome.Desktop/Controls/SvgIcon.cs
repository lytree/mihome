using System.Windows;
using System.Windows.Media;
using MiHome.Desktop.Services;
using SharpVectors.Converters;

namespace MiHome.Desktop.Controls;

/// <summary>
/// 一个 SVG 图标：<c>&lt;controls:SvgIcon Icon="btnicon/Ring" Width="20" Height="20"/&gt;</c>。
/// </summary>
/// <remarks>
/// 直接继承 SharpVectors 的 <see cref="SvgViewbox"/>，省掉一层自定义模板；
/// 主题切换时要换 Light / Dark 两套文件，因此用弱引用登记自己，
/// 由 <see cref="ThemeService.ThemeChanged"/> 统一通知重载（避免静态事件把页面钉住不放）。
/// </remarks>
public sealed class SvgIcon : SvgViewbox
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
    /// 只碰 <see cref="SvgViewbox.Source"/>，**不要在这里写 <see cref="UIElement.Visibility"/>**：
    /// XAML 上很多图标把 Visibility 绑到 VM 的显隐属性（例如概览页设备大图的兜底徽标
    /// 绑 <c>ShowGenericHero</c>），而 SetValue 会顶掉那条绑定 —— 一旦主题切换或 Icon 变更触发
    /// 重新加载，图标就会被硬置为 Visible 并永久压在产品图上面。
    /// 取不到图时 Source = null 本身就不会绘制，不需要额外的可见性开关。
    /// </remarks>
    private void Reload()
    {
        var path = IconLoader.Resolve(Icon);
        if (path is null)
        {
            Source = null;
            return;
        }

        try
        {
            Source = new Uri(path, UriKind.Absolute);
        }
        catch (Exception ex)
        {
            // 单个图标解析失败不能拖垮整棵可视化树（SvgViewbox 会把解析异常原样抛出来）：
            // 记一条日志并清空 Source（不绘制），其余界面照常显示。
            AppLog.Warn($"图标加载失败（{Icon}）：{ex.Message}");
            Source = null;
        }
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
