using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 设置页「小米互传」分区：到达提醒的落盘与接收文件的保存目录。
/// </summary>
/// <remarks>
/// 保存目录的写入链路交给 <see cref="TransferSettingsService"/>（本地设置 + <c>setFeatureSetting</c>），
/// 与互传页共用一份实现，避免两处各写一遍导致只改到一半。
/// 接收范围目前只有本地偏好、原生没有对应接口，因此不在界面上给开关（不给看起来能用的假选项）。
/// </remarks>
public sealed class TransferSettingsViewModel : ObservableObject
{
    private readonly TransferSettingsService _transfers = AppServices.Transfers;
    private string _status = string.Empty;

    /// <summary>接收文件的保存目录（未指定时是下载目录）。</summary>
    public string SaveDirectoryText => _transfers.SaveDirectoryText;

    /// <summary>这一分区最近一次写入的反馈。</summary>
    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    /// <summary>保存新的接收目录。</summary>
    public async Task SetSaveDirectoryAsync(string path)
    {
        var (_, message) = await _transfers.SetSaveDirectoryAsync(path).ConfigureAwait(true);
        OnPropertyChanged(nameof(SaveDirectoryText));
        Status = message;
    }
}
