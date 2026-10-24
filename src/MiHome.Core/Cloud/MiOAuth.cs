using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using MiHome.Json;

namespace MiHome.Cloud;

/// <summary>
/// 米家 OAuth 2.0 授权参数。
/// </summary>
/// <remarks>
/// 云 MQTT 通道使用 OAuth 2.0 的 access_token 作为 MQTT 密码，
/// 与米家 App 的 <c>serviceToken</c>（HTTP 私有 API）是两套独立凭据，互不影响。
/// <para>
/// <c>client_id</c> 与 <c>redirect_uri</c> 由小米 OAuth 服务登记，普通开发者无法自行注册，
/// 因此这里采用的是小米官方集成登记的那一组值：回调地址本身不需要真的能打开，
/// 只要能从浏览器地址栏里把 <c>?code=</c> 复制回来即可。
/// </para>
/// </remarks>
public sealed class MiOAuthOptions
{
    /// <summary>小米 OAuth 2.0 服务的公开 client_id。</summary>
    public const string DefaultClientId = "2882303761520251711";

    /// <summary>OAuth 客户端 ID。</summary>
    public string ClientId { get; set; } = DefaultClientId;

    /// <summary>回调地址（须与 client_id 登记的一致）。</summary>
    public string RedirectUri { get; set; } = "http://homeassistant.local:8123";

    /// <summary>授权页地址。</summary>
    public string AuthUrl { get; set; } = "https://account.xiaomi.com/oauth2/authorize";

    /// <summary>OAuth 接口主机（区域前缀由 <see cref="CloudServer"/> 决定，非中国大陆时拼接）。</summary>
    public string ApiHost { get; set; } = "ha.api.io.mi.com";

    /// <summary>数据中心：<c>cn</c> / <c>de</c> / <c>i2</c> / <c>ru</c> / <c>sg</c> / <c>us</c>。</summary>
    public string CloudServer { get; set; } = "cn";

    /// <summary>MQTT broker 端口。</summary>
    public int BrokerPort { get; set; } = 8883;

    /// <summary>客户端标识前缀，最终形态为 <c>{ClientName}.{uuid}</c>。</summary>
    public string ClientName { get; set; } = "mihome-net";

    /// <summary>请求超时。</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>User-Agent；为空时自动生成。</summary>
    public string? UserAgent { get; set; }

    /// <summary>MQTT broker 主机名：<c>{region}-ha.mqtt.io.mi.com</c>。</summary>
    public string BrokerHost => $"{CloudServer}-ha.mqtt.io.mi.com";

    /// <summary>OAuth 接口主机（非 <c>cn</c> 区域带前缀）。</summary>
    public string EffectiveApiHost => string.Equals(CloudServer, "cn", StringComparison.OrdinalIgnoreCase)
        ? ApiHost
        : $"{CloudServer}.{ApiHost}";
}

/// <summary>OAuth 2.0 令牌。</summary>
public sealed class MiOAuthToken
{
    /// <summary>访问令牌，同时用作 MQTT 密码。</summary>
    public required string AccessToken { get; init; }

    /// <summary>刷新令牌。</summary>
    public string? RefreshToken { get; init; }

    /// <summary>过期时间（已按 70% 折减，提前刷新）。</summary>
    public DateTimeOffset ExpiresAt { get; init; }

    /// <summary>是否已过期。</summary>
    public bool IsExpired => DateTimeOffset.UtcNow >= ExpiresAt;

    /// <summary>剩余有效期。</summary>
    public TimeSpan Remaining => ExpiresAt - DateTimeOffset.UtcNow;

    /// <inheritdoc />
    public override string ToString()
        => $"OAuth 令牌（{AccessToken[..Math.Min(6, AccessToken.Length)]}…，剩余 {Remaining.TotalMinutes:F0} 分钟）";
}

