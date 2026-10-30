using Microsoft.Extensions.Logging.Abstractions;
using MiHome.Web;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 历史曲线：JSONL 落盘、时间窗读取、降采样、裁剪、演示采样与接口数据形状。
/// 全部落在临时目录，不碰真实数据与网络。
/// </summary>
public sealed class HistoryTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mihome-tests", Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    private HistoryStore NewStore(int retentionDays = 7) => new(_directory, retentionDays);

    private static DateTimeOffset At(int minutesAgo)
        => new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero).AddMinutes(-minutesAgo);

    // ------------------------------------------------------------ 写入与读取

    [Fact]
    public void Record_ThenRead_ReturnsSeriesInTimeOrder()
    {
        var store = NewStore();
        store.Record("did-1", new[] { new HistoryValue("2.1", 21.5), new HistoryValue("2.2", 55) }, At(30));
        store.Record("did-1", new[] { new HistoryValue("2.1", 22.5), new HistoryValue("2.2", 57) }, At(20));
        store.Record("did-1", new[] { new HistoryValue("2.1", 23.5), new HistoryValue("2.2", 59) }, At(10));

        var series = store.Read("did-1", At(60), maxPoints: 180);

        Assert.Equal(2, series.Count);
        Assert.Equal(new[] { 21.5, 22.5, 23.5 }, series["2.1"].Select(p => p.Value).ToArray());
        Assert.Equal(new[] { 55d, 57d, 59d }, series["2.2"].Select(p => p.Value).ToArray());
        Assert.True(series["2.1"][0].Time < series["2.1"][2].Time);
    }

    [Fact]
    public void Read_OnlyReturnsPointsInsideWindow()
    {
        var store = NewStore();
        store.Record("did-1", new[] { new HistoryValue("2.1", 10) }, At(300));
        store.Record("did-1", new[] { new HistoryValue("2.1", 20) }, At(20));

        var series = store.Read("did-1", At(60), maxPoints: 180);

        Assert.Single(series["2.1"]);
        Assert.Equal(20, series["2.1"][0].Value);
    }

    [Fact]
    public void Read_UnknownDeviceIsEmpty()
        => Assert.Empty(NewStore().Read("nope", At(60), maxPoints: 180));

    [Fact]
    public void Read_SkipsCorruptLines()
    {
        var store = NewStore();
        store.Record("did-1", new[] { new HistoryValue("2.1", 1) }, At(30));
        File.AppendAllText(Path.Combine(_directory, "history", "did-1.jsonl"), "{ 半截\n");
        store.Record("did-1", new[] { new HistoryValue("2.1", 2) }, At(20));

        var series = store.Read("did-1", At(60), maxPoints: 180);

        Assert.Equal(new[] { 1d, 2d }, series["2.1"].Select(p => p.Value).ToArray());
    }

    [Fact]
    public void Read_DownsamplesToRequestedPointCount()
    {
        var store = NewStore();
        for (var i = 0; i < 300; i++)
        {
            store.Record("did-1", new[] { new HistoryValue("2.1", i) }, At(300 - i));
        }

        var points = store.Read("did-1", At(400), maxPoints: 24)["2.1"];

        Assert.InRange(points.Count, 2, 24);
        Assert.Equal(points.OrderBy(p => p.Time).Select(p => p.Time), points.Select(p => p.Time));

        // 分桶平均后数值仍落在原始区间内，不会因为降采样跑到外面
        Assert.InRange(points[0].Value, 0, 299);
        Assert.InRange(points[^1].Value, 0, 299);
    }

    [Fact]
    public void Record_IgnoresNonFiniteValues()
    {
        var store = NewStore();

        Assert.False(store.Record("did-1", new[] { new HistoryValue("2.1", double.NaN) }, At(10)));
        Assert.True(store.Record("did-1", new[] { new HistoryValue("2.1", 1), new HistoryValue("2.2", double.PositiveInfinity) }, At(10)));

        var series = store.Read("did-1", At(60), maxPoints: 180);
        Assert.Single(series);
        Assert.True(series.ContainsKey("2.1"));
    }

    [Fact]
    public void Prune_RemovesLinesOlderThanRetention()
    {
        var store = NewStore(retentionDays: 1);
        store.Record("did-1", new[] { new HistoryValue("2.1", 1) }, At(60 * 48));
        store.Record("did-1", new[] { new HistoryValue("2.1", 2) }, At(10));

        var removed = store.Prune(At(0));

        Assert.Equal(1, removed);
        var series = store.Read("did-1", At(60 * 72), maxPoints: 180);
        Assert.Single(series["2.1"]);
        Assert.Equal(2, series["2.1"][0].Value);
    }

    [Fact]
    public void Prune_DeletesFileWhenEverythingIsStale()
    {
        var store = NewStore(retentionDays: 1);
        store.Record("did-1", new[] { new HistoryValue("2.1", 1) }, At(60 * 48));

        store.Prune(At(0));

        Assert.False(store.HasHistory("did-1"));
    }

    // ------------------------------------------------------------ 文件名

    [Fact]
    public void FileNameFor_KeepsPlainDeviceIds()
        => Assert.Equal("demo-ht.jsonl", HistoryStore.FileNameFor("demo-ht"));

    [Fact]
    public void FileNameFor_DisambiguatesReplacedCharacters()
    {
        var colon = HistoryStore.FileNameFor("a:b");
        var underscore = HistoryStore.FileNameFor("a_b");

        Assert.NotEqual(colon, underscore);
        Assert.DoesNotContain(':', colon);
        Assert.Equal("a_b.jsonl", underscore);
    }

    // ------------------------------------------------------------ 原始行与导出

    [Fact]
    public void ReadRows_ReturnsRawSamplesWithoutDownsampling()
    {
        var store = NewStore();
        for (var i = 0; i < 5; i++)
        {
            store.Record("did-1", new[] { new HistoryValue("2.1", i) }, At(50 - i * 10));
        }

        var rows = store.ReadRows("did-1", At(120));

        Assert.Equal(5, rows.Count);
        Assert.Equal(rows.OrderBy(r => r.Time).Select(r => r.Time), rows.Select(r => r.Time));
        Assert.Equal(new[] { 0d, 1d, 2d, 3d, 4d }, rows.Select(r => r.Values["2.1"]).ToArray());
    }

    [Fact]
    public void ReadRows_KeepsNewestWhenOverLimit()
    {
        var store = NewStore();
        for (var i = 0; i < 10; i++)
        {
            store.Record("did-1", new[] { new HistoryValue("2.1", i) }, At(50 - i * 5));
        }

        var rows = store.ReadRows("did-1", At(120), maxRows: 3);

        Assert.Equal(new[] { 7d, 8d, 9d }, rows.Select(r => r.Values["2.1"]).ToArray());
    }

    [Fact]
    public async Task ExportCsv_DemoMode_WritesBomAndLabelledHeader()
    {
        var options = new PlatformOptions { DataDirectory = _directory, Demo = true };
        var (platform, history) = NewDemo(options);
        await using var disposable = platform;
        using var service = history;

        await history.SampleOnceAsync(CancellationToken.None);
        var file = await history.ExportCsvAsync("demo-ht", 24, CancellationToken.None);

        // BOM + 中文表头：Excel 双击打开不乱码
        Assert.StartsWith("\uFEFF时间,", file.Content);

        var lines = file.Content.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains("温度(°C)", lines[0]);
        Assert.Equal(file.Rows + 1, lines.Length);
        Assert.True(file.Rows > 20);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2},", lines[1]);
        Assert.False(file.Truncated);
        Assert.EndsWith(".csv", file.FileName);
        Assert.DoesNotContain('/', file.FileName);
    }

    [Fact]
    public async Task ExportCsv_UnknownProperty_UsesKeyAndLeavesGapsBlank()
    {
        var options = new PlatformOptions { DataDirectory = _directory, Demo = true };
        var (platform, history) = NewDemo(options);
        await using var disposable = platform;
        using var service = history;

        await history.SampleOnceAsync(CancellationToken.None);
        history.Store.Record("demo-ht", new[] { new HistoryValue("9.9", 1.5) }, DateTimeOffset.UtcNow);

        var file = await history.ExportCsvAsync("demo-ht", 24, CancellationToken.None);
        var lines = file.Content.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var header = lines[0].Split(',');

        var unknown = Array.IndexOf(header, "9.9");
        var temperature = Array.IndexOf(header, "温度(°C)");
        Assert.True(unknown > 0);
        Assert.True(temperature > 0);

        // 最后一行只采到了未知属性：其它列留空，而不是补 0
        var last = lines[^1].Split(',');
        Assert.Equal(header.Length, last.Length);
        Assert.Equal("1.5", last[unknown]);
        Assert.Equal(string.Empty, last[temperature]);
    }

    [Fact]
    public async Task ExportCsv_UnknownDevice_Throws404()
    {
        var options = new PlatformOptions { DataDirectory = _directory, Demo = true };
        var (platform, history) = NewDemo(options);
        await using var disposable = platform;
        using var service = history;

        var ex = await Assert.ThrowsAsync<PlatformException>(
            () => history.ExportCsvAsync("nope", 24, CancellationToken.None));

        Assert.Equal(404, ex.StatusCode);
    }

    [Fact]
    public async Task ExportCsv_WhenHistoryDisabled_HasHeaderOnly()
    {
        var options = new PlatformOptions { DataDirectory = _directory, Demo = true, EnableHistory = false };
        var (platform, history) = NewDemo(options);
        await using var disposable = platform;
        using var service = history;

        var file = await history.ExportCsvAsync("demo-ht", 24, CancellationToken.None);

        Assert.Equal(0, file.Rows);
        Assert.Equal(0, file.Columns);
        Assert.Equal("\uFEFF时间\r\n", file.Content);
    }

    [Fact]
    public async Task ExportCsv_FileName_StripsPathCharacters()
    {
        var options = new PlatformOptions { DataDirectory = _directory, Demo = true };
        var (platform, history) = NewDemo(options);
        await using var disposable = platform;
        using var service = history;

        platform.Customizations.Update("demo-ht", item => item.Alias = "客厅/温湿度");
        await history.SampleOnceAsync(CancellationToken.None);

        var file = await history.ExportCsvAsync("demo-ht", 24, CancellationToken.None);

        Assert.StartsWith("客厅_温湿度-", file.FileName);
        Assert.DoesNotContain('/', file.FileName);
        Assert.DoesNotContain('\\', file.FileName);
    }

    // ------------------------------------------------------------ 采样服务

    private (PlatformService Platform, HistoryService History) NewDemo(PlatformOptions options)
    {
        var platform = new PlatformService(
            options,
            new CustomizationStore(_directory),
            new EventHub(),
            NullLogger<PlatformService>.Instance);

        var history = new HistoryService(platform, options, NullLogger<HistoryService>.Instance);
        return (platform, history);
    }

    [Fact]
    public async Task SampleOnce_InDemoMode_WritesSyntheticHistory()
    {
        var options = new PlatformOptions { DataDirectory = _directory, Demo = true };
        var (platform, history) = NewDemo(options);
        await using var disposable = platform;
        using var service = history;

        var written = await history.SampleOnceAsync(CancellationToken.None);

        Assert.True(written >= 6);
        Assert.True(history.Store.HasHistory("demo-ht"));
        Assert.True(history.Store.HasHistory("demo-plug"));
    }

    [Fact]
    public async Task GetSeries_InDemoMode_ReturnsLabelledSeries()
    {
        var options = new PlatformOptions { DataDirectory = _directory, Demo = true };
        var (platform, history) = NewDemo(options);
        await using var disposable = platform;
        using var service = history;

        await history.SampleOnceAsync(CancellationToken.None);
        var dto = await history.GetSeriesAsync("demo-ht", 24, 180, CancellationToken.None);

        Assert.Equal("demo-ht", dto.Did);
        Assert.True(dto.Enabled);
        Assert.Equal(300, dto.IntervalSeconds);
        Assert.NotEmpty(dto.Series);

        // 温度排第一：优先级表里它最靠前
        var temperature = dto.Series[0];
        Assert.Equal("温度", temperature.Label);
        Assert.Equal("°C", temperature.Unit);
        Assert.Equal("2.1", temperature.Key);
        Assert.True(temperature.Points.Count >= 2);
        Assert.True(temperature.Max >= temperature.Min);
        Assert.NotNull(temperature.Last);
    }

    [Fact]
    public async Task GetSeries_UnknownDevice_Throws404()
    {
        var options = new PlatformOptions { DataDirectory = _directory, Demo = true };
        var (platform, history) = NewDemo(options);
        await using var disposable = platform;
        using var service = history;

        var ex = await Assert.ThrowsAsync<PlatformException>(
            () => history.GetSeriesAsync("nope", 24, 180, CancellationToken.None));

        Assert.Equal(404, ex.StatusCode);
    }

    [Fact]
    public async Task GetSeries_WhenHistoryDisabled_IsEmpty()
    {
        var options = new PlatformOptions { DataDirectory = _directory, Demo = true, EnableHistory = false };
        var (platform, history) = NewDemo(options);
        await using var disposable = platform;
        using var service = history;

        Assert.Equal(0, await history.SampleOnceAsync(CancellationToken.None));

        var dto = await history.GetSeriesAsync("demo-ht", 24, 180, CancellationToken.None);
        Assert.False(dto.Enabled);
        Assert.Empty(dto.Series);
    }

    // ------------------------------------------------------------ 参数

    [Fact]
    public void StartupOptions_ParsesHistoryFlags()
    {
        var options = StartupOptions.Parse(new[] { "--no-history", "--history-interval", "60", "--history-days", "30" });

        Assert.False(options.Options.EnableHistory);
        Assert.Equal(TimeSpan.FromSeconds(60), options.Options.HistoryInterval);
        Assert.Equal(30, options.Options.HistoryDays);
    }

    [Fact]
    public void StartupOptions_ClampsHistoryInterval()
    {
        var options = StartupOptions.Parse(new[] { "--history-interval", "1", "--history-days", "900" });

        Assert.Equal(TimeSpan.FromSeconds(10), options.Options.HistoryInterval);
        Assert.Equal(90, options.Options.HistoryDays);
    }
}
