using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>小米互传子页：发送（选择文件）、接收确认、进行中的任务与失败记录。</summary>
/// <remarks>
/// 目标设备、进度、待确认请求全部来自 <see cref="TransfersViewModel"/>；
/// 本类只负责取文件路径、把路径交给 ViewModel，以及在卸载时摘掉订阅并停掉轮询。
/// </remarks>
public sealed partial class TransfersView : UserControl
{
    /// <summary>创建互传页。</summary>
    public TransfersView()
    {
        InitializeComponent();
        ViewModel = new TransfersViewModel();
        DataContext = ViewModel;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>互传 ViewModel。</summary>
    public TransfersViewModel ViewModel { get; }

    private void OnLoaded(object sender, RoutedEventArgs e) => _ = ViewModel.RefreshAsync();

    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.Detach();

    private void OnRefreshClick(object sender, RoutedEventArgs e) => _ = ViewModel.RefreshAsync();

    /// <summary>系统文件选择器 → <see cref="TransfersViewModel.SendFilesAsync"/>（校验与提示都在 VM 里）。</summary>
    private async void OnPickFilesClick(object sender, RoutedEventArgs e)
    {
        // 控制中心浮层在失焦时会自动收起：选择器抢走激活前先压住，选完再恢复。
        var popup = Window.GetWindow(this) as ControlCenterWindow;
        popup?.SuppressAutoHide();
        try
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择要发送的文件",
                Multiselect = true,
                CheckFileExists = true,
                Filter = "所有文件 (*.*)|*.*",
            };

            var owner = Window.GetWindow(this);
            var accepted = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
            if (accepted != true)
            {
                return;
            }

            await ViewModel.SendFilesAsync(dialog.FileNames);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            ViewModel.ReportError(ex);
        }
        finally
        {
            popup?.ResumeAutoHide();
        }
    }
}
