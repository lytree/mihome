using MiHome.Desktop.ViewModels;
using Windows.Storage.Pickers;

namespace MiHome.Desktop.Views.Controls;

/// <summary>
/// 「选择文件并发送」的共用入口：概览页的小米互传卡片与左侧设备面板的快捷按钮都走这里。
/// <para>
/// 非打包 WinUI3 的文件选择器必须挂到主窗口句柄上（<c>InitializeWithWindow</c>），
/// 目标设备、忙碌校验与回执全部由 <see cref="DevicesViewModel.SendFilesAsync"/> 负责。
/// </para>
/// </summary>
internal static class FileSendPicker
{
    public static async Task PickAndSendAsync(DevicesViewModel? viewModel)
    {
        if (viewModel is null)
        {
            return;
        }

        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                ViewMode = PickerViewMode.List,
            };
            picker.FileTypeFilter.Add("*");

            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Current.WindowHandle);

            var files = await picker.PickMultipleFilesAsync();
            if (files is null || files.Count == 0)
            {
                return;
            }

            await viewModel.SendFilesAsync(files.Select(file => file.Path).ToArray());
        }
        catch (Exception exception)
        {
            viewModel.ReportError(exception);
        }
    }
}
