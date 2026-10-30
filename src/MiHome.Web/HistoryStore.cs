using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiHome.Web;

/// <summary>一次采样里某个属性的数值（键为 <c>siid.piid</c>）。</summary>
public sealed record HistoryValue(string Key, double Value);

/// <summary>一台设备一次采样得到的全部数值。</summary>
public sealed record DeviceSample(string Did, IReadOnlyList<HistoryValue> Values);

/// <summary>查询结果中的单个时间点（毫秒时间戳 + 数值）。</summary>
public sealed record HistoryPoint(long Time, double Value);

/// <summary>未降采样的原始采样行：一次采样的全部数值（键为 <c>siid.piid</c>）。</summary>
public sealed record HistoryRow(long Time, IReadOnlyDictionary<string, double> Values);

/// <summary>
/// 设备历史数据存储：每台设备一个 JSONL 文件，一行一次采样。
/// </summary>
/// <remarks>
/// <para>刻意不引入数据库：平台本身零第三方依赖之外只加了二维码渲染，为一根曲线再拉一个
/// SQLite 原生包不划算。JSONL 的另一个好处是进程被杀最多丢最后一行，不需要事务与恢复流程。</para>
/// <para>行格式 <c>{"t":毫秒,"v":{"2.1":23.4,"2.2":56}}</c>：一次采样只写一行，
/// 属性名不带进去（查询时用规格重新解析，改中文描述后历史曲线跟着变）。</para>
/// <para>读取按时间窗过滤后做等宽分桶平均，前端拿到的点数固定（默认 180），
/// 不会因为保存了 7 天就把几十万个点丢给浏览器。</para>
/// </remarks>
public sealed class HistoryStore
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

    public HistoryStore(string dataDirectory, int retentionDays = 7)
    {
        _directory = Path.Combine(dataDirectory, DirectoryName);
        DataDirectory = dataDirectory;
        RetentionDays = retentionDays < 1 ? 1 : retentionDays;
    }

    /// <summary>平台数据目录。</summary>
    public string DataDirectory { get; }

    /// <summary>历史目录（<c>{数据目录}/history</c>）。</summary>
    public string Directory => _directory;

    /// <summary>保留天数。</summary>
    public int RetentionDays { get; }

    /// <summary>是否已有该设备的历史文件。</summary>
    public bool HasHistory(string did) => File.Exists(PathFor(did));

    /// <summary>追加一次采样；没有可存的值时直接返回。</summary>
    public bool Record(string did, IReadOnlyList<HistoryValue> values, DateTimeOffset at)
    {
        if (values.Count == 0)
        {
            return false;
        }

        var payload = new Dictionary<string, double>(values.Count, StringComparer.Ordinal);
        foreach (var value in values)
        {
            if (string.IsNullOrEmpty(value.Key) || !double.IsFinite(value.Value))
            {
                continue;
            }

            payload[value.Key] = Math.Round(value.Value, 3);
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
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// 读取时间窗内的数值，按属性分组并降采样到最多 <paramref name="maxPoints"/> 个点。
    /// </summary>
    public IReadOnlyDictionary<string, List<HistoryPoint>> Read(string did, DateTimeOffset from, int maxPoints)
    {
        var rows = LoadRows(did, from.ToUnixTimeMilliseconds());
        return Downsample(rows, Math.Clamp(maxPoints, 8, 2000));
    }

    /// <summary>
    /// 读取时间窗内的原始采样行（不降采样），按时间升序；超过 <paramref name="maxRows"/> 时保留最新的部分。
    /// </summary>
    /// <remarks>导出 CSV 用：曲线可以平均，导出给表格算账不能，把分桶后的平均值写进文件是错的。</remarks>
    public IReadOnlyList<HistoryRow> ReadRows(string did, DateTimeOffset from, int maxRows = 50_000)
    {
        var limit = Math.Clamp(maxRows, 1, 200_000);
        var rows = LoadRows(did, from.ToUnixTimeMilliseconds());

        if (rows.Count > limit)
        {
            rows.RemoveRange(0, rows.Count - limit);
        }

        return rows
            .Select(row => new HistoryRow(row.Time, row.Values))
            .ToArray();
    }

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
        catch (IOException)
        {
            return rows;
        }
        catch (UnauthorizedAccessException)
        {
            return rows;
        }

        rows.Sort((a, b) => a.Time.CompareTo(b.Time));
        return rows;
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
                        if (line.Length < 8)
                        {
                            dropped++;
                            continue;
                        }

                        long time;
                        try
                        {
                            using var document = JsonDocument.Parse(line);
                            time = document.RootElement.TryGetProperty("t", out var t) && t.TryGetInt64(out var value)
                                ? value
                                : 0;
                        }
                        catch (JsonException)
                        {
                            dropped++;
                            continue;
                        }

                        if (time < cutoff)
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
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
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
            var points = perKey
                .OrderBy(pair => pair.Key)
                .Select(pair => new HistoryPoint(
                    origin + pair.Key * bucketMs,
                    Math.Round(pair.Value.Sum / pair.Value.Count, 3)))
                .ToList();

            result[key] = points;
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
