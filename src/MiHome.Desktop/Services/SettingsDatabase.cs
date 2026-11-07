using Microsoft.EntityFrameworkCore;

namespace MiHome.Desktop.Services;

/// <summary>设置表的一行：整份 <see cref="AppSettings"/> 以 JSON 存进 <c>document</c> 列。</summary>
/// <remarks>
/// 设置是一个整体对象（含字典 / 列表 / 嵌套节），拆成列会让每加一个字段都要改表结构；
/// 单行 JSON 既保留原设置模型，又让落盘统一走 EF Core + SQLite。
/// </remarks>
public sealed class SettingsRecord
{
    /// <summary>固定为 1：设置只保存一份。</summary>
    public int Id { get; set; }

    /// <summary><see cref="AppSettings"/> 的 JSON 序列化结果。</summary>
    public string Document { get; set; } = string.Empty;

    /// <summary>最后一次写入时间（诊断用）。SQLite 只有 TEXT 时间，用 UTC 的 <see cref="DateTime"/>。</summary>
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>设置库（<c>%LOCALAPPDATA%\MiHome.NET\settings.db</c>）的 EF Core 上下文。</summary>
public sealed class SettingsDbContext : DbContext
{
    private readonly string _path;

    public SettingsDbContext(string path) => _path = path;

    public DbSet<SettingsRecord> Settings => Set<SettingsRecord>();

    protected override void OnConfiguring(DbContextOptionsBuilder options)
        => options.UseSqlite($"Data Source={_path}");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SettingsRecord>(entity =>
        {
            entity.ToTable("app_settings");
            entity.HasKey(record => record.Id);
            entity.Property(record => record.Document).IsRequired();
            entity.Property(record => record.UpdatedAtUtc).IsRequired();
        });
    }
}
