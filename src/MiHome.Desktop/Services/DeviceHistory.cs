using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiHome.Desktop.Services;

/// <summary>曲线上的一个点（毫秒时间戳 + 数值）。</summary>
public sealed record HistoryPoint(long Time, double Value);

/// <summary>未降采样的原始采样行：一次采样的全部数值（键为 <c>siid.piid</c>）。</summary>
public sealed record HistoryRow(long Time, IReadOnlyDictionary<string, double> Values);

/// <summary>
/// 设备历史存储：每台设备一个 JSONL 文件，一行一次采样。
/// </summary>
/// <remarks>
/// <para>为一根曲线不引入数据库：每设备一个文件、纯追加写，进程被杀最多丢最后一行。</para>
/// <para>行格式 <c>{"t":毫秒,"v":{"2.1":23.4}}</c>：一次采样只写一行，属性名不进文件
/// （查询时用规格重新解析，改了中文描述曲线跟着变）。</para>
/// <para>读取按时间窗过滤后做等宽分桶平均，界面拿到的点数固定，保存 7 天也不会把几万个点丢给图表。</para>
/// </remarks>
public sealed class DeviceHistory
{
    private const string DirectoryName = "history";
    private const string Suffix = ".jsonl";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>不带 BOM：文件是纯追加的，BOM 只会给第一行添乱。</summary>
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _directory;
    private readonly object _gate = new();

    /// <summary>创建历史存储。</summary>
    /// <param name="dataDirectory">数据目录（<c>%LOCALAPPDATA%\MiHome.NET</c>）。</param>
    /// <param name="retentionDays">保留天数，小于 1 按 1 处理。</param>
    public DeviceHistory(string dataDirectory, int retentionDays = 7)
    {
        _directory = Path.Combine(dataDirectory, DirectoryName);
        RetentionDays = retentionDays < 1 ? 1 : retentionDays;
    }

    /// <summary>历史目录（<c>{数据目录}/history</c>）。</summary>
    public string Directory => _directory;

    /// <summary>保留天数。</summary>
    public int RetentionDays { get; }

    /// <summary>是否已有该设备的历史文件。</summary>
    public bool HasHistory(string did) => File.Exists(PathFor(did));

