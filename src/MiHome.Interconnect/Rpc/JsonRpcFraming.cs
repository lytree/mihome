using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;

namespace MiHome.Interconnect.Rpc;

/// <summary>报文类型。</summary>
public enum JsonRpcMessageKind
{
    Unknown,
    Request,
    Response,
    Event,
}

/// <summary>JSON-RPC 错误（<c>code</c> 保留原始值：标准 -326xx 为数字，旧版业务码也可能是字符串）。</summary>
public sealed record JsonRpcError(string Code, string Message, JsonNode? Data = null);

/// <summary>归一化后的报文（现代信封与旧版 <c>{kind,payload}</c> 都解成这一种）。</summary>
public sealed record JsonRpcMessage(
    JsonRpcMessageKind Kind,
    string? Id = null,
    string? Method = null,
    string? Topic = null,
    JsonNode? Params = null,
    JsonNode? Result = null,
    JsonRpcError? Error = null);

/// <summary>
/// HC 互联帧编解码：4 字节大端长度 + UTF-8 JSON，单帧上限 16 MiB。
/// 解码兼容旧版 <c>{kind:"request|response|event", payload:{...}}</c>，编码只产生现代信封。
/// </summary>
public static class JsonRpcFraming
{
    /// <summary>读取一帧；对端正常关闭返回 null。</summary>
    public static async Task<byte[]?> ReadFrameAsync(Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[4];
        var read = await ReadExactAsync(stream, header, allowEofAtStart: true, cancellationToken).ConfigureAwait(false);
        if (read == 0)
        {
            return null;
        }

        var length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length < 0 || length > InterconnectProtocol.MaxFrameBytes)
        {
            throw new InvalidDataException($"RPC 帧长度非法：{length}");
        }

        if (length == 0)
        {
            return [];
        }

