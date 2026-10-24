using MiHome.Cloud;
using MiHome.Mcp;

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

using var context = new MijiaMcpContext(authPath);
var server = new McpServer(() => MijiaTools.Create(context));
await server.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput());
return 0;
