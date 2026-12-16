using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace MiHome.Desktop.Services;

/// <summary>对话框返回值。</summary>
public enum DialogOutcome
{
    /// <summary>没点任何按钮就关掉了（Esc / 右上角关闭）。</summary>
    None,
    /// <summary>主按钮。</summary>
    Primary,
    /// <summary>次按钮。</summary>
    Secondary,
    /// <summary>关闭按钮。</summary>
    Close,
}

/// <summary>
/// 应用内对话框：无边框小窗 + 自绘卡片，按钮组合为 1～3 个。
/// </summary>
public static class DialogService
{
    /// <summary>确认框：主按钮 + 取消。</summary>
    public static async Task<bool> ConfirmAsync(string title, string message, string primaryText = "确定", string? closeText = "取消")
        => await ShowAsync(title, message, primaryText, null, closeText).ConfigureAwait(true) == DialogOutcome.Primary;

    /// <summary>提示框：只有一个「知道了」。</summary>
    public static async Task AlertAsync(string title, string message, string closeText = "知道了")
    {
        _ = await ShowAsync(title, message, null, null, closeText).ConfigureAwait(true);
    }

    /// <summary>弹出对话框并返回点了哪个按钮。</summary>
    public static async Task<DialogOutcome> ShowAsync(
        string title,
        string? message,
        string? primaryText = "确定",
        string? secondaryText = null,
        string? closeText = "取消",
        double width = 440)
    {
        var owner = App.Current.WindowOrNull?.InnerWindow;
        Window? window = null;
        window = new Window(new WindowOptions
        {
            Title = title,
            Size = new Size((float)width, 220),
            MinWidth = width,
            MaxWidth = width,
            Resizable = false,
            ShowInTaskbar = false,
            Decorations = WindowDecorations.None,
            SizeToContent = SizeToContent.Height,
            StartupLocation = WindowStartupLocation.CenterOwner,
        })
        {
            Content = new Views.DialogView(
                title,
                message,
                primaryText,
                secondaryText,
                closeText,
                result => window?.Close(result)),
        };

        if (owner is not null && owner.IsVisible)
        {
            await window.ShowDialogAsync(owner).ConfigureAwait(true);
        }
        else
        {
            var done = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += _ => done.TrySetResult(window.DialogResult);
            window.Opened += w => w.CenterOnScreen();
            window.Show();
            await done.Task.ConfigureAwait(true);
        }

        return window.DialogResult is DialogOutcome outcome ? outcome : DialogOutcome.None;
    }
}
