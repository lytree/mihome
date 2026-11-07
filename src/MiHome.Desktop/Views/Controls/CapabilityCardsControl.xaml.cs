using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views.Controls;

/// <summary>
/// 互联页右侧的能力卡片：当前只启用自行实现的 MiDrop 直连（HTTPS 数据面）。
/// <para>
/// HC 原生「小米互传」卡片（拖放 / 选择文件 / 接受 / 拒绝）暂时禁用：XAML 里整段注释，
/// 对应的事件处理函数也一并停用；恢复时两边一起打开即可。
/// </para>
/// </summary>
public sealed partial class CapabilityCardsControl : UserControl
{
    public CapabilityCardsControl() => InitializeComponent();

    private DevicesViewModel? ViewModel => DataContext as DevicesViewModel;

    // HC 小米互传卡片暂时禁用：
    // OnFileTransferDragOver / OnFileTransferDragLeave / OnFileTransferDrop / OnPickFilesClick
    // 与 XAML 中的 TransferCard 一起注释掉，避免误触发 HC 原生 SendFileTransfer。

    private async void OnMiDropPickFilesClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        try
        {
            var paths = await FileSendPicker.PickPathsAsync();
            if (paths.Length == 0)
            {
                return;
            }

            await viewModel.Transfers.MiDropRegisterSendAsync(paths);
        }
        catch (Exception exception)
        {
            viewModel.ReportError(exception);
        }
    }
}
