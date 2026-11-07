using Microsoft.EntityFrameworkCore;

namespace MiHome.Desktop.Services;

/// <summary>一条传输历史（EF Core 实体，SQLite <c>transfers.db</c>）。</summary>
public sealed class TransferHistoryEntry
{
    public int Id { get; set; }

    /// <summary>通道：<c>hc</c>（HyperConnect）/ <c>midrop</c>（本机 HTTPS 数据面）。</summary>
    public string Channel { get; set; } = "hc";

    /// <summary><c>send</c> / <c>receive</c>。</summary>
    public string Direction { get; set; } = "send";

    public string OperationId { get; set; } = string.Empty;

    public string DeviceId { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    public long TotalSize { get; set; }

    /// <summary>原生日志里的状态原值（running / completed / failed / cancelled …）。</summary>
    public string Status { get; set; } = string.Empty;

    public string? Error { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string ChannelText => Channel == "midrop" ? "MiDrop" : "HyperConnect";

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string DirectionText => Direction.ToLowerInvariant() is "receive" ? "接收" : "发送";

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string StatusText => Status.ToLowerInvariant() switch
    {
        "waiting" or "pending" => "等待确认",
        "connecting" => "连接中",
        "running" or "transferring" => "进行中",
        "completed" or "done" or "success" => "已完成",
        "failed" => "失败",
        "rejected" => "已拒绝",
        "cancelled" or "canceled" => "已取消",
        "timeout" => "超时",
        _ => "未知",
    };

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string TitleText => string.IsNullOrWhiteSpace(FileName)
        ? $"{DirectionText} {FileCountText}"
        : $"{DirectionText} {FileName}";

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string FileCountText => TotalSize > 0 ? FormatSize(TotalSize) : "任务";

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string TimeText => UpdatedAt.ToLocalTime().ToString("MM-dd HH:mm");

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string MetaText => $"{ChannelText} · {TimeText}";

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    internal static string FormatSize(long bytes)
    {
        const double kb = 1024d;
        const double mb = kb * 1024d;
        const double gb = mb * 1024d;
        return bytes switch
        {
            >= (long)gb => $"{bytes / gb:0.##} GB",
            >= (long)mb => $"{bytes / mb:0.##} MB",
            >= (long)kb => $"{bytes / kb:0.#} KB",
            _ => $"{bytes} B",
        };
    }
}

/// <summary>
/// 传输历史的 SQLite 存储（EF Core）。每次读写新建 <see cref="TransferHistoryDbContext"/>，
/// 避免长生命周期 DbContext 在 UI 线程与后台线程之间共享。
/// </summary>
public sealed class TransferHistoryStore
{
    private readonly SemaphoreSlim _ensure = new(1, 1);
    private bool _ready;

    public TransferHistoryStore(string? databasePath = null)
        => DatabasePath = databasePath ?? Path.Combine(SettingsStore.DataDirectory, "transfers.db");

    public string DatabasePath { get; }

    /// <summary>
    /// 记录一条传输的终态。同一通道 + 同一 operationId 只保留一行（后续更新覆盖状态与体积）。
    /// </summary>
    public async Task RecordAsync(
        string channel,
        string direction,
        string operationId,
        string? deviceId,
        string? fileName,
        long totalSize,
        string status,
        string? error,
        DateTimeOffset startedAt)
    {
        await EnsureAsync().ConfigureAwait(false);
        await using var db = CreateContext();

        var existing = string.IsNullOrWhiteSpace(operationId)
            ? null
            : await db.Transfers
                .FirstOrDefaultAsync(entry => entry.Channel == channel && entry.OperationId == operationId)
                .ConfigureAwait(false);

        if (existing is null)
        {
            db.Transfers.Add(new TransferHistoryEntry
            {
                Channel = channel,
                Direction = direction,
                OperationId = operationId ?? string.Empty,
                DeviceId = deviceId ?? string.Empty,
                FileName = fileName ?? string.Empty,
                TotalSize = totalSize,
                Status = status,
                Error = error,
                StartedAt = startedAt,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        }
        else
        {
            existing.Direction = direction;
            existing.DeviceId = deviceId ?? existing.DeviceId;
            existing.FileName = string.IsNullOrWhiteSpace(fileName) ? existing.FileName : fileName;
            existing.TotalSize = totalSize > 0 ? totalSize : existing.TotalSize;
            existing.Status = status;
            existing.Error = error;
            existing.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync().ConfigureAwait(false);
    }

    /// <summary>按更新时间倒序读取最近 <paramref name="limit"/> 条。</summary>
    public async Task<IReadOnlyList<TransferHistoryEntry>> ListAsync(int limit = 20)
    {
        await EnsureAsync().ConfigureAwait(false);
        await using var db = CreateContext();
        return await db.Transfers
            .OrderByDescending(entry => entry.UpdatedAt)
            .ThenByDescending(entry => entry.Id)
            .Take(Math.Clamp(limit, 1, 200))
            .ToListAsync()
            .ConfigureAwait(false);
    }

    /// <summary>清空全部历史。</summary>
    public async Task ClearAsync()
    {
        await EnsureAsync().ConfigureAwait(false);
        await using var db = CreateContext();
        await db.Transfers.ExecuteDeleteAsync().ConfigureAwait(false);
    }

    private TransferHistoryDbContext CreateContext()
        => new(new DbContextOptionsBuilder<TransferHistoryDbContext>()
            .UseSqlite($"Data Source={DatabasePath}")
            .Options);

    private async Task EnsureAsync()
    {
        if (_ready)
        {
            return;
        }

        await _ensure.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_ready)
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath) ?? ".");
            await using var db = CreateContext();
            await db.Database.EnsureCreatedAsync().ConfigureAwait(false);
            _ready = true;
            AppLog.Write($"传输历史数据库就绪：{DatabasePath}");
        }
        finally
        {
            _ensure.Release();
        }
    }
}

/// <summary>传输历史表（EF Core Code First，<c>EnsureCreated</c> 建表，不引入迁移文件）。</summary>
public sealed class TransferHistoryDbContext : DbContext
{
    public TransferHistoryDbContext(DbContextOptions<TransferHistoryDbContext> options)
        : base(options)
    {
    }

    public DbSet<TransferHistoryEntry> Transfers => Set<TransferHistoryEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var transfer = modelBuilder.Entity<TransferHistoryEntry>();
        transfer.ToTable("transfer_history");
        transfer.HasKey(entry => entry.Id);
        transfer.Property(entry => entry.Channel).HasMaxLength(16).IsRequired();
        transfer.Property(entry => entry.Direction).HasMaxLength(16).IsRequired();
        transfer.Property(entry => entry.OperationId).HasMaxLength(128).IsRequired();
        transfer.Property(entry => entry.DeviceId).HasMaxLength(64);
        transfer.Property(entry => entry.FileName).HasMaxLength(512);
        transfer.Property(entry => entry.Status).HasMaxLength(32).IsRequired();
        transfer.Property(entry => entry.Error).HasMaxLength(1024);
        transfer.HasIndex(entry => new { entry.Channel, entry.OperationId });
    }
}