    /// <summary>追加一次采样；没有可存的值时返回 <c>false</c>。</summary>
    public bool Record(string did, IReadOnlyList<KeyValuePair<string, double>> values, DateTimeOffset at)
    {
        if (values.Count == 0)
        {
            return false;
        }

        var payload = new Dictionary<string, double>(values.Count, StringComparer.Ordinal);
        foreach (var (key, value) in values)
        {
            if (string.IsNullOrEmpty(key) || !double.IsFinite(value))
            {
                continue;
            }

            payload[key] = Math.Round(value, 3);
        }

        if (payload.Count == 0)
        {
            return false;
        }

        var line = JsonSerializer.Serialize(new SampleLine { T = at.ToUnixTimeMilliseconds(), V = payload }, JsonOptions);

        lock (_gate)
        {
            try
            {
                System.IO.Directory.CreateDirectory(_directory);
                File.AppendAllText(PathFor(did), line + Environment.NewLine, Utf8);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>读取时间窗内的数值，按属性分组并降采样到最多 <paramref name="maxPoints"/> 个点。</summary>
    public IReadOnlyDictionary<string, List<HistoryPoint>> Read(string did, DateTimeOffset from, int maxPoints)
    {
        var rows = LoadRows(did, from.ToUnixTimeMilliseconds());
        return Downsample(rows, Math.Clamp(maxPoints, 8, 2000));
    }

    /// <summary>读取原始采样行（不降采样），超过上限时保留最新的部分。</summary>
    /// <remarks>导出 CSV 用：曲线可以平均，导出给表格算账不能拿分桶平均值。</remarks>
    public IReadOnlyList<HistoryRow> ReadRows(string did, DateTimeOffset from, int maxRows = 50_000)
    {
        var limit = Math.Clamp(maxRows, 1, 200_000);
        var rows = LoadRows(did, from.ToUnixTimeMilliseconds());

        if (rows.Count > limit)
        {
            rows.RemoveRange(0, rows.Count - limit);
        }

        return rows.Select(row => new HistoryRow(row.Time, row.Values)).ToArray();
    }

    /// <summary>按保留天数裁剪，返回删掉的行数。</summary>
    public int Prune(DateTimeOffset? now = null)
    {
        var cutoff = (now ?? DateTimeOffset.UtcNow).AddDays(-RetentionDays).ToUnixTimeMilliseconds();
        var removed = 0;

        lock (_gate)
        {
            if (!System.IO.Directory.Exists(_directory))
            {
                return 0;
            }

            foreach (var path in System.IO.Directory.EnumerateFiles(_directory, "*" + Suffix))
            {
                try
                {
                    var kept = new List<string>();
                    var dropped = 0;

                    foreach (var line in File.ReadLines(path))
                    {
                        if (line.Length < 8 || ReadTime(line) is not { } time || time < cutoff)
                        {
                            dropped++;
                            continue;
                        }

                        kept.Add(line);
                    }

                    if (dropped == 0)
                    {
                        continue;
                    }

                    removed += dropped;
                    if (kept.Count == 0)
                    {
                        File.Delete(path);
                        continue;
                    }

                    // 先写临时文件再替换：中途失败也不会留下半截历史
                    var temp = path + ".tmp";
                    File.WriteAllLines(temp, kept, Utf8);
                    File.Move(temp, path, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 单个文件删不掉不影响其它设备
                }
            }
        }

        return removed;
    }

    /// <summary>
    /// 设备 did 对应的文件名。did 里可能带冒号、斜杠之类的字符，
    /// 简单替换会撞名（<c>a:b</c> 与 <c>a_b</c>），所以改动过的名字后面补一段短哈希。
    /// </summary>
    public static string FileNameFor(string did)
    {
        var builder = new StringBuilder(did.Length + 8);
        var changed = false;

        foreach (var ch in did)
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.')
            {
                builder.Append(ch);
            }
            else
            {
                builder.Append('_');
                changed = true;
            }
        }

        var name = builder.ToString();
        if (name.Length > 64)
        {
            name = name[..64];
            changed = true;
        }

        if (name.Length == 0)
        {
            name = "device";
            changed = true;
        }

        return changed ? name + "-" + ShortHash(did) + Suffix : name + Suffix;
    }

    private string PathFor(string did) => Path.Combine(_directory, FileNameFor(did));

    /// <summary>逐行解析时间窗内的采样；窗口外的行与写一半的坏行都跳过。</summary>
    private List<(long Time, Dictionary<string, double> Values)> LoadRows(string did, long fromMs)
    {
        var rows = new List<(long Time, Dictionary<string, double> Values)>();

        try
        {
            var path = PathFor(did);
            if (!File.Exists(path))
            {
                return rows;
            }

            foreach (var line in File.ReadLines(path))
            {
                if (line.Length < 8)
                {
                    continue;
                }

                SampleLine? sample;
                try
                {
                    sample = JsonSerializer.Deserialize<SampleLine>(line, JsonOptions);
                }
                catch (JsonException)
                {
                    continue;
                }

                if (sample?.V is null || sample.T < fromMs)
                {
                    continue;
                }

                rows.Add((sample.T, sample.V));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return rows;
        }

        rows.Sort((a, b) => a.Time.CompareTo(b.Time));
        return rows;
    }

    private static long? ReadTime(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            return document.RootElement.TryGetProperty("t", out var t) && t.TryGetInt64(out var value) ? value : 0;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IReadOnlyDictionary<string, List<HistoryPoint>> Downsample(
        List<(long Time, Dictionary<string, double> Values)> rows,
        int maxPoints)
    {
        var result = new Dictionary<string, List<HistoryPoint>>(StringComparer.Ordinal);
        if (rows.Count == 0)
        {
            return result;
        }

        // 点数没超上限就原样返回：分桶会给每个点算一个「桶起点」的时间，没必要失真
        if (rows.Count <= maxPoints)
        {
            foreach (var (time, values) in rows)
            {
                foreach (var (key, value) in values)
                {
                    if (!result.TryGetValue(key, out var list))
                    {
                        list = new List<HistoryPoint>(rows.Count);
                        result[key] = list;
                    }

                    list.Add(new HistoryPoint(time, value));
                }
            }

            return result;
        }

        var origin = rows[0].Time;
        var span = rows[^1].Time - origin;
        var bucketMs = Math.Max(1, span / maxPoints);

        // 同一桶内的值取平均：采样间隔比桶窄时平滑掉抖动，比桶宽时也不会漏掉区间
        var buckets = new Dictionary<string, Dictionary<long, (double Sum, int Count)>>(StringComparer.Ordinal);
        foreach (var (time, values) in rows)
        {
            // 夹到最后一桶：整数除法会让边界点多出一个桶，点数就超过 maxPoints 了
            var index = Math.Min((time - origin) / bucketMs, maxPoints - 1);
            foreach (var (key, value) in values)
            {
                if (!buckets.TryGetValue(key, out var perKey))
                {
                    perKey = new Dictionary<long, (double, int)>();
                    buckets[key] = perKey;
                }

                perKey.TryGetValue(index, out var accumulator);
                perKey[index] = (accumulator.Sum + value, accumulator.Count + 1);
            }
        }

        foreach (var (key, perKey) in buckets)
        {
            result[key] = perKey
                .OrderBy(pair => pair.Key)
                .Select(pair => new HistoryPoint(origin + pair.Key * bucketMs, Math.Round(pair.Value.Sum / pair.Value.Count, 3)))
                .ToList();
        }

        return result;
    }

    private static string ShortHash(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes, 0, 3).ToLowerInvariant();
    }

    private sealed class SampleLine
    {
        [JsonPropertyName("t")]
        public long T { get; set; }

        [JsonPropertyName("v")]
        public Dictionary<string, double>? V { get; set; }
    }
}

/// <summary>把采样行拼成 CSV：UTF-8 带 BOM、CRLF、中文表头带单位。</summary>
public static class HistoryCsv
{
    /// <summary>跨平台统一的非法文件名字符（Linux 上 <see cref="Path.GetInvalidFileNameChars"/> 不包含这些）。</summary>
    private static readonly char[] InvalidFileNameChars = "<>:\"/\\|?*".ToCharArray();

    /// <summary>
    /// 生成 CSV 文本。列按图表优先级排序，某一行缺某个属性时留空，不拿 0 顶替。
    /// </summary>
    public static string Build(IReadOnlyList<HistoryRow> rows, IReadOnlyList<(string Key, string Title)> columns)
    {
        var builder = new StringBuilder();
        builder.Append('\uFEFF');   // Excel 靠 BOM 认 UTF-8，否则中文表头是乱码
        builder.Append("时间");

        foreach (var column in columns)
        {
            builder.Append(',');
            builder.Append(Cell(column.Title));
        }

        builder.Append("\r\n");

        foreach (var row in rows)
        {
            builder.Append(DateTimeOffset.FromUnixTimeMilliseconds(row.Time)
                .ToLocalTime()
                .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));

            foreach (var column in columns)
            {
                builder.Append(',');
                if (row.Values.TryGetValue(column.Key, out var value) && double.IsFinite(value))
                {
                    builder.Append(value.ToString("0.###", CultureInfo.InvariantCulture));
                }
            }

            builder.Append("\r\n");
        }

        return builder.ToString();
    }

    /// <summary>把设备名变成安全的文件名片段（非法字符换下划线，去掉首尾空白与点）。</summary>
    public static string SafeFileName(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            builder.Append(char.IsControl(ch) || Array.IndexOf(InvalidFileNameChars, ch) >= 0 ? '_' : ch);
        }

        var text = builder.ToString().Trim().Trim('.', '_', ' ');
        return text.Length == 0 ? "device" : text;
    }

    /// <summary>CSV 单元格转义：含逗号、引号或换行时加引号，内部引号翻倍。</summary>
    private static string Cell(string text)
        => text.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0
            ? text
            : $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
}