/// <summary>
/// 米家 OAuth 2.0 客户端：构造授权链接、用授权码换令牌、刷新令牌、读写本地凭据。
/// </summary>
/// <remarks>
/// 令牌与 HTTP API 的凭据共用同一份 <c>auth.json</c>，存放在 <c>oauth.*</c> 扩展字段里，
/// 所以 <see cref="AuthStore.Delete"/> 会同时清掉两者。
/// </remarks>
public sealed class MiOAuthClient : IDisposable
{
    private const string AccessTokenKey = "oauth.access_token";
    private const string RefreshTokenKey = "oauth.refresh_token";
    private const string ExpiresAtKey = "oauth.expires_at";
    private const string DeviceIdKey = "oauth.device_id";

    private readonly MiOAuthOptions _options;
    private readonly AuthStore _store;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    /// <summary>创建 OAuth 客户端。</summary>
    /// <param name="options">授权参数。</param>
    /// <param name="store">凭据存储，默认使用 <see cref="AuthStore.DefaultPath"/>。</param>
    /// <param name="httpClient">外部 HttpClient，便于测试或复用连接池。</param>
    public MiOAuthClient(MiOAuthOptions? options = null, AuthStore? store = null, HttpClient? httpClient = null)
    {
        _options = options ?? new MiOAuthOptions();
        _store = store ?? new AuthStore();
        _ownsHttp = httpClient is null;
        _http = httpClient ?? new HttpClient { Timeout = _options.RequestTimeout };

        Load();
    }

    /// <summary>授权参数。</summary>
    public MiOAuthOptions Options => _options;

    /// <summary>凭据文件路径。</summary>
    public string AuthFilePath => _store.FilePath;

    /// <summary>当前令牌；未授权时为 <c>null</c>。</summary>
    public MiOAuthToken? Token { get; private set; }

    /// <summary>是否持有可用令牌（不论是否过期）。</summary>
    public bool HasToken => Token is not null;

    /// <summary>设备标识，形如 <c>mihome-net.{uuid}</c>，首次调用时生成并持久化。</summary>
    public string DeviceId
    {
        get
        {
            if (_deviceId is not null)
            {
                return _deviceId;
            }

            var saved = _store.Load()?.GetExtra(DeviceIdKey);
            _deviceId = string.IsNullOrWhiteSpace(saved)
                ? $"{_options.ClientName}.{Guid.NewGuid():N}"
                : saved!;

            if (string.IsNullOrWhiteSpace(saved))
            {
                PersistDeviceId(_deviceId);
            }

            return _deviceId;
        }
    }

    /// <summary>OAuth <c>state</c>：由设备标识派生的稳定值，用于校验回调。</summary>
    public string State => Convert.ToHexString(
            SHA1.HashData(Encoding.UTF8.GetBytes($"d={DeviceId}")))
        .ToLowerInvariant();

    private string? _deviceId;

    /// <summary>
    /// 构造授权链接：用户在浏览器打开并登录后，会被重定向到 <see cref="MiOAuthOptions.RedirectUri"/>，
    /// 地址栏里带着 <c>?code=…</c>。
    /// </summary>
    public string BuildAuthorizeUrl(string? state = null)
    {
        var parameters = new (string Key, string Value)[]
        {
            ("redirect_uri", _options.RedirectUri),
            ("client_id", _options.ClientId),
            ("response_type", "code"),
            ("device_id", DeviceId),
            ("state", state ?? State),
            ("skip_confirm", "true"),
        };

        var query = string.Join(
            "&",
            parameters.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));

