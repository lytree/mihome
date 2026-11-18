using System.Windows;

namespace MiHome.Desktop.Views;

/// <summary>
/// 互传取消确认浮窗：复刻官方 <c>MiDropCancelTransferDialog</c>（322×210、圆角 16）。
/// </summary>
/// <remarks>
/// 与官方一致：只有「终止发送 / 终止接收」返回 <c>true</c>，
/// 右上角关闭与「继续发送 / 继续接收」都算放弃取消。
/// </remarks>
public partial class CancelTransferDialog : Window
{
    /// <summary>按传输方向初始化文案（接收方是「取消接收 / 终止接收 / 继续接收」）。</summary>
    public CancelTransferDialog(bool isReceiving)
    {
        InitializeComponent();
        if (!isReceiving)
        {
            return;
        }

        Title = "取消接收";
        DirectionTitle.Text = "取消接收";
        ConfirmButton.Content = "终止接收";
        KeepButton.Content = "继续接收";
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnKeepClick(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnConfirmClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