        var payload = new byte[length];
        await ReadExactAsync(stream, payload, allowEofAtStart: false, cancellationToken).ConfigureAwait(false);
        RpcTrace.Inbound(payload);
        return payload;
    }

    /// <summary>写入一帧（头 + 体一次写入，调用方负责串行化同一会话的写操作）。</summary>
    public static async Task WriteFrameAsync(Stream stream, JsonNode node, CancellationToken cancellationToken)
    {
        var payload = Encoding.UTF8.GetBytes(node.ToJsonString());
        if (payload.Length > InterconnectProtocol.MaxFrameBytes)
        {
            throw new InvalidDataException($"RPC 帧超过 {InterconnectProtocol.MaxFrameBytes} 字节：{payload.Length}");
        }

        var frame = new byte[4 + payload.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, payload.Length);
        payload.CopyTo(frame, 4);
        await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        // 落盘放在真正写成功之后，才能反映「确实发出去了」。
        RpcTrace.Outbound(payload);
    }

    /// <summary>解码一帧 UTF-8 JSON。</summary>
    public static JsonRpcMessage Decode(ReadOnlySpan<byte> utf8)
    {
        if (utf8.IsEmpty)
        {
            return new JsonRpcMessage(JsonRpcMessageKind.Unknown);
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(utf8.ToArray());
        }
        catch (JsonException)
        {
            return new JsonRpcMessage(JsonRpcMessageKind.Unknown);
        }

        return Decode(node);
    }

    /// <summary>按 HC 契约的字段映射精确解码。</summary>
    public static JsonRpcMessage Decode(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return new JsonRpcMessage(JsonRpcMessageKind.Unknown);
        }

        if (obj["kind"] is JsonValue kindValue && kindValue.TryGetValue<string>(out var kind))
        {
            if (obj["payload"] is not JsonObject payload)
            {
                return new JsonRpcMessage(JsonRpcMessageKind.Unknown);
            }

            return kind switch
            {
                "request" => DecodeLegacyRequest(obj, payload),
                "response" => DecodeLegacyResponse(obj, payload),
                "event" => DecodeLegacyEvent(payload),
                _ => new JsonRpcMessage(JsonRpcMessageKind.Unknown),
            };
        }

        var id = ReadId(obj);
        var method = ReadString(obj["method"]);
        if (method is not null)
        {
            var parameters = obj["params"] ?? new JsonObject();
            return id is null
                ? new JsonRpcMessage(JsonRpcMessageKind.Event, Topic: method, Params: parameters)
                : new JsonRpcMessage(JsonRpcMessageKind.Request, Id: id, Method: method, Params: parameters);
        }

        if (id is not null && (obj.ContainsKey("result") || obj.ContainsKey("error")))
        {
            return obj.ContainsKey("error")
                ? new JsonRpcMessage(JsonRpcMessageKind.Response, Id: id, Error: DecodeError(obj["error"]))
                : new JsonRpcMessage(JsonRpcMessageKind.Response, Id: id, Result: obj["result"]);
        }

        return new JsonRpcMessage(JsonRpcMessageKind.Unknown);
    }

    public static JsonObject EncodeRequest(string id, string method, JsonNode? parameters)
    {
        var obj = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method,
            ["params"] = parameters ?? new JsonObject(),
        };
        return obj;
    }

    public static JsonObject EncodeResult(string id, JsonNode? result)
        => new()
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["result"] = result ?? new JsonObject(),
        };

    public static JsonObject EncodeError(string id, int code, string message, JsonNode? data = null)
    {
        var error = new JsonObject
        {
            ["code"] = code,
            ["message"] = message,
        };
        if (data is not null)
        {
            error["data"] = data;
        }

        return new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["error"] = error,
        };
    }

    public static JsonObject EncodeEvent(string topic, JsonNode? payload)
        => new()
        {
            ["jsonrpc"] = "2.0",
            ["method"] = topic,
            ["params"] = payload ?? new JsonObject(),
        };

    /// <summary>读取 id（数字也转成字符串；旧版信封允许 id 落在 payload 里）。</summary>
    private static string? ReadId(JsonObject obj)
    {
        var node = obj["id"];
        if (node is null)
        {
            return null;
        }

        return ReadString(node);
    }

    private static JsonRpcMessage DecodeLegacyRequest(JsonObject outer, JsonObject payload)
    {
        var id = ReadId(outer) ?? ReadId(payload);
        var method = ReadString(payload["method"]);
        if (id is null || method is null)
        {
            return new JsonRpcMessage(JsonRpcMessageKind.Unknown);
        }

        return new JsonRpcMessage(
            JsonRpcMessageKind.Request,
            Id: id,
            Method: method,
            Params: payload["params"] ?? new JsonObject());
    }

    private static JsonRpcMessage DecodeLegacyResponse(JsonObject outer, JsonObject payload)
    {
        var id = ReadId(outer) ?? ReadId(payload);
        if (id is null)
        {
            return new JsonRpcMessage(JsonRpcMessageKind.Unknown);
        }

        var failed = payload["ok"] is JsonValue ok && ok.TryGetValue<bool>(out var accepted) && !accepted;
        if (!failed)
        {
            return new JsonRpcMessage(JsonRpcMessageKind.Response, Id: id, Result: payload["result"]);
        }

        var code = ReadString(payload["code"]) ?? "-32000";
        var message = ReadString(payload["error"]) ?? "Native operation failed";
        return new JsonRpcMessage(
            JsonRpcMessageKind.Response,
            Id: id,
            Error: new JsonRpcError(code, message, payload["data"]));
    }

    private static JsonRpcMessage DecodeLegacyEvent(JsonObject payload)
    {
        var topic = ReadString(payload["event"]);
        return topic is null
            ? new JsonRpcMessage(JsonRpcMessageKind.Unknown)
            : new JsonRpcMessage(
                JsonRpcMessageKind.Event,
                Topic: topic,
                Params: payload["data"] ?? new JsonObject());
    }

    private static JsonRpcError DecodeError(JsonNode? node)
    {
        if (node is not JsonObject error)
        {
            return new JsonRpcError("-32000", "Native operation failed");
        }

        var code = ReadString(error["code"]) ?? "-32000";
        var message = ReadString(error["message"]) ?? "Native operation failed";
        return new JsonRpcError(code, message, error["data"]);
    }

    private static string? ReadString(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<string>(out var text))
        {
            return text;
        }

        return value.ToJsonString();
    }

    private static async Task<int> ReadExactAsync(
        Stream stream,
        byte[] buffer,
        bool allowEofAtStart,
        CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                if (offset == 0 && allowEofAtStart)
                {
                    return 0;
                }

                throw new EndOfStreamException("RPC 帧被截断");
            }

            offset += read;
        }

        return offset;
    }
}
