using MiHome.Mcp.Logging;
using Xunit;

namespace MiHome.Tests;

/// <summary>CLI / MCP 共用日志：文件输出带模块与结构化占位符。</summary>
public sealed class AppLogTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "mihome-log-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void CreateLogger_WritesModuleAndStructuredMessageToRollingFile()
    {
        using (var logger = AppLog.CreateLogger("cli", "cli", _directory, writeToConsole: false))
        {
            logger.ForContext("operation", "transfer")
                .ForContext("operationId", "op-1")
                .Information("发送文件 {FileName} 到 {Device}", "a.txt", "手机");
        }

        var file = Assert.Single(Directory.GetFiles(_directory, "cli-*.log"));
        var content = File.ReadAllText(file);
        Assert.Contains("[cli]", content);
        Assert.Contains("发送文件 a.txt 到 手机", content);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
