using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiHome.Cloud;

/// <summary>
/// 米家账号的登录凭据。
/// </summary>
public sealed class MiAuthData
{
    /// <summary>客户端 User-Agent，首次使用时随机生成并复用。</summary>
    [JsonPropertyName("ua")]
    public string? UserAgent { get; set; }

    /// <summary>设备标识（PassportDeviceId），首次使用时随机生成并复用。</summary>
    [JsonPropertyName("deviceId")]
    public string? DeviceId { get; set; }

    /// <summary>设备指纹中的 pass_o 字段。</summary>
    [JsonPropertyName("pass_o")]
    public string? PassO { get; set; }

    /// <summary>服务端下发、用于派生签名密钥的 ssecurity。</summary>
    [JsonPropertyName("ssecurity")]
    public string? SSecurity { get; set; }

    [JsonPropertyName("userId")]
    public string? UserId { get; set; }

    [JsonPropertyName("cUserId")]
    public string? CUserId { get; set; }

    [JsonPropertyName("serviceToken")]
    public string? ServiceToken { get; set; }

    [JsonPropertyName("passToken")]
    public string? PassToken { get; set; }

    [JsonPropertyName("psecurity")]
    public string? PSecurity { get; set; }

    [JsonPropertyName("nonce")]
    public string? Nonce { get; set; }

    /// <summary>过期时间（Unix 毫秒）。</summary>
    [JsonPropertyName("expireTime")]
    public long? ExpireTime { get; set; }

    /// <summary>保存时间（Unix 毫秒）。</summary>
    [JsonPropertyName("saveTime")]
    public long? SaveTime { get; set; }

    /// <summary>其他字段（主要是登录过程中服务端下发的 cookie），原样保留。</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Additional { get; set; }

    /// <summary>强类型字段的 JSON 名称：扩展字典里不允许再出现同名键。</summary>
    internal static readonly HashSet<string> ReservedNames = new(StringComparer.Ordinal)
    {
        "ua",
        "deviceId",
        "pass_o",
        "ssecurity",
        "userId",
        "cUserId",
        "serviceToken",
        "passToken",
        "psecurity",
        "nonce",
        "expireTime",
        "saveTime",
    };

    /// <summary>清掉与强类型字段同名的扩展条目（旧凭据文件里 cookie 曾把同名键写重）。</summary>
    internal void NormalizeExtras()
    {
        if (Additional is null || Additional.Count == 0)
        {
            return;
        }

        foreach (var key in Additional.Keys.Where(ReservedNames.Contains).ToArray())
        {
            Additional.Remove(key);
        }
    }

    /// <summary>过期时间。</summary>
    [JsonIgnore]
    public DateTimeOffset? ExpiresAt => ExpireTime is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;

    /// <summary>是否具备调用云 API 所需的最小字段集合。</summary>
    [JsonIgnore]
    public bool IsComplete =>
        !string.IsNullOrEmpty(UserAgent)
        && !string.IsNullOrEmpty(SSecurity)
        && !string.IsNullOrEmpty(UserId)
        && !string.IsNullOrEmpty(CUserId)
        && !string.IsNullOrEmpty(ServiceToken);

    /// <summary>读取扩展字段（如登录下发的 cookie）。</summary>
    public string? GetExtra(string key)
        => Additional is not null && Additional.TryGetValue(key, out var value) ? value.ToString() : null;

    /// <summary>写入扩展字段。</summary>
    public void SetExtra(string key, string? value)
    {
        Additional ??= new Dictionary<string, JsonElement>();
        Additional[key] = JsonSerializer.SerializeToElement(value);
    }
}
