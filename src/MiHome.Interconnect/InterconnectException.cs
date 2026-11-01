using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;

namespace MiHome.Interconnect;

/// <summary>互联 RPC 业务异常：带逆向契约里的错误码（NATIVE_HOST_NOT_READY 等）。</summary>
public sealed class InterconnectException : Exception
{
    public InterconnectException(string code, string message, JsonNode? data = null)
        : base($"[{code}] {message}")
    {
        Code = code;
        Data = data;
    }

    public string Code { get; }

    public new JsonNode? Data { get; }

    public bool IsRetryable => InterconnectErrors.IsRetryable(Code);
}
