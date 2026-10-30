using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MiHome.Web;

/// <summary>
/// 访问令牌鉴权。
///
/// 只监听回环时默认关闭（本机浏览器每次输令牌没有意义）；一旦 <c>--listen</c> 里有非回环地址，
/// 就自动启用并要求令牌。令牌优先取 <c>--token</c>，否则读数据目录下的 <c>access.json</c>，
/// 都没有就生成一个 32 位随机串落盘。
///
/// 浏览器拿到的 Cookie 不是令牌本身，而是 HMAC-SHA256(令牌) —— 这样 Cookie 被别处看到也换不回
/// 令牌，且服务重启后 Cookie 仍然有效（无状态，不需要会话表）。
/// </summary>
public sealed class AccessControl
{
    /// <summary>浏览器保存凭据的 Cookie 名。</summary>
    public const string CookieName = "mihome_access";

    /// <summary>用 URL 参数首次换取 Cookie 的参数名。</summary>
    public const string QueryName = "token";

    private const string FileName = "access.json";
    private static readonly byte[] CookieSalt = Encoding.UTF8.GetBytes("mihome-web-access-cookie-v1");
    private static readonly JsonSerializerOptions FileJson = new() { WriteIndented = true };

    private readonly string _path;

    public AccessControl(PlatformOptions options)
    {
        _path = Path.Combine(options.ResolveDataDirectory(), FileName);
        LoopbackOnly = IsLoopbackOnly(options.Listen);

        if (!string.IsNullOrWhiteSpace(options.AuthToken))
        {
            // 显式给了令牌就一定要用：哪怕只监听本机，用户既然配了就是想看到它生效
            Token = options.AuthToken.Trim();
            if (Token.Length < 8)
            {
                throw new ArgumentException("访问令牌至少 8 个字符", nameof(options));
            }

            Required = true;
        }
        else if (options.DisableAuth)
        {
            Token = string.Empty;
            Required = false;
        }
        else
        {
            Required = !LoopbackOnly;
            Token = Required ? LoadOrCreate() : string.Empty;
        }

        CookieValue = Token.Length == 0 ? string.Empty : Derive(Token);
    }

    /// <summary>是否要求访问令牌。</summary>
    public bool Required { get; }

    /// <summary>监听地址是否只有回环。</summary>
    public bool LoopbackOnly { get; }

    /// <summary>令牌明文，只在启动横幅里输出给用户复制。</summary>
    public string Token { get; }

    /// <summary>Cookie 里实际保存的值（由令牌派生，不含明文）。</summary>
    public string CookieValue { get; }

    /// <summary>令牌文件路径。</summary>
    public string FilePath => _path;

    /// <summary>静态资源与鉴权接口本身不需要令牌。</summary>
    public static bool IsPublicPath(PathString path)
        => !path.StartsWithSegments("/api") || path.StartsWithSegments("/api/auth");

    /// <summary>当前请求是否已经通过令牌校验。</summary>
    public bool IsAuthorized(HttpContext context)
    {
        if (!Required)
        {
            return true;
        }

        var cookie = context.Request.Cookies[CookieName];
        return MatchesCookie(cookie);
    }

    /// <summary>输入的令牌是否正确（固定时间比较，避免按字节泄露）。</summary>
    public bool Matches(string? candidate)
        => candidate is not null && MatchesCookie(DeriveOrEmpty(candidate.Trim()));

    private bool MatchesCookie(string? cookieValue)
        => cookieValue is { Length: > 0 }
           && CookieValue.Length == cookieValue.Length
           && CryptographicOperations.FixedTimeEquals(
               Encoding.UTF8.GetBytes(CookieValue),
               Encoding.UTF8.GetBytes(cookieValue));

    /// <summary>登录成功后写入 Cookie。</summary>
    public void SignIn(HttpContext context)
    {
        if (!Required)
        {
            return;
        }

        context.Response.Cookies.Append(CookieName, CookieValue, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            Secure = context.Request.IsHttps,
            MaxAge = TimeSpan.FromDays(30),
        });
    }

    /// <summary>退出：只清浏览器 Cookie，令牌本身仍然有效。</summary>
    public void SignOut(HttpContext context)
        => context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/" });

    /// <summary>给前端的机会：是否需要令牌、当前是否已通过、是不是只监听了本机。</summary>
    public object Status(HttpContext context)
        => new { Required, Authenticated = IsAuthorized(context), LoopbackOnly };

    // ------------------------------------------------------------ 监听地址

    /// <summary>监听地址是否全部是回环（<c>localhost</c> / <c>127.x</c> / <c>::1</c>）。</summary>
    public static bool IsLoopbackOnly(string? listen)
    {
        if (string.IsNullOrWhiteSpace(listen))
        {
            return true;
        }

        var seen = false;
        foreach (var raw in listen.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // 解析不了的写法（例如 "*:5080"）按「对外」处理：宁可多要一次令牌
            if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri))
            {
                return false;
            }

            seen = true;
            if (!IsLoopbackHost(uri.Host))
            {
                return false;
            }
        }

        return seen;
    }

    /// <summary>单个主机名是否回环。</summary>
    public static bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var trimmed = host.StartsWith('[') && host.EndsWith(']') ? host[1..^1] : host;
        return IPAddress.TryParse(trimmed, out var ip) && IPAddress.IsLoopback(ip);
    }

    // ------------------------------------------------------------ 令牌存取

    private string LoadOrCreate()
    {
        try
        {
            if (File.Exists(_path))
            {
                var stored = JsonSerializer.Deserialize<AccessFile>(File.ReadAllText(_path), FileJson)?.Token?.Trim();
                if (stored is { Length: >= 8 })
                {
                    return stored;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // 文件损坏或被占用：当成没有，重新生成一份覆盖掉
        }

        var token = NewToken();
        TrySave(token);
        return token;
    }

    private void TrySave(string token)
    {
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(_path, JsonSerializer.Serialize(new AccessFile(token, DateTimeOffset.UtcNow), FileJson));

            // 令牌等于密码，Unix 上收到 600；Windows 交给用户目录 ACL
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(_path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 写不进去也照常启动：本次运行用内存里的令牌，用户能从横幅看到
        }
    }

    /// <summary>生成 24 字节随机量，Base64Url 后是 32 个字符。</summary>
    public static string NewToken()
        => Base64Url(RandomNumberGenerator.GetBytes(24));

    private static string Derive(string token)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(token));
        return Base64Url(hmac.ComputeHash(CookieSalt));
    }

    private static string DeriveOrEmpty(string token)
        => token.Length == 0 ? string.Empty : Derive(token);

    private static string Base64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record AccessFile(string Token, DateTimeOffset CreatedAt);
}

