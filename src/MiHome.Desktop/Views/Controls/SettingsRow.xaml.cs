using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views.Controls;

/// <summary>
/// 卡片内统一的行式设置项：左侧标题 + 描述，右侧放开关 / 输入框 / 按钮等控件（Action）。
/// ScreenPage、CapabilitiesPage 的设置行共用；行外边距由使用方通过 Margin 控制。
/// </summary>
public sealed partial class SettingsRow : UserControl
{
    public SettingsRow()
    {
        InitializeComponent();
    }

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(SettingsRow), new PropertyMetadata(string.Empty));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description), typeof(string), typeof(SettingsRow), new PropertyMetadata(string.Empty));

    /// <summary>可为空；空时描述行不占位。</summary>
    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public static readonly DependencyProperty DescriptionVisibilityProperty = DependencyProperty.Register(
        nameof(DescriptionVisibility), typeof(Visibility), typeof(SettingsRow),
        new PropertyMetadata(Visibility.Visible));

    /// <summary>想让描述行整行收起（含边距）时置 Collapsed。</summary>
    public Visibility DescriptionVisibility
    {
        get => (Visibility)GetValue(DescriptionVisibilityProperty);
        set => SetValue(DescriptionVisibilityProperty, value);
    }

    public static readonly DependencyProperty ActionProperty = DependencyProperty.Register(
        nameof(Action), typeof(object), typeof(SettingsRow), new PropertyMetadata(null));

    /// <summary>右侧控件（ToggleSwitch / TextBox / 按钮组…）。</summary>
    public object Action
    {
        get => GetValue(ActionProperty);
        set => SetValue(ActionProperty, value);
    }
}
