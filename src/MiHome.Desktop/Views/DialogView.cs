using AwAUI.UI;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.Views;

/// <summary>应用内对话框（AwAUI 手写组件，用于 <see cref="DialogService"/>）。</summary>
public sealed class DialogView : Component
{
    private readonly string _title;
    private readonly string? _message;
    private readonly string? _primaryText;
    private readonly string? _secondaryText;
    private readonly string? _closeText;
    private readonly Action<DialogOutcome> _close;

    public DialogView(
        string title,
        string? message,
        string? primaryText,
        string? secondaryText,
        string? closeText,
        Action<DialogOutcome> close)
    {
        _title = title;
        _message = message;
        _primaryText = primaryText;
        _secondaryText = secondaryText;
        _closeText = closeText;
        _close = close;
    }

    protected override Node Build()
    {
        var header = new Div
        {
            Style = "display:flex;flex-direction:row;align-items:center;justify-content:space-between;margin-bottom:8px",
        };
        header.Children.Add(new Text(_title)
        {
            Style = "font-size:16px;font-weight:600;color:var(--cancel-primary)",
        });
        header.Children.Add(new Button
        {
            Style = "width:24px;height:24px;border-radius:12px;background-color:var(--cancel-close-btn);"
                + "display:flex;flex-direction:row;align-items:center;justify-content:center;color:var(--cancel-close-icon)",
            OnClick = _ => _close(DialogOutcome.Close),
            Children = { new Icon(LineIcons.Close) { Size = "12px" } },
        });

        var footer = new Div
        {
            Style = "display:flex;flex-direction:row;justify-content:flex-end;gap:8px;margin-top:16px",
        };
        foreach (var button in BuildButtons())
        {
            footer.Children.Add(button);
        }

        var root = new Div
        {
            Style = "width:100%;height:100%;display:flex;flex-direction:column;padding:16px;"
                + "background-color:var(--cancel-bg);border-radius:12px;color:var(--text-primary);font-family:MiSans;"
                + UiTheme.CssVariables,
        };
        root.Children.Add(header);
        root.Children.Add(new Text(_message ?? string.Empty)
        {
            Style = "font-size:13px;line-height:1.6;color:var(--cancel-title);white-space:pre-wrap;flex:1;min-height:24px",
        });
        root.Children.Add(footer);
        return root;
    }

    private IEnumerable<Node> BuildButtons()
    {
        if (!string.IsNullOrWhiteSpace(_closeText))
        {
            yield return new Button
            {
                Style = "height:32px;padding:0 14px;border-radius:6px;background-color:var(--cancel-secondary-btn);"
                    + "color:var(--cancel-secondary-fg);font-size:12px",
                OnClick = _ => _close(DialogOutcome.Close),
                Children = { new Text(_closeText) },
            };
        }

        if (!string.IsNullOrWhiteSpace(_secondaryText))
        {
            yield return new Button
            {
                Style = "height:32px;padding:0 14px;border-radius:6px;background-color:var(--cancel-secondary-btn);"
                    + "color:var(--cancel-secondary-fg);font-size:12px",
                OnClick = _ => _close(DialogOutcome.Secondary),
                Children = { new Text(_secondaryText) },
            };
        }

        if (!string.IsNullOrWhiteSpace(_primaryText))
        {
            yield return new Button
            {
                Style = "height:32px;padding:0 14px;border-radius:6px;background-color:var(--cancel-primary-btn);"
                    + "color:var(--cancel-primary-fg);font-size:12px;font-weight:500",
                OnClick = _ => _close(DialogOutcome.Primary),
                Children = { new Text(_primaryText) },
            };
        }
    }
}
