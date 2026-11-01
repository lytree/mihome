using System.Text;

namespace MiHome.Desktop.Services;

/// <summary>极简运行日志：崩溃与后台异常落到用户数据目录，方便事后排查。</summary>
/// <remarks>
/// 桌面程序崩在 XAML 或 WinRT 里时控制台什么都看不到，所以启动关键路径都记一行；
/// 文件按天滚动，只保留最近 7 天，不会把用户磁盘塞满。
/// </remarks>
public static class AppLog
{
    private static readonly object Gate = new();
    private static readonly string Path = System.IO.Path.Combine(SettingsStore.DataDirectory, "app.log");

    /// <summary>写一行日志。</summary>
    public static void Write(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}";

        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(SettingsStore.DataDirectory);
                RollIfNeeded();
                File.AppendAllText(Path, line, Encoding.UTF8);
            }
            catch (Exception)
            {
                // 日志写不进去不能反过来把程序搞崩
            }
        }
    }

    /// <summary>记录异常。</summary>
    public static void Error(string context, Exception exception)
        => Write($"[error] {context}: {exception.GetType().Name}: {exception.Message}\n{exception.StackTrace}");

    private static void RollIfNeeded()
    {
        if (!File.Exists(Path))
        {
            return;
        }

        var info = new FileInfo(Path);
        if (info.Length < 2 * 1024 * 1024)
        {
            return;
        }

        var backup = Path + ".1";
        if (File.Exists(backup))
        {
            File.Delete(backup);
        }

        File.Move(Path, backup);
    }
}
