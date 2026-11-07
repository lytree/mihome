using MiHome.Cloud;
using MiHome.Mcp;
using MiHome.Mcp.Logging;

// 日志先于其它逻辑初始化：stdout 是 MCP 的 JSON-RPC 通道，日志一律走 stderr + 文件。
AppLog.Configure("mcp", "mcp");

// 认证文件路径：--auth <path> > MIHOME_AUTH_FILE > AuthStore.DefaultPath
var authPath = Environment.GetEnvironmentVariable("MIHOME_AUTH_FILE");

for (var i = 0; i < args.Length; i++)
{
    if (args[i] is "--auth" or "-a" && i + 1 < args.Length)
    {
        authPath = args[++i];
    }
    else if (args[i] is "--help" or "-h")
    {
        Console.Error.WriteLine(
            "用法: MiHome.Mcp [--auth <auth.json>]\n"
            + "  MCP stdio 服务器，暴露米家设备控制工具。\n"
            + "  未指定 --auth 时依次尝试 MIHOME_AUTH_FILE 与环境默认凭据路径。\n"
            + $"  默认凭据路径: {AuthStore.DefaultPath}");
        return 0;
    }
}

authPath ??= AuthStore.DefaultPath;

// 隐私优先：只记录凭据来源，不把路径 / 文件内容写进日志
AppLog.Info(
    "serve",
    "MCP 服务器启动：协议 {ProtocolVersion}，凭据来源 {AuthSource}",
    McpServer.ProtocolVersion,
    authPath == AuthStore.DefaultPath ? "默认" : "自定义");

using var context = new MijiaMcpContext(authPath);
var server = new McpServer(() => MijiaTools.Create(context));
try
{
    await server.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput());
    return 0;
}
finally
{
    AppLog.Info("serve", "MCP 服务器退出");
    AppLog.Flush();
}
