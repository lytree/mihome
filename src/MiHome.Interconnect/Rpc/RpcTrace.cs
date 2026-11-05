using System.Globalization;
using System.Text;

namespace MiHome.Interconnect.Rpc;

/// <summary>
/// 原始 JSON-RPC 报文追踪（排障专用）。默认完全关闭，只有设置环境变量
/// <c>MIHOME_RPC_TRACE</c> 才落盘，且写到独立文件，不混进日常运行日志。
/// </summary>
/// <remarks>
/// <para>
/// 取值：<c>1</c> / <c>true</c> 写默认路径
/// <c>%LOCALAPPDATA%\MiHome.NET\logs\rpc-trace-yyyyMMdd-HHmmss.log</c>；
/// 其它值按绝对路径处理（目录需已存在）。
/// </para>
/// <para>
/// 记录的是帧内的原始 UTF-8 文本，未做任何字段裁剪，单帧超过 <see cref="MaxBodyChars"/>
/// 字符时截断并标注原长（文件传输帧可达数 MB，全量落盘会失控）。
/// </para>
/// </remarks>
public static class RpcTrace
{
    /// <summary>单帧最多写入的字符数。</summary>
    private const int MaxBodyChars = 8192;

    private static readonly object Gate = new();

    /// <summary>是否启用追踪（进程启动时解析一次）。</summary>
    public static bool Enabled { get; } = ResolveEnabled();

    /// <summary>追踪文件绝对路径；未启用为 null。</summary>
    public static string? FilePath { get; } = ResolveFilePath();

    /// <summary>记录一帧「原生 → C#」（入站）。</summary>
    public static void Inbound(ReadOnlySpan<byte> utf8) => Write("<<", utf8);

    /// <summary>记录一帧「C# → 原生」（出站）。</summary>
    public static void Outbound(ReadOnlySpan<byte> utf8) => Write(">>", utf8);

    /// <summary>记录一条不带报文的时序标记（握手、会话断开等）。</summary>
    public static void Mark(string note)
    {
        if (!Enabled)
        {
            return;
        }

        Append($"{Timestamp()}  --  {note}");
    }

    private static void Write(string direction, ReadOnlySpan<byte> utf8)
    {
        if (!Enabled || utf8.IsEmpty)
        {
            return;
        }

        string body;
        try
        {
            body = Encoding.UTF8.GetString(utf8);
        }
        catch
        {
            body = "<帧不是合法 UTF-8>";
        }

        var original = body.Length;
        if (original > MaxBodyChars)
        {
            body = string.Concat(body.AsSpan(0, MaxBodyChars), $"…<截断，原长 {original} 字符>");
        }

        Append($"{Timestamp()}  {direction}  {utf8.Length}B  {body}");
    }

    private static string Timestamp()
        => DateTimeOffset.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

    private static void Append(string line)
    {
        var path = FilePath;
        if (path is null)
        {
            return;
        }

        lock (Gate)
        {
            try
            {
                using var stream = new FileStream(
                    path,
                    FileMode.Append,
                    FileAccess.Write,
                    FileShare.ReadWrite);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.WriteLine(line);
            }
            catch
            {
                // 排障通道自身失败不应影响互联主链路。
            }
        }
    }

    private static bool ResolveEnabled()
    {
        var raw = Environment.GetEnvironmentVariable("MIHOME_RPC_TRACE");
        return !string.IsNullOrWhiteSpace(raw) &&
               !string.Equals(raw.Trim(), "0", StringComparison.Ordinal) &&
               !string.Equals(raw.Trim(), "false", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ResolveFilePath()
    {
        if (!Enabled)
        {
            return null;
        }

        var raw = Environment.GetEnvironmentVariable("MIHOME_RPC_TRACE")?.Trim();
        if (!string.IsNullOrEmpty(raw) &&
            !string.Equals(raw, "1", StringComparison.Ordinal) &&
            !string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase))
        {
            return raw;
        }

        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dir = Path.Combine(root, "MiHome.NET", "logs");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"rpc-trace-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.log");
    }
}
