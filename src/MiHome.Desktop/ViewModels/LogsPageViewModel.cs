using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using Microsoft.UI.Xaml;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 运行日志页：读取 <see cref="AppLog.LogDirectory"/> 里最新的日志文件，按时间倒序展示最近若干条。
/// <para>
/// 只做「看日志」，不接管 Serilog 的写入链路：读文件用共享方式打开，日志仍在写也能读到当前内容。
/// 互传 / 妙享桌面 / 设备切换这类排障场景，先在界面复现一次，再回本页点「刷新」即可看到对应的请求、
/// 回执与失败原因。
/// </para>
/// </summary>
public sealed class LogsPageViewModel : ObservableObject
{
    /// <summary>单次读取的最多行数：按天滚动的文件可能到 10 MB，只取尾部就够排障。</summary>
    private const int MaxLines = 800;

    /// <summary>Serilog 输出模板：<c>2026-11-16 22:21:54.323 [INF] [desktop] 用户退出应用</c>。</summary>
    private static readonly Regex LinePattern = new(
        @"^(?<time>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}) \[(?<level>[A-Z]{3})\] \[(?<module>[^\]]*)\] (?<message>.*)$",
        RegexOptions.Compiled);

    private readonly List<LogEntryItem> _all = [];
    private int _levelFilterIndex;
    private string _keyword = string.Empty;
    private string _statusText = "尚未读取日志";
    private string _sourceText = string.Empty;
    private bool _isBusy;

    public LogsPageViewModel()
    {
        Entries = [];
        RefreshCommand = TrackAsync(LoadAsync, () => !IsBusy, ex => StatusText = $"读取日志失败：{ex.Message}");
        OpenDirectoryCommand = TrackAsync(OpenDirectoryAsync, null, ex => StatusText = $"打开日志目录失败：{ex.Message}");
    }

    /// <summary>当前筛选后的日志条目（最新在前）。</summary>
    public ObservableCollection<LogEntryItem> Entries { get; }

    /// <summary>级别筛选项：全部 / 警告及以上 / 仅错误。</summary>
    public string[] LevelOptions { get; } = ["全部级别", "警告及以上", "仅错误"];

    public ICommand RefreshCommand { get; }

    public ICommand OpenDirectoryCommand { get; }

    /// <summary>日志目录（与设置页「诊断信息」显示的是同一个）。</summary>
    public string LogDirectoryText => AppLog.LogDirectory;

    public bool HasEntries => Entries.Count > 0;

    /// <summary>0 = 全部级别，1 = 警告及以上，2 = 仅错误。</summary>
    public int LevelFilterIndex
    {
        get => _levelFilterIndex;
        set
        {
            if (SetProperty(ref _levelFilterIndex, value))
            {
                ApplyFilter();
            }
        }
    }

    /// <summary>关键字：同时匹配消息、异常堆栈与模块名，忽略大小写。</summary>
    public string Keyword
    {
        get => _keyword;
        set
        {
            var keyword = value?.Trim() ?? string.Empty;
            if (SetProperty(ref _keyword, keyword))
            {
                ApplyFilter();
            }
        }
    }

    /// <summary>一行状态：显示条数 / 总条数 / 来源文件。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    /// <summary>读取最新日志文件（页面进入与手动刷新都走这里）。</summary>
    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            var path = FindLatestLogFile();
            if (path is null)
            {
                _all.Clear();
                _sourceText = string.Empty;
                ApplyFilter();
                return;
            }

            var lines = await Task.Run(() => ReadTailLines(path, MaxLines)).ConfigureAwait(true);
            _all.Clear();
            _all.AddRange(Parse(lines));

