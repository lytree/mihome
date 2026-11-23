using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace MiHome.Desktop.Services;

/// <summary>剪贴板历史窗的打开结果。</summary>
internal enum ClipboardWindowOpenResult
{
    /// <summary>窗口进程已在运行，已通过事件让它显示。</summary>
    Opened,

    /// <summary>先拉起了 <c>XiaomiClipboard.exe</c>，再让它显示。</summary>
    Started,

    /// <summary>没找到小米电脑管家的 <c>XiaomiClipboard.exe</c>。</summary>
    NotInstalled,

    /// <summary>进程起来了但没在超时内响应显示事件。</summary>
    NotResponding,
}

/// <summary>
/// 唤起小米电脑管家自带的剪贴板历史窗（<c>XiaomiClipboard.exe</c>）。
/// </summary>
/// <remarks>
/// 与官方 <c>App.OpenClipboardWindowAsync</c> 同一套做法：先给
/// <c>XiaomiPCManager2_ShowClipboardWindow</c> 事件发信号让已在跑的窗口显示，
/// 进程不在时按 <c>--hidden --show-tray=false</c> 拉起，再轮询事件（官方 3 秒 / 100ms）。
/// 历史条目、缩略图与「12 小时后自动删除」都由这个官方组件自己维护，本应用只负责唤起。
/// </remarks>
internal static class OfficialClipboardWindow
{
    private const string ProcessName = "XiaomiClipboard";
    private const string ShowEventName = "XiaomiPCManager2_ShowClipboardWindow";
    private const string ProductRoot = @"C:\Program Files\MI\XiaomiPCManager";

    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>打开剪贴板历史窗；调用线程需要有消息泵的等待（内部用 Task.Delay）。</summary>
    public static async Task<ClipboardWindowOpenResult> OpenAsync(CancellationToken cancellationToken = default)
    {
        if (TrySignal())
        {
            AppLog.Write("剪贴板历史：已通过事件唤起现有进程");
            return ClipboardWindowOpenResult.Opened;
        }

        var executable = Locate();
        if (executable is null)
        {
            AppLog.Warn("剪贴板历史：未找到 XiaomiClipboard.exe");
            return ClipboardWindowOpenResult.NotInstalled;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(executable)
            {
                Arguments = "--hidden --show-tray=false",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(executable) ?? string.Empty,
            });
            AppLog.InfoWithId("clipboard/window", $"拉起 {executable}", "剪贴板历史");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            AppLog.Warn($"剪贴板历史：启动 XiaomiClipboard.exe 失败：{ex.GetType().Name}: {ex.Message}");
            return ClipboardWindowOpenResult.NotResponding;
        }

        var startedAt = Stopwatch.StartNew();
        while (startedAt.Elapsed < StartupTimeout)
        {
            if (TrySignal())
            {
                AppLog.InfoWithId("clipboard/window", $"启动后 {startedAt.ElapsedMilliseconds}ms 唤起成功", "剪贴板历史");
                return ClipboardWindowOpenResult.Started;
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(true);
        }

        AppLog.Warn("剪贴板历史：等待显示事件超时（3 秒）");
        return ClipboardWindowOpenResult.NotResponding;
    }

    /// <summary>给官方窗口的显示事件发一次信号；事件不存在（进程没跑）时返回 false。</summary>
    private static bool TrySignal()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(ShowEventName, out var handle))
            {
                return false;
            }

            using (handle)
            {
                return handle.Set();
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            AppLog.Warn($"剪贴板历史：打开显示事件失败：{ex.GetType().Name}");
            return false;
        }
    }

    /// <summary>先看当前会话里是否已有 XiaomiClipboard 进程，再扫电脑管家安装目录。</summary>
    private static string? Locate()
    {
        var running = FindRunning();
        if (running is not null)
        {
            return running;
        }

        try
        {
            if (!Directory.Exists(ProductRoot))
            {
                return null;
            }

            return Directory.EnumerateDirectories(ProductRoot)
                .Select(directory => (directory, version: ParseVersion(Path.GetFileName(directory))))
                .OrderByDescending(candidate => candidate.version)
                .Select(candidate => Path.Combine(candidate.directory, ProcessName + ".exe"))
                .FirstOrDefault(File.Exists);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"剪贴板历史：扫描安装目录失败：{ex.Message}");
            return null;
        }
    }

    private static string? FindRunning()
    {
        var sessionId = Process.GetCurrentProcess().SessionId;
        foreach (var process in Process.GetProcessesByName(ProcessName))
        {
            try
            {
                using (process)
                {
                    if (process.HasExited || process.SessionId != sessionId)
                    {
                        continue;
                    }

                    var path = process.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                    {
                        return path;
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                // 读不到 MainModule（权限 / 位数差异）就继续扫安装目录
            }
        }

        return null;
    }

    private static Version ParseVersion(string? name)
        => Version.TryParse(name, out var version) ? version : new Version(0, 0);
}
