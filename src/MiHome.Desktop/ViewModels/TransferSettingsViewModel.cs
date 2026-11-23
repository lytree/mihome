using System.Collections.ObjectModel;
using System.IO;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.ViewModels;

/// <summary>保存位置下拉里的一行：常用文件夹，或末尾的「选择其他目录…」。</summary>
public sealed class TransferDirectoryOption
{
    public required string DisplayName { get; init; }

    public required string Path { get; init; }

    /// <summary>「选择其他目录…」这一项（Path 为空，由界面弹目录选择器）。</summary>
    public bool IsPicker { get; init; }

    /// <summary>自绘 ComboBox 模板下选择框可能直接取 ToString，这里给出可读文本。</summary>
    public override string ToString() => DisplayName;
}

/// <summary>
/// 设置页「小米互传」分区：接收范围（只读本机偏好）、接收文件的保存位置与到达提醒。
/// </summary>
/// <remarks>
/// 保存目录的写入链路交给 <see cref="TransferSettingsService"/>（本地设置 + <c>setFeatureSetting</c>），
/// 与互传页共用一份实现，避免两处各写一遍导致只改到一半。
/// 接收范围仍然没有原生接口：按截图给了下拉，但置灰并写明「只存本机偏好」，
/// 不给看起来能用的假选项（2026-11-19 结论，见 docs/hyperconnect/16-xpm-desktop-shell.md）。
/// </remarks>
public sealed class TransferSettingsViewModel : ObservableObject
{
    private readonly TransferSettingsService _transfers = AppServices.Transfers;
    private string _status = string.Empty;
    private TransferDirectoryOption? _selectedSaveDirectory;

    public TransferSettingsViewModel() => ReloadSaveDirectoryOptions();

    /// <summary>接收文件的保存目录（未指定时是下载目录）。</summary>
    public string SaveDirectoryText => _transfers.SaveDirectoryText;

    /// <summary>保存位置下拉的候选项：下载 / 桌面 / 文档 / 当前自定义目录 + 「选择其他目录…」。</summary>
    public ObservableCollection<TransferDirectoryOption> SaveDirectoryOptions { get; } = [];

    /// <summary>当前选中的保存位置。</summary>
    public TransferDirectoryOption? SelectedSaveDirectory
    {
        get => _selectedSaveDirectory;
        set => SetProperty(ref _selectedSaveDirectory, value);
    }

    /// <summary>接收范围：0 仅同账号设备 / 1 附近所有设备（只有本机偏好）。</summary>
    public int ReceiveScopeIndex => _transfers.ReceiveScopeIndex;

    /// <summary>宿主没有接收范围接口，下拉只读。</summary>
    public bool CanChangeReceiveScope => false;

    /// <summary>置灰原因（界面副标题）。</summary>
    public string ReceiveScopeCaption
        => "当前版本的小米电脑管家未提供接收范围接口：此项只保存在本机偏好，不会改变宿主的被发现状态。";

    /// <summary>这一分区最近一次写入的反馈。</summary>
    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    /// <summary>小米互传到达 / 完成提醒（SettingsService 的 NotifyOnTransfer）。</summary>
    public bool NotifyOnTransfer
    {
        get => AppServices.Settings.NotifyOnTransfer;
        set
        {
            if (AppServices.Settings.NotifyOnTransfer == value)
            {
                return;
            }

            AppServices.Settings.NotifyOnTransfer = value;
            App.Current.Notify(value ? "已开启互传通知" : "已关闭互传通知");
        }
    }

    /// <summary>重建保存位置候选，并把选中项指回当前生效目录。</summary>
    public void ReloadSaveDirectoryOptions()
    {
        var current = _transfers.SaveDirectoryText;
        var candidates = new List<TransferDirectoryOption>();

        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)
                || candidates.Any(option => string.Equals(option.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            candidates.Add(new TransferDirectoryOption { DisplayName = path, Path = path });
        }

        Add(KnownFolder(Environment.SpecialFolder.UserProfile, "Downloads"));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        Add(current);

        SaveDirectoryOptions.Clear();
        foreach (var candidate in candidates)
        {
            SaveDirectoryOptions.Add(candidate);
        }

        SaveDirectoryOptions.Add(new TransferDirectoryOption
        {
            DisplayName = "选择其他目录…",
            Path = string.Empty,
            IsPicker = true,
        });

        SelectedSaveDirectory = SaveDirectoryOptions.FirstOrDefault(option =>
            string.Equals(option.Path, current, StringComparison.OrdinalIgnoreCase));
        OnPropertyChanged(nameof(SaveDirectoryText));
    }

    /// <summary>保存新的接收目录。</summary>
    public async Task SetSaveDirectoryAsync(string path)
    {
        var (_, message) = await _transfers.SetSaveDirectoryAsync(path).ConfigureAwait(true);
        Status = message;
        ReloadSaveDirectoryOptions();
    }

    private static string KnownFolder(Environment.SpecialFolder root, string child)
        => Path.Combine(Environment.GetFolderPath(root), child);
}