            var file = new FileInfo(path);
            _sourceText = $"{file.Name} · 更新于 {file.LastWriteTime:MM-dd HH:mm:ss}";
            ApplyFilter();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            StatusText = $"读取日志失败：{ex.Message}";
            AppLog.Warn($"读取日志文件失败：{ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>用资源管理器打开日志目录（目录不存在时先建出来）。</summary>
    public Task OpenDirectoryAsync()
    {
        Directory.CreateDirectory(AppLog.LogDirectory);
        Process.Start(new ProcessStartInfo
        {
            FileName = AppLog.LogDirectory,
            UseShellExecute = true,
        });

        StatusText = $"已在资源管理器打开：{AppLog.LogDirectory}";
        return Task.CompletedTask;
    }

    private static string? FindLatestLogFile()
    {
        if (!Directory.Exists(AppLog.LogDirectory))
        {
            return null;
        }

        // 按天 / 按大小滚动会产生多个 desktop-*.log：取最近写入的那个。
        return Directory.EnumerateFiles(AppLog.LogDirectory, "desktop-*.log")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    /// <summary>共享读取文件尾部若干行（Serilog 还在写这个文件时也能读）。</summary>
    private static string[] ReadTailLines(string path, int maxLines)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        var buffer = new Queue<string>(maxLines);
        while (reader.ReadLine() is { } line)
        {
            if (buffer.Count == maxLines)
            {
                buffer.Dequeue();
            }

            buffer.Enqueue(line);
        }

        return buffer.ToArray();
    }

    /// <summary>把日志行解析成条目：头部行开新条目，异常堆栈等续行并入上一条的详情。</summary>
    private static List<LogEntryItem> Parse(IReadOnlyList<string> lines)
    {
        var result = new List<LogEntryItem>();
        LogEntryItem? pending = null;

        foreach (var line in lines)
        {
            var match = LinePattern.Match(line);
            if (match.Success)
            {
                if (pending is not null)
                {
                    result.Add(pending);
                }

                pending = new LogEntryItem(
                    match.Groups["time"].Value,
                    match.Groups["level"].Value,
                    match.Groups["module"].Value,
                    match.Groups["message"].Value);
                continue;
            }

            // 没有时间戳前缀的行是上一条的续行（异常堆栈 / 多行消息）
            if (pending is not null && !string.IsNullOrWhiteSpace(line))
            {
                pending.AppendDetail(line);
            }
        }

        if (pending is not null)
        {
            result.Add(pending);
        }

        // 日志文件是顺序追加的：反转后最新的一屏在最上面
        result.Reverse();
        return result;
    }

    private void ApplyFilter()
    {
        Entries.Clear();
        foreach (var entry in _all)
        {
            if (LevelFilterIndex == 1 && !entry.IsWarningOrAbove)
            {
                continue;
            }

            if (LevelFilterIndex == 2 && !entry.IsError)
            {
                continue;
            }

            if (Keyword.Length > 0 && !entry.Matches(Keyword))
            {
                continue;
            }

            Entries.Add(entry);
        }

        OnPropertyChanged(nameof(HasEntries));
        StatusText = _sourceText.Length == 0
            ? "还没有日志文件（应用启动后才会生成）"
            : _all.Count == 0
                ? $"{_sourceText} · 文件里还没有可解析的日志"
                : $"显示 {Entries.Count} / {_all.Count} 条 · {_sourceText}";
    }
}

/// <summary>日志页的一条记录（时间 + 级别 + 模块 + 消息 + 可选的异常堆栈）。</summary>
public sealed class LogEntryItem
{
    private readonly StringBuilder _details = new();

    internal LogEntryItem(string timeText, string level, string module, string message)
    {
        TimeText = timeText;
        Level = level;
        Module = module;
        Message = message;
    }

    /// <summary>原始时间戳文本（yyyy-MM-dd HH:mm:ss.fff）。</summary>
    public string TimeText { get; }

    /// <summary>Serilog 级别缩写：VRB / DBG / INF / WRN / ERR / FTL。</summary>
    public string Level { get; }

    public string Module { get; }

    public string Message { get; }

    /// <summary>续行内容（异常堆栈等），没有时为空串。</summary>
    public string Details => _details.ToString();

    public bool HasDetails => _details.Length > 0;

    public bool IsWarningOrAbove => Level is "WRN" or "ERR" or "FTL";

    public bool IsError => Level is "ERR" or "FTL";

    public Visibility DetailsVisibility => HasDetails ? Visibility.Visible : Visibility.Collapsed;

    internal void AppendDetail(string line)
    {
        if (_details.Length > 0)
        {
            _details.AppendLine();
        }

        _details.Append(line);
    }

    /// <summary>关键字匹配（消息 / 模块 / 堆栈，忽略大小写）。</summary>
    public bool Matches(string keyword)
        => Message.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || Module.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || Details.Contains(keyword, StringComparison.OrdinalIgnoreCase);
}
