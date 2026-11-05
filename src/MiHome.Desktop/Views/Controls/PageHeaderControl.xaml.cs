using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views.Controls;

/// <summary>
/// 互联分区统一的页头：图标块 + 页名 + 状态副标题。
/// ConnectPage / TransfersPage / ScreenPage / CapabilitiesPage 共用，避免四处复制同一段布局。
/// </summary>
public sealed partial class PageHeaderControl : UserControl
{
    public PageHeaderControl()
    {
        InitializeComponent();
    }

    public static readonly DependencyProperty IconGlyphProperty = DependencyProperty.Register(
        nameof(IconGlyph), typeof(string), typeof(PageHeaderControl), new PropertyMetadata(string.Empty));

    /// <summary>Segoe Fluent Icons 字形（如 E71D 对应的转义字符）。</summary>
    public string IconGlyph
    {
        get => (string)GetValue(IconGlyphProperty);
        set => SetValue(IconGlyphProperty, value);
    }

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(PageHeaderControl), new PropertyMetadata(string.Empty));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(
        nameof(Subtitle), typeof(string), typeof(PageHeaderControl), new PropertyMetadata(string.Empty));

    /// <summary>状态行 / 一句话说明，随 VM 实时刷新。</summary>
    public string Subtitle
    {
        get => (string)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }
}
