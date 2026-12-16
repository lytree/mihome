using AwAUI.UI;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.Views;

/// <summary>
/// 概览互传卡片的拖放区：AwAUI 拖放事件只挂了在元素节点上，
/// .awaui 标记尚未支持 @ondrop 等事件，所以这里用 C# 组件直连属性。
/// </summary>
public sealed class OverviewDropZone : Component
{
    public string ZoneClass { get; set; } = "drop-zone";

    public string Text { get; set; } = string.Empty;

    public string? BlockedText { get; set; }

    public Action<DragEvent>? DragOver { get; set; }

    public Action<DragEvent>? DragLeave { get; set; }

    public Action<DragEvent>? Drop { get; set; }

    public Action? Click { get; set; }

    protected override Node Build()
    {
        var zone = new Div
        {
            Class = ZoneClass,
            OnDragOver = DragOver,
            OnDragLeave = DragLeave,
            OnDrop = Drop,
            OnClick = _ => Click?.Invoke(),
        };
        zone.Children.Add(new Icon(LineIcons.Transfer) { Size = "28px" });
        zone.Children.Add(new Text(Text)
        {
            Style = "font-size:12px;color:var(--text-secondary);text-align:center;line-height:1.5",
        });
        if (!string.IsNullOrWhiteSpace(BlockedText))
        {
            zone.Children.Add(new Text(BlockedText)
            {
                Style = "font-size:11px;color:var(--text-error);text-align:center;line-height:1.5",
            });
        }

        return zone;
    }
}
