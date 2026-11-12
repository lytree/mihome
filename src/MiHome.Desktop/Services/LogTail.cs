using System.Text;

namespace MiHome.Desktop.Services;

/// <summary>一次尾部读取的结果。</summary>
/// <param name="FilePath">实际读的文件（为空表示没找到）。</param>
/// <param name="Lines">文件末尾若干行（不含换行符）。</param>
/// <param name="Truncated">是否只读了尾部一段（前面还有更多内容）。</param>
public sealed record LogTailResult(string? FilePath, IReadOnlyList<string> Lines, bool Truncated)
{
    public static LogTailResult Missing(string? path) => new(path, [], false);
}

/// <summary>
/// 日志尾部读取：从文件末尾按块读，不把几十 MB 的日志整个读进内存。
/// </summary>
/// <remarks>
/// 日志页每几秒刷新一次，全量读取会把 UI 线程拖住（桌面日志单日能到 10 MB，
/// 运行时日志单个 5 MB 且滚动很快）。这里固定最多读最后 512 KB，
/// 并以 <see cref="FileShare.ReadWrite"/> 打开，日志正在写也能读。
/// </remarks>
public static class LogTail
{
    /// <summary>默认显示行数。</summary>
    public const int DefaultMaxLines = 400;

    /// <summary>默认读取上限（字节）。</summary>
    public const int DefaultMaxBytes = 512 * 1024;

    /// <summary>读文件末尾的若干行；文件不存在、被独占或读失败都返回空结果，不抛。</summary>
    public static LogTailResult Read(string? path, int maxLines = DefaultMaxLines, int maxBytes = DefaultMaxBytes)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return LogTailResult.Missing(path);
        }

        var limit = Math.Max(1, maxLines);
        // 太小会把一行切成两半，给一个下限，避免只配到半行
        var window = Math.Max(4096, maxBytes);

        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            var length = stream.Length;
            var start = Math.Max(0, length - window);
            stream.Seek(start, SeekOrigin.Begin);

            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();

            var raw = text.Split('\n');
            var from = 0;

            // 从中间开始时第一行大概率是被切断的半行，直接丢掉
            if (start > 0)
            {
                from = 1;
            }

            var lines = new List<string>(Math.Min(raw.Length, limit));
            for (var index = from; index < raw.Length; index++)
            {
                var line = raw[index].TrimEnd('\r');
                if (index == raw.Length - 1 && line.Length == 0)
                {
                    continue;   // 文件以换行结尾时最后会多出一个空串
                }

                lines.Add(line);
            }

            var truncated = lines.Count > limit;
            if (truncated)
            {
                lines.RemoveRange(0, lines.Count - limit);
            }

            return new LogTailResult(path, lines, truncated || start > 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return LogTailResult.Missing(path);
        }
    }

    /// <summary>取目录下最新的一个匹配文件（按最后写入时间）；目录不存在或没有匹配返回 null。</summary>
    public static string? NewestFile(string? directory, params string[] patterns)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return null;
        }

        try
        {
            var files = new List<FileInfo>();
            foreach (var pattern in patterns)
            {
                files.AddRange(new DirectoryInfo(directory).EnumerateFiles(pattern));
            }

            return files
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Select(file => file.FullName)
                .FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
