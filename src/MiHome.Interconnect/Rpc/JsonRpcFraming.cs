using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;

namespace MiHome.Interconnect.Rpc;

/// <summary>JSON-RPC 报文类型。</summary>
public enum RpcMessageType
{
    Unknown,
    Request,
    Response,
    Event,
}

/// <summary>RPC 错误体。</summary>
public readonly record struct RpcError(int Code, string Message);

/// <summary>解码后的 RPC 报文。</summary>
public readonly record struct RpcMessage(
    RpcMessageType Type,
    string? Id = null,
    string? Method = null,
    JsonNode? Params = null,
    JsonNode? Result = null,
    RpcError? Error = null);

/// <summary>
/// 4 字节大端长度 + UTF-8 JSON 的帧编解码（FrameCodec.ts）。
/// 单帧上限 16 MiB；超限视为协议异常，断开连接（逆向实现是丢弃整段缓冲）。
/// </summary>
public static class JsonRpcFraming
{
    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = false,
    };

    public static async Task WriteAsync(Stream stream, JsonNode message, CancellationToken cancellationToken = default)
    {
        var payload = Encoding.UTF8.GetBytes(message.ToJsonString(SerializerOptions));
        if (payload.Length > InterconnectProtocol.MaxFrameBytes)
        {
            throw new InvalidDataException(
                $"RPC frame too large: {payload.Length} > {InterconnectProtocol.MaxFrameBytes}");
        }

        var header = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)payload.Length);
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>读取一帧；流结束时返回 null。</summary>
    public static async Task<JsonNode?> ReadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        var header = new byte[4];
        var read = await ReadExactlyAsync(stream, header, cancellationToken).ConfigureAwait(false);
        if (read == 0)
        {
            return null;
        }

        if (read < 4)
        {
            throw new InvalidDataException("RPC frame header truncated");
        }

        var length = (int)BinaryPrimitives.ReadUInt32BigEndian(header);
        if (length > InterconnectProtocol.MaxFrameBytes)
        {
            throw new InvalidDataException(
                $"RPC frame too large: {length} > {InterconnectProtocol.MaxFrameBytes}");
        }

        var payload = new byte[length];
        if (await ReadExactlyAsync(stream, payload, cancellationToken).ConfigureAwait(false) < length)
        {
            throw new InvalidDataException("RPC frame body truncated");
        }

        return JsonNode.Parse(payload);
    }

    private static async Task<int> ReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            offset += read;
        }

        return offset;
    }
}

/// <summary>报文构造与解码；兼容旧版 {kind,payload} 信封。</summary>
public static class RpcEnvelope
{
    public static JsonObject Request(string id, string method, JsonNode? parameters = null) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["method"] = method,
        ["params"] = parameters ?? new JsonObject(),
    };

    public static JsonObject Success(string id, JsonNode? result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["result"] = result ?? new JsonObject(),
    };

    public static JsonObject Failure(string id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message,
        },
    };

    public static JsonObject Event(string topic, JsonNode? payload) => new()
    {
        ["jsonrpc"] = "2.0",
        ["method"] = topic,
        ["params"] = payload ?? new JsonObject(),
    };

    public static RpcMessage Decode(JsonNode? node)
    {
        if (node is not JsonObject message)
        {
            return new RpcMessage(RpcMessageType.Unknown);
        }

        // 旧版宿主：{kind:"request|response|event", payload:{...}}
        if (message["kind"] is JsonValue kindValue && message["payload"] is JsonObject legacy)
        {
            var kind = kindValue.GetValue<string>();
            switch (kind)
            {
                case "request" when legacy["id"] is JsonValue idValue && legacy["method"] is JsonValue methodValue:
                    return new RpcMessage(
                        RpcMessageType.Request,
                        idValue.ToString(),
                        methodValue.ToString(),
                        legacy["params"] as JsonObject);
                case "response" when legacy["id"] is JsonValue idValue:
                {
                    var id = idValue.ToString();
                    var failed = legacy["ok"] is JsonValue okValue && !okValue.GetValue<bool>();
                    if (failed)
                    {
                        return new RpcMessage(
                            RpcMessageType.Response,
                            id,
                            Error: new RpcError(ToInt(legacy["code"]) ?? -32000, ToString(legacy["error"]) ?? "Native operation failed"));
                    }

                    return new RpcMessage(RpcMessageType.Response, id, Result: legacy["result"]);
                }

                case "event" when legacy["event"] is JsonValue topicValue:
                    return new RpcMessage(RpcMessageType.Event, Method: topicValue.ToString(), Params: legacy["data"] ?? new JsonObject());
                default:
                    return new RpcMessage(RpcMessageType.Unknown);
            }
        }

        var idText = message["id"] is JsonValue idNode ? idNode.ToString() : null;
        var methodText = message["method"] is JsonValue methodNode ? methodNode.ToString() : null;

        if (idText is not null && methodText is not null)
        {
            return new RpcMessage(RpcMessageType.Request, idText, methodText, message["params"]);
        }

        if (idText is not null)
        {
            if (message["error"] is JsonObject error)
            {
                return new RpcMessage(
                    RpcMessageType.Response,
                    idText,
                    Error: new RpcError(ToInt(error["code"]) ?? -32000, ToString(error["message"]) ?? "Native operation failed"));
            }

            return new RpcMessage(RpcMessageType.Response, idText, Result: message["result"]);
        }

        if (methodText is not null)
        {
            return new RpcMessage(RpcMessageType.Event, Method: methodText, Params: message["params"]);
        }

        return new RpcMessage(RpcMessageType.Unknown);
    }

    private static int? ToInt(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        return value.GetValueKind() switch
        {
            JsonValueKind.Number => value.GetValue<int>(),
            JsonValueKind.String => int.TryParse(value.GetValue<string>(), out var parsed) ? parsed : null,
            _ => null,
        };
    }

    private static string? ToString(JsonNode? node)
        => node is JsonValue value ? value.ToString() : null;
}
