using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Mcp.Logging;

namespace MiHome.Mcp;

/// <summary>一个 MCP 工具的定义。</summary>
/// <param name="Name">工具名。</param>
/// <param name="Description">给模型看的说明（含参数说明）。</param>
/// <param name="InputSchema">JSON Schema 形式的入参定义。</param>
/// <param name="Handler">执行体，返回文本结果。</param>
public sealed record McpToolDefinition(
    string Name,
    string Description,
    JsonObject InputSchema,
    Func<JsonObject, CancellationToken, Task<string>> Handler);

/// <summary>
/// 极简 MCP（Model Context Protocol）服务器：stdio 上跑 JSON-RPC 2.0，
/// 只实现 <c>initialize</c> / <c>tools/list</c> / <c>tools/call</c> / <c>ping</c>。
/// </summary>
/// <remarks>
/// 之所以不用官方 SDK，是因为它仍在预览期；这里的协议面很小，手写反而更可控，
/// 也方便直接对接到 CLI（<c>mihome mcp</c>）。
/// </remarks>
public sealed class McpServer
{
    /// <summary>协议版本（与 2024-11-05 规范一致）。</summary>
    public const string ProtocolVersion = "2024-11-05";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
    };

    private readonly Func<IReadOnlyList<McpToolDefinition>> _toolsFactory;

    public McpServer(Func<IReadOnlyList<McpToolDefinition>> toolsFactory) =>
        _toolsFactory = toolsFactory;

    /// <summary>服务名，出现在 <c>initialize</c> 的响应里。</summary>
    public string ServerName { get; init; } = "mihome";

    /// <summary>服务版本。</summary>
    public string ServerVersion { get; init; } = "0.3.0";

    /// <summary>运行主循环（一行一条 JSON-RPC 消息）。</summary>
    public async Task RunAsync(Stream input, Stream output, CancellationToken cancellationToken = default)
    {
        using var writer = new StreamWriter(output, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(input, new UTF8Encoding(false), leaveOpen: true);

        var tools = _toolsFactory();

        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            JsonNode? response;
            try
            {
                response = await HandleAsync(line, tools, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // 只记协议层元数据：请求行本身可能带设备参数，不进日志
                AppLog.Error("rpc", ex, "MCP 请求处理失败");
                continue;
            }

            if (response is null)
            {
                continue;
            }

            await writer.WriteLineAsync(response.ToJsonString(JsonOptions)).ConfigureAwait(false);
        }
    }

    /// <summary>处理一条消息；返回 <c>null</c> 表示这是通知、不需要响应。</summary>
    public async Task<JsonNode?> HandleAsync(
        string line,
        IReadOnlyList<McpToolDefinition> tools,
        CancellationToken cancellationToken = default)
    {
        JsonNode? request;
        try
        {
            request = JsonNode.Parse(line);
        }
        catch (JsonException)
        {
            return Error(null, -32700, "Parse error");
        }

        if (request is not JsonObject message)
        {
            return Error(null, -32600, "Invalid Request");
        }

        var id = message["id"]?.DeepClone();
        var method = message["method"]?.GetValue<string>();
        if (string.IsNullOrEmpty(method))
        {
            return id is null ? null : Error(id, -32600, "Invalid Request");
        }

        // 通知（没有 id）不返回结果
        if (id is null && method.StartsWith("notifications/", StringComparison.Ordinal))
        {
            return null;
        }

        var parameters = message["params"] as JsonObject ?? new JsonObject();

        return method switch
        {
            "initialize" => Result(id, new JsonObject
            {
                ["protocolVersion"] = ProtocolVersion,
                ["capabilities"] = new JsonObject
                {
                    ["tools"] = new JsonObject { ["listChanged"] = false },
                },
                ["serverInfo"] = new JsonObject
                {
                    ["name"] = ServerName,
                    ["version"] = ServerVersion,
                },
            }),

            "ping" => Result(id, new JsonObject()),

            "tools/list" => Result(id, new JsonObject
            {
                ["tools"] = new JsonArray(tools.Select(tool => (JsonNode)new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["inputSchema"] = tool.InputSchema.DeepClone(),
                }).ToArray()),
            }),

            "tools/call" => await CallToolAsync(id, parameters, tools, cancellationToken).ConfigureAwait(false),

            _ => Error(id, -32601, $"Method not found: {method}"),
        };
    }

    private static async Task<JsonNode?> CallToolAsync(
        JsonNode? id,
        JsonObject parameters,
        IReadOnlyList<McpToolDefinition> tools,
        CancellationToken cancellationToken)
    {
        var name = parameters["name"]?.GetValue<string>();
        var tool = tools.FirstOrDefault(t => t.Name == name);
        if (tool is null)
        {
            AppLog.Warn("tools/call", "未知工具 {Tool}", name ?? "(空)");
            return Error(id, -32602, $"Unknown tool: {name}");
        }

        // JSON-RPC id 作为 operationId：一次调用在日志里可以串起来
        var requestId = id?.ToJsonString() ?? "-";
        var arguments = parameters["arguments"] as JsonObject ?? new JsonObject();
        AppLog.InfoWithId("tools/call", requestId, "调用工具 {Tool}", tool.Name);
        try
        {
            var text = await tool.Handler(arguments, cancellationToken).ConfigureAwait(false);
            AppLog.InfoWithId("tools/call", requestId, "工具 {Tool} 调用完成", tool.Name);
            return Result(id, new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = text,
                }),
                ["isError"] = false,
            });
        }
        catch (Exception ex)
        {
            AppLog.Error("tools/call", ex, "工具 {Tool} 执行失败（request {RequestId}）", tool.Name, requestId);
            // MCP 约定：工具自身失败放进 isError 的内容里，而不是 JSON-RPC 错误
            return Result(id, new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = ex.Message,
                }),
                ["isError"] = true,
            });
        }
    }

    private static JsonObject Result(JsonNode? id, JsonNode result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["result"] = result,
    };

    private static JsonObject Error(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message,
        },
    };
}
