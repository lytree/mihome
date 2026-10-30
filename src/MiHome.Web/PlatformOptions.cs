namespace MiHome.Web;

/// <summary>平台运行参数（命令行 / 环境变量）。</summary>
public sealed class PlatformOptions
{
    /// <summary>凭据文件路径；为 <c>null</c> 时用核心库默认位置。</summary>
    public string? AuthFile { get; init; }

    /// <summary>平台自身的数据目录（自定义配置、自动化规则）；为 <c>null</c> 时与凭据文件同目录。</summary>
    public string? DataDirectory { get; init; }

    /// <summary>监听地址，默认只监听本机回环。</summary>
    public string Listen { get; init; } = "http://127.0.0.1:5080";

    /// <summary>是否装配局域网 miIO 通道。</summary>
    public bool EnableLan { get; init; } = true;

    /// <summary>是否在已有网关证书时装配中枢网关本地通道。</summary>
    public bool EnableCentral { get; init; } = true;

    /// <summary>是否订阅设备推送（云 MQTT / 中枢网关）。</summary>
    public bool EnablePush { get; init; } = true;

    /// <summary>是否定时采样设备数值并保存历史（画趋势图用）。</summary>
    public bool EnableHistory { get; init; } = true;

    /// <summary>历史采样间隔。</summary>
    public TimeSpan HistoryInterval { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>历史保留天数。</summary>
    public int HistoryDays { get; init; } = 7;

    /// <summary>演示模式：使用内置示例设备，不访问米家云。</summary>
    public bool Demo { get; init; }

    /// <summary>访问令牌；为 <c>null</c> 时按监听地址自动决定（对外监听则生成一个）。</summary>
    public string? AuthToken { get; init; }

    /// <summary>强制关闭访问令牌校验（对外监听时相当于把控制台敞开）。</summary>
    public bool DisableAuth { get; init; }

    /// <summary>打开通道调试日志（输出到控制台）。</summary>
    public bool Verbose { get; init; }

    /// <summary>平台数据目录（绝对路径）。</summary>
    public string ResolveDataDirectory()
    {
        if (!string.IsNullOrWhiteSpace(DataDirectory))
        {
            return Path.GetFullPath(DataDirectory!);
        }

        if (!string.IsNullOrWhiteSpace(AuthFile))
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(AuthFile!));
            if (!string.IsNullOrEmpty(directory))
            {
                return directory;
            }
        }

        return OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "mihome")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "mihome");
    }
}
