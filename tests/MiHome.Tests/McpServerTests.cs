using System.Text;
using System.Text.Json.Nodes;
using MiHome.Mcp;
using Xunit;

namespace MiHome.Tests;

/// <summary>MCP 协议层：initialize / tools/list / tools/call 的往返。</summary>
public class McpServerTests
{
    private static IReadOnlyList<McpToolDefinition> BuildTools(out List<string> invoked)
    {
        var calls = new List<string>();
        invoked = calls;
        return new List<McpToolDefinition>
        {
            new("echo", "回显参数", new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject { ["text"] = new JsonObject { ["type"] = "string" } },
                ["required"] = new JsonArray("text"),
            }, (args, _) =>
            {
                calls.Add("echo");
                return Task.FromResult(args["text"]?.ToString() ?? string.Empty);
            }),

            new("boom", "总是抛错", new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() },
                (_, _) => throw new InvalidOperationException("炸了")),
        };
    }

    private static (McpServer Server, IReadOnlyList<McpToolDefinition> Tools, List<string> Invoked) Create()
    {
        var tools = BuildTools(out var invoked);
        return (new McpServer(() => tools), tools, invoked);
    }

    [Fact]
    public async Task Initialize_ReturnsProtocolVersionAndServerInfo()
    {
        var (server, tools, _) = Create();
        var response = await server.HandleAsync(
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""", tools);

        Assert.NotNull(response);
        var result = response!["result"]!;
        Assert.Equal(McpServer.ProtocolVersion, result["protocolVersion"]!.GetValue<string>());
        Assert.Equal("mihome", result["serverInfo"]!["name"]!.GetValue<string>());
        Assert.NotNull(result["capabilities"]!["tools"]);
    }

    [Fact]
    public async Task ToolsList_ReturnsSchemas()
    {
        var (server, tools, _) = Create();
        var response = await server.HandleAsync(
            """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""", tools);

        var listed = response!["result"]!["tools"]!.AsArray();
        Assert.Equal(2, listed.Count);
        Assert.Equal("echo", listed[0]!["name"]!.GetValue<string>());
        Assert.Equal("object", listed[0]!["inputSchema"]!["type"]!.GetValue<string>());
        Assert.Equal("回显参数", listed[0]!["description"]!.GetValue<string>());
    }

    [Fact]
    public async Task ToolsCall_InvokesHandler()
    {
        var (server, tools, invoked) = Create();
        var response = await server.HandleAsync(
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"echo","arguments":{"text":"你好"}}}""",
            tools);

        Assert.Equal(new[] { "echo" }, invoked);
        var result = response!["result"]!;
        Assert.False(result["isError"]!.GetValue<bool>());
        Assert.Equal("你好", result["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task ToolsCall_FailureIsReportedAsContentNotProtocolError()
    {
        var (server, tools, _) = Create();
        var response = await server.HandleAsync(
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"boom"}}""", tools);

        var result = response!["result"]!;
        Assert.True(result["isError"]!.GetValue<bool>());
        Assert.Equal("炸了", result["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task UnknownMethod_ReturnsJsonRpcError()
    {
        var (server, tools, _) = Create();
        var response = await server.HandleAsync(
            """{"jsonrpc":"2.0","id":5,"method":"nope"}""", tools);

        Assert.Equal(-32601, response!["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task UnknownTool_ReturnsInvalidParams()
    {
        var (server, tools, _) = Create();
        var response = await server.HandleAsync(
            """{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"missing"}}""", tools);

        Assert.Equal(-32602, response!["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Notification_ProducesNoResponse()
    {
        var (server, tools, _) = Create();
        var response = await server.HandleAsync(
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""", tools);

        Assert.Null(response);
    }

    [Fact]
    public async Task RunAsync_HandlesNewlineDelimitedSession()
    {
        var (server, _, _) = Create();
        var input = new MemoryStream(Encoding.UTF8.GetBytes(string.Join('\n',
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"echo","arguments":{"text":"hi"}}}""") + "\n"));
        var output = new MemoryStream();

        await server.RunAsync(input, output);

        var lines = Encoding.UTF8.GetString(output.ToArray())
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Contains("protocolVersion", lines[0]);
        Assert.Contains("\"hi\"", lines[1]);
    }

    [Fact]
    public void MijiaTools_ExposeAllLocalAndCloudTools()
    {
        using var context = new MijiaMcpContext(Path.Combine(Path.GetTempPath(), "no-such-auth.json"));
        var tools = MijiaTools.Create(context);

        Assert.Equal(16, tools.Count);
        Assert.Equal(
            new[]
            {
                "list_homes", "list_devices", "list_scenes", "list_consumables", "get_device_spec",
                "get_device_properties", "set_device_property", "run_device_action", "run_scene",
                "get_local_status", "discover_devices",
                "get_statistics", "run_speaker_command", "speaker_play", "login", "login_status",
            },
            tools.Select(t => t.Name));

        foreach (var tool in tools)
        {
            Assert.False(string.IsNullOrWhiteSpace(tool.Description));
            Assert.Equal("object", tool.InputSchema["type"]!.GetValue<string>());
        }

        // set_device_property 的必填项声明要正确
        var setTool = tools.First(t => t.Name == "set_device_property");
        var required = setTool.InputSchema["required"]!.AsArray().Select(x => x!.GetValue<string>());
        Assert.Equal(new[] { "prop_name", "value" }, required);
    }

    [Fact]
    public async Task ToolsCall_WithoutAuthFile_ReportsClearError()
    {
        var authPath = Path.Combine(Path.GetTempPath(), "no-such-auth.json");
        if (File.Exists(authPath))
        {
            File.Delete(authPath);
        }

        using var context = new MijiaMcpContext(authPath);
        var tools = MijiaTools.Create(context);
        var server = new McpServer(() => tools);

        var response = await server.HandleAsync(
            """{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":"list_homes"}}""",
            tools);

        var result = response!["result"]!;
        Assert.True(result["isError"]!.GetValue<bool>());
        Assert.Contains("认证文件不存在", result["content"]![0]!["text"]!.GetValue<string>());
    }
}