        return $"{_options.AuthUrl}?{query}";
    }

    /// <summary>
    /// 从回调地址（或用户直接粘贴的授权码）中提取 <c>code</c>。
    /// 无法识别时返回 <c>null</c>。
    /// </summary>
    public static string? ExtractCode(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var text = input.Trim();
        var index = text.IndexOf("code=", StringComparison.Ordinal);
        if (index < 0)
        {
            // 直接粘贴的授权码：不含空白与 URL 分隔符
            return text.All(c => !char.IsWhiteSpace(c) && c is not ('/' or ':' or '?' or '&'))
                ? text
                : null;
        }

        var value = text[(index + 5)..];
        var end = value.IndexOfAny(new[] { '&', '#', ' ' });
        if (end >= 0)
        {
            value = value[..end];
        }

        var code = Uri.UnescapeDataString(value);
        return string.IsNullOrWhiteSpace(code) ? null : code;
    }

    /// <summary>用授权码换取令牌，并写入本地凭据。</summary>
    public async Task<MiOAuthToken> ExchangeCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new ArgumentException("授权码不能为空", nameof(code));
        }

        var data = new JsonObject
        {
            ["client_id"] = ClientIdNode(),
            ["redirect_uri"] = _options.RedirectUri,
            ["code"] = code.Trim(),
            ["device_id"] = DeviceId,
        };

        return await RequestTokenAsync(data, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>用刷新令牌续期。</summary>
    public async Task<MiOAuthToken> RefreshAsync(CancellationToken cancellationToken = default)
    {
        Load();
        if (Token?.RefreshToken is not { Length: > 0 } refreshToken)
        {
            throw new MiLoginException(-1, "没有刷新令牌，请重新授权（mihome login --oauth）");
        }

        var data = new JsonObject
        {
            ["client_id"] = ClientIdNode(),
            ["redirect_uri"] = _options.RedirectUri,
            ["refresh_token"] = refreshToken,
        };

        return await RequestTokenAsync(data, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 取可用令牌：未加载时读磁盘，快过期时自动刷新。
    /// </summary>
    public async Task<MiOAuthToken> GetTokenAsync(CancellationToken cancellationToken = default)
    {
        if (Token is null)
        {
            Load();
        }

        if (Token is null)
        {
            throw new MiLoginException(-1, "尚未完成 OAuth 授权，请先运行 mihome login --oauth");
        }

        if (!Token.IsExpired)
        {
            return Token;
        }

        return await RefreshAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>从磁盘读取令牌，返回是否存在。</summary>
    public bool Load()
    {
        var auth = _store.Load();
        if (auth is null)
        {
            return false;
        }

        var access = auth.GetExtra(AccessTokenKey);
        if (string.IsNullOrWhiteSpace(access))
        {
            return false;
        }

        var expiresAt = long.TryParse(auth.GetExtra(ExpiresAtKey), out var ms)
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms)
            : DateTimeOffset.UtcNow;

        Token = new MiOAuthToken
        {
            AccessToken = access!,
            RefreshToken = auth.GetExtra(RefreshTokenKey),
            ExpiresAt = expiresAt,
        };

        _deviceId = auth.GetExtra(DeviceIdKey);
        return true;
    }

    /// <summary>清除本地令牌（不影响 HTTP API 凭据）。</summary>
    public void Clear()
    {
        var auth = _store.Load();
        if (auth?.Additional is null)
        {
            Token = null;
            return;
        }

        auth.Additional.Remove(AccessTokenKey);
        auth.Additional.Remove(RefreshTokenKey);
        auth.Additional.Remove(ExpiresAtKey);
        _store.Save(auth);
        Token = null;
    }

    private async Task<MiOAuthToken> RequestTokenAsync(JsonObject data, CancellationToken cancellationToken)
    {
        var url = $"https://{_options.EffectiveApiHost}/app/v2/ha/oauth/get_token"
                  + $"?data={Uri.EscapeDataString(data.ToJsonString(JsonDefaults.Compact))}";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", ResolveUserAgent());
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if ((int)response.StatusCode == 401)
        {
            throw new MiLoginException(401, "OAuth 授权已失效，请重新授权（mihome login --oauth）");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new MiLoginException((int)response.StatusCode, $"OAuth 接口返回 HTTP {(int)response.StatusCode}：{Truncate(body)}");
        }

        JsonObject? json;
        try
        {
            json = JsonNode.Parse(body) as JsonObject;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new MiLoginException(-1, $"OAuth 响应不是合法 JSON：{Truncate(body)}");
        }

        var code = json?["code"]?.GetValue<int>() ?? -1;
        if (code != 0 || json?["result"] is not JsonObject result)
        {
            throw new MiLoginException(code, json?["message"]?.ToString() ?? Truncate(body));
        }

        var accessToken = result["access_token"]?.ToString();
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            throw new MiLoginException(-1, $"OAuth 响应缺少 access_token：{Truncate(body)}");
        }

        var expiresIn = result["expires_in"]?.GetValue<long>() ?? 0;
        var token = new MiOAuthToken
        {
            AccessToken = accessToken!,
            RefreshToken = result["refresh_token"]?.ToString(),
            // 按 70% 折减，避免临界时刻被服务端拒绝
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, expiresIn * 0.7)),
        };

        Persist(token);
        return token;
    }

    /// <summary>
    /// 用证书签名请求（CSR）向云端换取中枢网关的客户端证书。
    /// </summary>
    /// <param name="csrPem">PEM 格式的 CSR。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>PEM 格式的客户端证书。</returns>
    /// <remarks>
    /// 接口为 <c>POST https://{apiHost}/app/v2/ha/oauth/get_central_crt</c>，请求体
    /// <c>{"csr":"&lt;base64(CSR PEM)&gt;"}</c>；鉴权头是 <c>Authorization: Bearer{access_token}</c>
    /// （官方实现在 Bearer 与令牌之间<b>没有空格</b>），另外需要 <c>X-Client-BizId: haapi</c> 与 <c>X-Client-AppId</c>。
    /// </remarks>
    public async Task<string> GetCentralCertificateAsync(
        string csrPem,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(csrPem))
        {
            throw new ArgumentException("CSR 不能为空", nameof(csrPem));
        }

        var token = await GetTokenAsync(cancellationToken).ConfigureAwait(false);
        var host = _options.EffectiveApiHost;

        var data = new JsonObject
        {
            ["csr"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(csrPem)),
        };

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"https://{host}/app/v2/ha/oauth/get_central_crt");

        request.Headers.TryAddWithoutValidation("Host", host);
        request.Headers.TryAddWithoutValidation("X-Client-BizId", "haapi");
        request.Headers.TryAddWithoutValidation("X-Client-AppId", _options.ClientId);
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer{token.AccessToken}");
        request.Headers.TryAddWithoutValidation("User-Agent", ResolveUserAgent());
        request.Content = new StringContent(
            data.ToJsonString(JsonDefaults.Compact),
            Encoding.UTF8,
            "application/json");

        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if ((int)response.StatusCode == 401)
        {
            throw new MiLoginException(401, "OAuth 授权已失效，请重新授权（mihome login --oauth）");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new MiLoginException(
                (int)response.StatusCode,
                $"证书签发接口返回 HTTP {(int)response.StatusCode}：{Truncate(body)}");
        }

        JsonObject? json;
        try
        {
            json = JsonNode.Parse(body) as JsonObject;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new MiLoginException(-1, $"证书签发响应不是合法 JSON：{Truncate(body)}");
        }

        var code = json?["code"]?.GetValue<int>() ?? -1;
        var cert = (json?["result"] as JsonObject)?["cert"]?.ToString();

        if (code != 0 || string.IsNullOrWhiteSpace(cert))
        {
            throw new MiLoginException(
                code,
                json?["message"]?.ToString() ?? $"证书签发失败：{Truncate(body)}");
        }

        return cert!;
    }

    private void Persist(MiOAuthToken token)
    {
        var auth = _store.Load() ?? new MiAuthData();
        auth.SetExtra(AccessTokenKey, token.AccessToken);
        auth.SetExtra(RefreshTokenKey, token.RefreshToken);
        auth.SetExtra(ExpiresAtKey, token.ExpiresAt.ToUnixTimeMilliseconds().ToString());
        auth.SetExtra(DeviceIdKey, DeviceId);
        _store.Save(auth);

        Token = token;
    }

    private void PersistDeviceId(string deviceId)
    {
        var auth = _store.Load() ?? new MiAuthData();
        auth.SetExtra(DeviceIdKey, deviceId);
        _store.Save(auth);
    }

    private JsonNode ClientIdNode()
        => long.TryParse(_options.ClientId, out var numeric)
            ? JsonValue.Create(numeric)
            : JsonValue.Create(_options.ClientId);

    private string ResolveUserAgent()
        => _options.UserAgent
           ?? _store.Load()?.UserAgent
           ?? $"MiHome.NET/0.1 ({Environment.OSVersion.VersionString}) client/{DeviceId}";

    private static string Truncate(string text, int max = 300)
        => text.Length <= max ? text : text[..max] + "…";

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }
}
