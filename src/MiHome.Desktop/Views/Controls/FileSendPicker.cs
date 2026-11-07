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
    /// <summary>弹出多选文件对话框；取消时返回空数组，异常上抛给调用方。</summary>
    public static async Task<string[]> PickPathsAsync()
    {
        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            ViewMode = PickerViewMode.List,
        };
        picker.FileTypeFilter.Add("*");

        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Current.WindowHandle);

        var files = await picker.PickMultipleFilesAsync();
        return files is null || files.Count == 0 ? [] : files.Select(file => file.Path).ToArray();
    }

    public static async Task PickAndSendAsync(DevicesViewModel? viewModel)
    {
        if (viewModel is null)
        {
            return;
        }

        try
        {
            var paths = await PickPathsAsync();
            if (paths.Length == 0)
            {
                return;
            }

            await viewModel.SendFilesAsync(paths);
        }
        catch (Exception exception)
        {
            viewModel.ReportError(exception);
        }
    }
}
