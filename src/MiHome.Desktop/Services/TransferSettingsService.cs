using MiHome.Interconnect;
using MiHome.Interconnect.Client;

namespace MiHome.Desktop.Services;

/// <summary>
/// 小米互传的设置项：接收范围（本地偏好）与接收文件保存目录（本地 + <c>setFeatureSetting</c>）。
/// </summary>
/// <remarks>
/// 设置页与互传页共用这一份：保存目录要先落本机设置、再交给原生宿主，
/// 两处各写一遍容易只改到一半（界面显示新目录、原生还落在旧目录）。
/// </remarks>
public sealed class TransferSettingsService
{
    /// <summary>原生设置键：接收文件的保存目录。</summary>
    private const string SaveDirectorySettingKey = "fileTransferSaveDirectory";

    private readonly InterconnectSession _session;
    private readonly SettingsService _settings;

    public TransferSettingsService(InterconnectSession session, SettingsService settings)
    {
        _session = session;
        _settings = settings;
    }

    /// <summary>接收范围：0 仅同账号设备 / 1 附近所有设备（本地偏好）。</summary>
    public int ReceiveScopeIndex
    {
        get => _settings.TransferReceiveScope == "allDevices" ? 1 : 0;
        set => _settings.TransferReceiveScope = value == 1 ? "allDevices" : "sameAccount";
    }

    /// <summary>接收文件的保存目录（未指定时是下载目录）。</summary>
    public string SaveDirectoryText => _settings.EffectiveTransferSaveDirectory;

    /// <summary>保存接收目录：先落本地设置，再下发给原生宿主（未连接时只保存本机）。</summary>
    public async Task<(bool Saved, string Message)> SetSaveDirectoryAsync(string path)
    {
        _settings.TransferSaveDirectory = path;

        var client = _session.Client;
        if (client is null)
        {
            return (false, "尚未连接小米电脑管家，接收目录只保存在本机设置");
        }

        try
        {
            var receipt = await client.SetFeatureSettingAsync(SaveDirectorySettingKey, path).ConfigureAwait(true);
            return receipt.Accepted
                ? (true, $"接收目录已保存：{path}")
                : (false, $"接收目录未保存：{receipt.Reason ?? "原生未受理"}");
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            return (false, ex.Message);
        }
    }
}
