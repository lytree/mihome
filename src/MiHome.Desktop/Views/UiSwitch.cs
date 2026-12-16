using AwAUI.UI;

namespace MiHome.Desktop.Views;

/// <summary>自绘开关（40×22 胶囊 + 白色圆点），替代 WPF 的 SwitchStyle CheckBox。</summary>
public sealed class UiSwitch : Component
{
    /// <summary>当前是否打开。</summary>
    public bool Checked { get; set; }

    /// <summary>点击切换后回调（传新值）。</summary>
    public Action<bool>? CheckedChanged { get; set; }

    /// <summary>禁用点击。</summary>
    public bool IsEnabled { get; set; } = true;

    protected override Node Build() => new Button
    {
        Class = Checked ? "switch on" : "switch",
        OnClick = _ =>
        {
            if (IsEnabled)
            {
                CheckedChanged?.Invoke(!Checked);
            }
        },
        Children = { new Div { Class = "switch-knob" } },
    };
}