/// <summary>
/// 登录失败节流：同一来源连续输错就短暂锁定，避免对着 401 页面蛮力猜令牌。
/// 只记失败次数，不记令牌内容。
/// </summary>
public sealed class AccessThrottle
{
    private readonly int _maxFailures;
    private readonly TimeSpan _window;
    private readonly TimeSpan _penalty;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public AccessThrottle(int maxFailures = 5, TimeSpan? window = null, TimeSpan? penalty = null)
    {
        _maxFailures = Math.Max(1, maxFailures);
        _window = window ?? TimeSpan.FromMinutes(10);
        _penalty = penalty ?? TimeSpan.FromSeconds(60);
    }

    /// <summary>来源当前是否处于锁定中。</summary>
    public bool Blocked(string key, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var entry))
            {
                return false;
            }

            if (entry.BlockedUntil > now)
            {
                return true;
            }

            if (entry.BlockedUntil != default)
            {
                // 锁定结束：清空计数重新开始
                _entries.Remove(key);
            }

            return false;
        }
    }

    /// <summary>记一次失败；达到阈值就进入锁定。</summary>
    public void RecordFailure(string key, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var entry))
            {
                entry = new Entry { WindowStart = now };
                _entries[key] = entry;
            }
            else if (now - entry.WindowStart > _window)
            {
                // 窗口过期，重新数
                entry.Failures = 0;
                entry.WindowStart = now;
            }

            entry.Failures++;
            if (entry.Failures >= _maxFailures)
            {
                entry.BlockedUntil = now + _penalty;
            }
        }
    }

    /// <summary>登录成功后清掉计数。</summary>
    public void Reset(string key)
    {
        lock (_gate)
        {
            _entries.Remove(key);
        }
    }

    private sealed class Entry
    {
        public int Failures;
        public DateTimeOffset WindowStart;
        public DateTimeOffset BlockedUntil;
    }
}

/// <summary>鉴权中间件：静态资源放行，接口逐个校验。</summary>
public sealed class AccessMiddleware
{
    private readonly RequestDelegate _next;
    private readonly AccessControl _access;
    private readonly ILogger<AccessMiddleware> _log;

    public AccessMiddleware(RequestDelegate next, AccessControl access, ILogger<AccessMiddleware> log)
    {
        _next = next;
        _access = access;
        _log = log;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!_access.Required || _access.IsAuthorized(context))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        // 手机上没有方便输令牌的输入框，支持先用 ?token= 打开一次换取 Cookie。
        // 这一步必须排在「静态资源放行」之前，否则首页会直接把令牌参数忽略掉。
        var fromQuery = context.Request.Query[AccessControl.QueryName].ToString();
        if (fromQuery.Length > 0 && _access.Matches(fromQuery))
        {
            _access.SignIn(context);

            if (context.Request.Path.StartsWithSegments("/api"))
            {
                await _next(context).ConfigureAwait(false);
                return;
            }

            // 跳回不带令牌的同一个地址：免得地址栏与历史记录里留着令牌
            context.Response.Redirect(WithoutToken(context.Request));
            return;
        }

        if (AccessControl.IsPublicPath(context.Request.Path))
        {
            // 页面与前端脚本放行：前端会显示令牌输入框
            await _next(context).ConfigureAwait(false);
            return;
        }

        if (fromQuery.Length > 0)
        {
            _log.LogInformation("拒绝访问令牌不正确的请求：{Path}", context.Request.Path);
        }

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response
            .WriteAsJsonAsync(new { error = "需要访问令牌", code = "token_required" })
            .ConfigureAwait(false);
    }

    private static string WithoutToken(HttpRequest request)
    {
        var kept = new List<string>();
        foreach (var pair in request.Query)
        {
            if (string.Equals(pair.Key, AccessControl.QueryName, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var value in pair.Value)
            {
                kept.Add($"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(value ?? string.Empty)}");
            }
        }

        return request.Path + (kept.Count == 0 ? string.Empty : "?" + string.Join("&", kept));
    }
}
