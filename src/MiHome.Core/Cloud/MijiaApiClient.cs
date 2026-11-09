using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Cloud.Models;
using MiHome.Json;

namespace MiHome.Cloud;

/// <summary>米家云客户端配置。</summary>
public sealed class MijiaApiOptions
{
    /// <summary>凭据文件路径；为 <c>null</c> 时使用 <see cref="AuthStore.DefaultPath"/>。传入目录则使用其中的 <c>auth.json</c>。</summary>
    public string? AuthFilePath { get; set; }

    /// <summary>区域语言，形如 <c>zh_CN</c>、<c>en_US</c>。为 <c>null</c> 时取系统区域。</summary>
    public string? Locale { get; set; }

    /// <summary>米家 App 业务 API 根地址。</summary>
    public string ApiBaseUrl { get; set; } = "https://api.mijia.tech/app";

    /// <summary>二维码长轮询登录地址。</summary>
    public string LoginUrl { get; set; } = "https://account.xiaomi.com/longPolling/loginUrl";

    /// <summary>普通请求超时。</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>单次长轮询请求的超时；超时后会继续重试，直到二维码过期（<see cref="QrLoginSession.Timeout"/>）。</summary>
    public TimeSpan LongPollingTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>每次请求前是否校验 Token（失败则自动刷新）。</summary>
    public bool ValidateTokenBeforeRequest { get; set; } = true;

    /// <summary>Token 有效性检查结果的缓存时长。</summary>
    public TimeSpan AvailableCacheDuration { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// 头像缓存目录；为 <c>null</c> 时放在凭据文件同级的 <c>avatars</c> 目录。
    /// </summary>
    public string? AvatarCacheDirectory { get; set; }
}

/// <summary>扫码登录会话（二维码已生成、尚未确认）。</summary>
public sealed class QrLoginSession
{
    internal QrLoginSession(
        string loginUrl,
        string qrImageUrl,
        string longPollingUrl,
        TimeSpan timeout,
        TimeSpan pollInterval)
    {
        LoginUrl = loginUrl;
        QrImageUrl = qrImageUrl;
        LongPollingUrl = longPollingUrl;
        Timeout = timeout;
        PollInterval = pollInterval;
    }

    /// <summary>二维码内容（把该字符串编码成二维码，用米家 App 扫描）。</summary>
    public string LoginUrl { get; }

    /// <summary>服务端提供的二维码图片地址。</summary>
    public string QrImageUrl { get; }

    /// <summary>轮询地址：优先用服务端下发的短轮询 <c>sl</c>，没有才退回长轮询 <c>lp</c>。</summary>
    public string LongPollingUrl { get; }

    /// <summary>二维码有效期（服务端 <c>timeout</c>，缺省 5 分钟）；到点还没确认就算过期。</summary>
    public TimeSpan Timeout { get; }

    /// <summary>两次轮询之间的间隔（服务端 <c>timeInterval</c>，缺省 1 秒）。</summary>
    public TimeSpan PollInterval { get; }
}

/// <summary>
/// 米家云 API 客户端。
/// </summary>
/// <remarks>
/// 支持二维码登录、Token 自动刷新，以及家庭/设备/场景/耗材查询、MIoT 属性读写、动作执行、统计数据。
/// 凭据字段与米家 App 写出的 <c>auth.json</c> 一致，可直接复用已有文件。
/// </remarks>
public sealed class MijiaApiClient : IDisposable
{
    private readonly MijiaApiOptions _options;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private HttpClient? _noRedirectHttp;
    private readonly CookieContainer _cookies = new();
    private readonly AuthStore _authStore;
    private MiAuthData _auth;
    private (bool Value, DateTimeOffset At)? _availableCache;

    /// <summary>创建客户端。若凭据文件已存在则自动载入。</summary>
    public MijiaApiClient(MijiaApiOptions? options = null, HttpClient? httpClient = null)
    {
        _options = options ?? new MijiaApiOptions();
        Locale = NormalizeLocale(_options.Locale);

        _authStore = new AuthStore(_options.AuthFilePath);
        _auth = _authStore.Load() ?? new MiAuthData();

        _ownsHttp = httpClient is null;
        _http = httpClient ?? new HttpClient(new HttpClientHandler
        {
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
        })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    /// <summary>
    /// 不跟随重定向的客户端：图标接口是 302 把 CDN 地址放进 <c>Location</c>，跟随后就拿不到了。
    /// </summary>
    private HttpClient NoRedirectHttp => _noRedirectHttp ??= new HttpClient(new HttpClientHandler
    {
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.None,
        AllowAutoRedirect = false,
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    /// <summary>当前凭据。</summary>
    public MiAuthData AuthData => _auth;

    /// <summary>凭据文件路径。</summary>
    public string AuthFilePath => _authStore.FilePath;

    /// <summary>区域语言，形如 <c>zh_CN</c>。</summary>
    public string Locale { get; }

    /// <summary>区域代码，形如 <c>CN</c>。</summary>
    public string Region => Locale.Contains('_') ? Locale.Split('_')[1] : "CN";

    /// <summary>是否已具备可用凭据（仅检查字段完整性，不发请求）。</summary>
    public bool HasCredentials => _auth.IsComplete;

    /// <summary>登录响应里携带账号资料的字段名（原版 <c>pollQrSession</c> 的 <c>nickName</c> / <c>icon</c>）。</summary>
    private static readonly string[] ProfileKeys = ["nickName", "icon"];

    /// <summary>账号昵称；旧凭据或未登录时为 <c>null</c>。</summary>
    public string? NickName => _auth.GetExtra("nickName");

    /// <summary>账号头像地址；旧凭据或未登录时为 <c>null</c>。</summary>
    public string? AvatarUrl => _auth.GetExtra("icon");

    /// <summary>头像缓存目录。</summary>
    public string AvatarCacheDirectory => _options.AvatarCacheDirectory
        ?? Path.Combine(Path.GetDirectoryName(_authStore.FilePath) ?? ".", "avatars");

    /// <summary>
    /// 把账号头像下载到本地缓存并返回文件路径；已缓存则直接返回。
    /// 失败返回 <c>null</c>（界面回退到昵称首字），不会抛异常打断登录流程。
    /// </summary>
    public async Task<string?> DownloadAvatarAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        var url = AvatarUrl;
        var userId = _auth.UserId;
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(userId))
        {
            return null;
        }

        var directory = AvatarCacheDirectory;
        var prefix = SafeFileName(userId);

        try
        {
            Directory.CreateDirectory(directory);

            if (!force)
            {
                var cached = Directory.EnumerateFiles(directory, prefix + ".*").FirstOrDefault();
                if (cached is not null && new FileInfo(cached).Length > 0)
                {
                    return cached;
                }
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", _auth.UserAgent ?? CreateUserAgent());

            // 与原版 downloadAvatarAsDataUrl 一致：带上 userId / passToken 才有权限取图
            var cookie = $"userId={userId}" + (string.IsNullOrEmpty(_auth.PassToken) ? string.Empty : $"; passToken={_auth.PassToken}");
            request.Headers.TryAddWithoutValidation("Cookie", cookie);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_options.RequestTimeout);

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
            if (bytes.Length == 0)
            {
                return null;
            }

            var path = Path.Combine(directory, prefix + DetectImageExtension(bytes, response.Content.Headers.ContentType?.MediaType));
            await File.WriteAllBytesAsync(path, bytes, cts.Token).ConfigureAwait(false);
            return path;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// 取设备图标的 CDN 地址（米家 <c>/v2/productconfig/get_icon</c>）。
    /// </summary>
    /// <remarks>
    /// 这个接口不返回 JSON：它以 302 把图片地址放在 <c>Location</c> 头里，
    /// 所以必须关掉自动跟随重定向、自己读 <c>Location</c>。拿不到时返回 <c>null</c>，
    /// 界面回退到占位图标，不影响其它功能。
    /// </remarks>
    /// <param name="model">设备型号，例如 <c>xiaomi.wifispeaker.x08c</c>。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task<string?> GetDeviceIconUrlAsync(string model, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        if (!_auth.IsComplete)
        {
            return null;
        }

        try
        {
            if (_options.ValidateTokenBeforeRequest)
            {
                await RefreshTokenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            const string Uri = "/v2/productconfig/get_icon";
            var data = new JsonObject
            {
                ["icon_name"] = "icon_real",
                ["model"] = model,
            }.ToJsonString(JsonDefaults.Compact);

            var nonce = MiCrypto.GenNonce();
            var ssecurity = _auth.SSecurity!;
            var signedNonce = MiCrypto.GetSignedNonce(ssecurity, nonce);
            var encrypted = MiCrypto.GenerateEncParams(
                Uri,
                "POST",
                signedNonce,
                nonce,
                new[] { new KeyValuePair<string, string>("data", data) },
                ssecurity);

            using var request = new HttpRequestMessage(HttpMethod.Post, _options.ApiBaseUrl + Uri)
            {
                Content = new FormUrlEncodedContent(encrypted.Select(kv => new KeyValuePair<string, string>(kv.Key, kv.Value))),
            };
            AddApiHeaders(request);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_options.RequestTimeout);

            // ResponseHeadersRead：Location 拿到就够，不必把响应体读完
            using var response = await NoRedirectHttp
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                .ConfigureAwait(false);

            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308))
            {
                return null;
            }

            var location = response.Headers.Location;
            if (location is null)
            {
                return null;
            }

            return location.IsAbsoluteUri
                ? location.ToString()
                : new Uri(new Uri(_options.ApiBaseUrl), location).ToString();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException
                                       or MiHomeException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>把设备图标下载到本地缓存并返回文件路径；已缓存直接返回，失败返回 <c>null</c>。</summary>
    /// <param name="model">设备型号。</param>
    /// <param name="url">图标 CDN 地址（来自 <see cref="GetDeviceIconUrlAsync"/>）。</param>
    /// <param name="directory">缓存目录。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task<string?> DownloadDeviceIconAsync(
        string model,
        string url,
        string directory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var prefix = SafeFileName(model);
        try
        {
            Directory.CreateDirectory(directory);

            var cached = Directory.EnumerateFiles(directory, prefix + ".*").FirstOrDefault();
            if (cached is not null && new FileInfo(cached).Length > 0)
            {
                return cached;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", _auth.UserAgent ?? CreateUserAgent());

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_options.RequestTimeout);

            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, cts.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
            if (bytes.Length == 0)
            {
                return null;
            }

            var path = Path.Combine(directory, prefix + DetectImageExtension(bytes, response.Content.Headers.ContentType?.MediaType));
            await File.WriteAllBytesAsync(path, bytes, cts.Token).ConfigureAwait(false);
            return path;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>按魔数判断图片类型（服务端 content-type 偶尔是 octet-stream）。</summary>
    private static string DetectImageExtension(byte[] bytes, string? contentType)
    {
        if (bytes.Length >= 4)
        {
            if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            {
                return ".png";
            }

            if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            {
                return ".jpg";
            }

            if (bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46)
            {
                return ".gif";
            }

            if (bytes.Length >= 12 && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[8] == 0x57 && bytes[9] == 0x45)
            {
                return ".webp";
            }
        }

        return contentType switch
        {
            "image/png" => ".png",
            "image/gif" => ".gif",
            "image/webp" => ".webp",
            _ => ".jpg",
        };
    }

    /// <summary>文件系统安全化：只留字母数字与下划线。</summary>
    private static string SafeFileName(string value)
    {
        var chars = value.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
        return new string(chars);
    }

    // ---------------------------------------------------------------- 登录

    /// <summary>二维码登录。凭据有效时直接返回，不会重复登录。</summary>
    /// <param name="onQrReady">二维码生成后的回调（用于展示二维码），可为 <c>null</c>。</param>
    public async Task<MiAuthData> LoginAsync(Func<QrLoginSession, CancellationToken, Task>? onQrReady = null, CancellationToken cancellationToken = default)
    {
        var session = await BeginQrLoginAsync(cancellationToken).ConfigureAwait(false);
        if (session is null)
        {
            return _auth;
        }

        if (onQrReady is not null)
        {
            await onQrReady(session, cancellationToken).ConfigureAwait(false);
        }

        return await CompleteQrLoginAsync(session, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 获取二维码登录数据。若 Token 仍有效会先刷新并返回 <c>null</c>（表示无需登录）。
    /// </summary>
    public async Task<QrLoginSession?> BeginQrLoginAsync(CancellationToken cancellationToken = default)
    {
        var location = await GetLocationAsync(cancellationToken).ConfigureAwait(false);

        // 续期成功也要确认 serviceToken 真的到手，否则凭据还是不完整，不如老老实实扫码
        if (IsRefreshOk(location) && !string.IsNullOrEmpty(_auth.ServiceToken))
        {
            SaveAuth();
            return null;
        }

        location["theme"] = "";
        location["bizDeviceType"] = "";
        location["_hasLogo"] = "false";
        location["_qrsize"] = "240";
        location["_dc"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

        var url = _options.LoginUrl + "?" + EncodeQuery(location);

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddAccountHeaders(request, includeCookie: false);

        var (status, body) = await SendAsync(request, _options.RequestTimeout, cancellationToken).ConfigureAwait(false);
        var data = ParseServiceResponse(status, body);

        var loginUrl = GetString(data, "loginUrl") ?? throw new MiLoginException(-1, "服务端未返回 loginUrl");
        var qr = GetString(data, "qr") ?? string.Empty;

        // sl 是短轮询（拿到就返回，由客户端按 interval 重试），lp 是会挂住直到扫码的长轮询。
        // 服务端给哪个用哪个，两个都没有才退回 loginUrl。
        var poll = FirstNonEmpty(GetString(data, "sl"), GetString(data, "lp"), loginUrl);
        var timeoutSeconds = GetNumber(data, "timeout") ?? 0;
        var intervalSeconds = GetNumber(data, "timeInterval") ?? 0;

        return new QrLoginSession(
            loginUrl,
            qr,
            poll,
            TimeSpan.FromSeconds(timeoutSeconds > 0 ? timeoutSeconds : 300),
            TimeSpan.FromSeconds(intervalSeconds > 0 ? Math.Min(intervalSeconds, 10) : 1));
    }

    /// <summary>轮询等待用户扫码确认，成功后用回调换 serviceToken 并保存凭据。</summary>
    /// <remarks>
    /// 扫码成功只完成一半：<c>userId</c> / <c>passToken</c> / <c>ssecurity</c> 在轮询响应体里，
    /// 而 <c>serviceToken</c> 要靠响应里的 <c>location</c> 再跳一次、从
    /// <c>sts.api.mijia.tech</c> 的 <c>Set-Cookie</c> 里拿。少这一步凭据就不完整，云 API 全 401。
    /// </remarks>
    public async Task<MiAuthData> CompleteQrLoginAsync(QrLoginSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        var data = await WaitForScanAsync(session, cancellationToken).ConfigureAwait(false);

        foreach (var key in new[] { "psecurity", "nonce", "ssecurity", "passToken", "userId", "cUserId" })
        {
            if (GetString(data, key) is { Length: > 0 } value)
            {
                ApplyAuthField(key, value);
            }
        }

        var callbackUrl = GetString(data, "location") ?? throw new MiLoginException(-1, "服务端未返回回调地址");
        await FetchServiceTokenAsync(callbackUrl, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrEmpty(_auth.ServiceToken))
        {
            throw new MiLoginException(-1, "登录已确认，但没换到 serviceToken（回调没有下发 cookie），请重新扫码");
        }

        // 扫码确认的响应里直接带昵称与头像地址（原版 pollQrSession 的 cookies.nickName / icon），
        // 存进扩展字段，省掉一次 passportapi coreInfo 请求
        foreach (var key in ProfileKeys)
        {
            if (GetString(data, key) is { Length: > 0 } value)
            {
                _auth.SetExtra(key, value);
            }
        }

        _auth.UserAgent ??= CreateUserAgent();
        _auth.DeviceId ??= CreateDeviceId();
        _auth.ExpireTime = DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeMilliseconds();

        SaveAuth();
        _availableCache = null;
        return _auth;
    }

    /// <summary>反复轮询直到扫码确认、二维码过期或用户取消。</summary>
    private async Task<JsonObject> WaitForScanAsync(QrLoginSession session, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + session.Timeout;
        MiLoginException? last = null;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var remaining = deadline - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            // 单次请求不吊死：服务端会把连接挂到扫码为止，客户端到点就重来一轮
            var attempt = remaining < _options.LongPollingTimeout ? remaining : _options.LongPollingTimeout;

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, session.LongPollingUrl);
                AddAccountHeaders(request, includeCookie: true);

                var (status, body) = await SendAsync(request, attempt, cancellationToken).ConfigureAwait(false);
                if (status == HttpStatusCode.Forbidden)
                {
                    throw new MiLoginException(403, "手机上取消了扫码登录，请重新获取二维码");
                }

                if (status != HttpStatusCode.OK)
                {
                    last = new MiLoginException((int)status, $"等待扫码时接口返回 HTTP {(int)status}");
                }
                else
                {
                    var data = ParseServiceResponse(status, body, verifyCode: false);
                    if ((GetNumber(data, "code") ?? 0) == 0)
                    {
                        return data;
                    }

                    // 服务端已经给出结论（二维码过期、验证失败……），再等也不会变
                    throw new MiLoginException(
                        GetNumber(data, "code") ?? -1,
                        GetString(data, "desc") ?? GetString(data, "description") ?? "扫码登录失败");
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // 这一轮被服务端挂到超时，属于正常等待：扫码可能还没发生
                last = new MiLoginException(-1, "等待扫码确认超时");
            }
            catch (HttpRequestException ex)
            {
                last = new MiLoginException(-1, $"等待扫码时网络出错：{ex.Message}");
            }

            await DelayAsync(session.PollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw last ?? new MiLoginException(-1, "二维码已过期，请重新获取");
    }

    /// <summary>访问回调地址，把会话里下发的 cookie（含 <c>serviceToken</c>）收进凭据。</summary>
    private async Task FetchServiceTokenAsync(string callbackUrl, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, callbackUrl);
        AddAccountHeaders(request, includeCookie: true);

        var (status, body) = await SendAsync(request, _options.RequestTimeout, cancellationToken).ConfigureAwait(false);
        if (status != HttpStatusCode.OK)
        {
            throw new MiLoginException((int)status, $"换取 serviceToken 失败：HTTP {(int)status} {Truncate(body, 120)}");
        }

        MergeCookies();
    }

    private static Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
        => delay <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(delay, cancellationToken);

    private static string FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))!;

    /// <summary>检查凭据是否仍可用（会发起一次轻量请求，结果缓存 60 秒）。</summary>
    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        if (!_auth.IsComplete)
        {
            return false;
        }

        if (_availableCache is { } cached && DateTimeOffset.UtcNow - cached.At < _options.AvailableCacheDuration)
        {
            return cached.Value;
        }

        try
        {
            await CheckNewMsgAsync(DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds(), refreshToken: false, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception)
        {
            _availableCache = null;
            return false;
        }

        _availableCache = (true, DateTimeOffset.UtcNow);
        return true;
    }

    /// <summary>Token 无效时自动刷新（使用 passToken 静默续期）。</summary>
    public async Task RefreshTokenAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        if (!force && await IsAvailableAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var location = await GetLocationAsync(cancellationToken).ConfigureAwait(false);
        if (!IsRefreshOk(location))
        {
            throw new MiLoginException(-1, "刷新Token失败，请重新登录");
        }

        SaveAuth();
        _availableCache = (true, DateTimeOffset.UtcNow);
    }

    /// <summary>删除本地凭据。</summary>
    public void Logout()
    {
        _authStore.Delete();
        _auth = new MiAuthData();
        _availableCache = null;
    }

    // ---------------------------------------------------------------- 家庭 / 设备

    /// <summary>获取家庭列表（含被共享的家庭）。</summary>
    public async Task<List<HomeInfo>> GetHomesListAsync(CancellationToken cancellationToken = default)
    {
        const string uri = "/v2/homeroom/gethome_merged";
        var data = new JsonObject
        {
            ["fg"] = true,
            ["fetch_share"] = true,
            ["fetch_share_dev"] = true,
            ["fetch_cariot"] = true,
            ["limit"] = 300,
            ["app_ver"] = 7,
            ["plat_form"] = 0,
        };

        var result = await RequestAsync(uri, data, true, cancellationToken).ConfigureAwait(false);
        return ToList<HomeInfo>(result?["homelist"]);
    }

    /// <summary>获取设备列表。<paramref name="homeId"/> 为 <c>null</c> 时汇总所有家庭。</summary>
    public async Task<List<DeviceInfo>> GetDevicesListAsync(string? homeId = null, CancellationToken cancellationToken = default)
    {
        if (homeId is not null)
        {
            return await GetHomeDevicesAsync(homeId, cancellationToken).ConfigureAwait(false);
        }

        var devices = new List<DeviceInfo>();
        foreach (var home in await GetHomesListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (home.Id is null)
            {
                continue;
            }

            devices.AddRange(await GetHomeDevicesAsync(home.Id, cancellationToken).ConfigureAwait(false));
        }

        return devices;
    }

    /// <summary>获取单个家庭的设备（自动翻页）。</summary>
    public async Task<List<DeviceInfo>> GetHomeDevicesAsync(string homeId, CancellationToken cancellationToken = default)
    {
        const string uri = "/home/home_device_list";
        var owner = await GetHomeOwnerAsync(homeId, cancellationToken).ConfigureAwait(false);

        var all = new JsonArray();
        var startDid = string.Empty;
        while (true)
        {
            var data = new JsonObject
            {
                ["home_owner"] = owner,
                ["home_id"] = ParseLong(homeId),
                ["limit"] = 200,
                ["start_did"] = startDid,
                ["get_split_device"] = true,
                ["support_smart_home"] = true,
                ["get_cariot_device"] = true,
                ["get_third_device"] = true,
            };

            var result = await RequestAsync(uri, data, true, cancellationToken).ConfigureAwait(false);
            var page = result?["device_info"] as JsonArray;
            if (page is null || page.Count == 0)
            {
                break;
            }

            foreach (var item in page.ToList())
            {
                if (item is null)
                {
                    continue;
                }

                all.Add(item.DeepClone());
            }

            startDid = result?["max_did"]?.GetValue<string>() ?? string.Empty;
            var hasMore = result?["has_more"]?.GetValue<bool>() ?? false;
            if (!hasMore || string.IsNullOrEmpty(startDid))
            {
                break;
            }
        }

        AddHomeId(all, homeId);
        return ToList<DeviceInfo>(all);
    }

    /// <summary>获取被共享的设备列表。</summary>
    public async Task<List<DeviceInfo>> GetSharedDevicesListAsync(CancellationToken cancellationToken = default)
    {
        const string uri = "/v2/home/device_list_page";
        var data = new JsonObject
        {
            ["ssid"] = "<unknown ssid>",
            ["bssid"] = "02:00:00:00:00:00",
            ["getVirtualModel"] = true,
            ["getHuamiDevices"] = 1,
            ["get_split_device"] = true,
            ["support_smart_home"] = true,
            ["get_cariot_device"] = true,
            ["get_third_device"] = true,
            ["get_phone_device"] = true,
            ["get_miwear_device"] = true,
        };

        var result = await RequestAsync(uri, data, true, cancellationToken).ConfigureAwait(false);
        var list = result?["list"] as JsonArray ?? new JsonArray();

        var devices = new List<DeviceInfo>();
        foreach (var item in list)
        {
            if (item is not JsonObject obj)
            {
                continue;
            }

            if (obj["owner"]?.GetValue<bool>() != true)
            {
                continue;
            }

            obj["home_id"] = "shared";
            if (obj.Deserialize<DeviceInfo>(JsonDefaults.Model) is { } device)
            {
                devices.Add(device);
            }
        }

        return devices;
    }

    /// <summary>获取场景列表。<paramref name="homeId"/> 为 <c>null</c> 时汇总所有家庭。</summary>
    public async Task<List<SceneInfo>> GetScenesListAsync(string? homeId = null, CancellationToken cancellationToken = default)
    {
        if (homeId is not null)
        {
            return await GetHomeScenesAsync(homeId, cancellationToken).ConfigureAwait(false);
        }

        var scenes = new List<SceneInfo>();
        foreach (var home in await GetHomesListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (home.Id is null)
            {
                continue;
            }

            scenes.AddRange(await GetHomeScenesAsync(home.Id, cancellationToken).ConfigureAwait(false));
        }

        return scenes;
    }

    /// <summary>获取单个家庭的手动场景。</summary>
    public async Task<List<SceneInfo>> GetHomeScenesAsync(string homeId, CancellationToken cancellationToken = default)
    {
        const string uri = "/appgateway/miot/appsceneservice/AppSceneService/GetSimpleSceneList";
        var data = new JsonObject
        {
            ["app_version"] = 12,
            ["get_type"] = 2,
            ["home_id"] = homeId,
            ["owner_uid"] = await GetHomeOwnerAsync(homeId, cancellationToken).ConfigureAwait(false),
        };

        var result = await RequestAsync(uri, data, true, cancellationToken).ConfigureAwait(false);
        if (result?["manual_scene_info_list"] is not JsonArray array)
        {
            return new List<SceneInfo>();
        }

        AddHomeId(array, homeId);
        return ToList<SceneInfo>(array);
    }

    /// <summary>执行手动场景。</summary>
    public async Task<bool> RunSceneAsync(string sceneId, string homeId, CancellationToken cancellationToken = default)
    {
        const string uri = "/appgateway/miot/appsceneservice/AppSceneService/NewRunScene";
        var data = new JsonObject
        {
            ["scene_id"] = sceneId,
            ["scene_type"] = 2,
            ["phone_id"] = "null",
            ["home_id"] = homeId,
            ["owner_uid"] = await GetHomeOwnerAsync(homeId, cancellationToken).ConfigureAwait(false),
        };

        var result = await RequestAsync(uri, data, true, cancellationToken).ConfigureAwait(false);
        return result is JsonValue value && value.TryGetValue<bool>(out var ok) && ok;
    }

    /// <summary>获取耗材列表。<paramref name="homeId"/> 为 <c>null</c> 时汇总所有家庭。</summary>
    public async Task<List<ConsumableItem>> GetConsumableItemsAsync(string? homeId = null, CancellationToken cancellationToken = default)
    {
        if (homeId is not null)
        {
            return await GetHomeConsumablesAsync(homeId, cancellationToken).ConfigureAwait(false);
        }

        var items = new List<ConsumableItem>();
        foreach (var home in await GetHomesListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (home.Id is null)
            {
                continue;
            }

            items.AddRange(await GetHomeConsumablesAsync(home.Id, cancellationToken).ConfigureAwait(false));
        }

        return items;
    }

    private async Task<List<ConsumableItem>> GetHomeConsumablesAsync(string homeId, CancellationToken cancellationToken)
    {
        const string uri = "/v2/home/standard_consumable_items";
        var data = new JsonObject
        {
            ["home_id"] = ParseLong(homeId),
            ["owner_id"] = await GetHomeOwnerAsync(homeId, cancellationToken).ConfigureAwait(false),
            ["filter_ignore"] = true,
        };

        var result = await RequestAsync(uri, data, true, cancellationToken).ConfigureAwait(false);
        if (result?["items"] is not JsonArray items || items.Count == 0)
        {
            return new List<ConsumableItem>();
        }

        if (items[0]?["consumes_data"] is not JsonArray consumes)
        {
            return new List<ConsumableItem>();
        }

        foreach (var item in consumes)
        {
            if (item is JsonObject obj && obj["details"] is JsonArray details && details.Count == 1)
            {
                obj["details"] = details[0]?.DeepClone();
            }
        }

        AddHomeId(consumes, homeId);
        return ToList<ConsumableItem>(consumes);
    }

    // ---------------------------------------------------------------- MIoT 属性 / 动作

    /// <summary>读取单个属性。</summary>
    public async Task<PropertyResult> GetPropertyAsync(string did, int siid, int piid, CancellationToken cancellationToken = default)
    {
        var results = await GetPropertiesAsync(new[] { new PropertyRequest(did, siid, piid) }, cancellationToken).ConfigureAwait(false);
        return results[0];
    }

    /// <summary>批量读取属性（一次请求）。</summary>
    public async Task<List<PropertyResult>> GetPropertiesAsync(IEnumerable<PropertyRequest> requests, CancellationToken cancellationToken = default)
    {
        const string uri = "/miotspec/prop/get";
        var parameters = new JsonArray();
        foreach (var request in requests)
        {
            parameters.Add(new JsonObject
            {
                ["did"] = request.Did,
                ["siid"] = request.Siid,
                ["piid"] = request.Piid,
            });
        }

        var data = new JsonObject
        {
            ["params"] = parameters,
            ["datasource"] = 1,
        };

        var result = await RequestAsync(uri, data, true, cancellationToken).ConfigureAwait(false);
        return ToList<PropertyResult>(result);
    }

    /// <summary>写入单个属性。</summary>
    public async Task<ActionResult> SetPropertyAsync(string did, int siid, int piid, object? value, CancellationToken cancellationToken = default)
    {
        var results = await SetPropertiesAsync(new[] { new PropertyWrite(did, siid, piid, value) }, cancellationToken).ConfigureAwait(false);
        return results[0];
    }

    /// <summary>批量写入属性（一次请求）。</summary>
    public async Task<List<ActionResult>> SetPropertiesAsync(IEnumerable<PropertyWrite> writes, CancellationToken cancellationToken = default)
    {
        const string uri = "/miotspec/prop/set";
        var parameters = new JsonArray();
        foreach (var write in writes)
        {
            parameters.Add(new JsonObject
            {
                ["did"] = write.Did,
                ["siid"] = write.Siid,
                ["piid"] = write.Piid,
                ["value"] = JsonClr.FromClr(write.Value),
            });
        }

        var result = await RequestAsync(uri, new JsonObject { ["params"] = parameters }, true, cancellationToken).ConfigureAwait(false);
        return FillMessages(ToList<ActionResult>(result));
    }

    /// <summary>执行单个设备动作。</summary>
    public async Task<ActionResult> RunActionAsync(
        string did,
        int siid,
        int aiid,
        IReadOnlyList<object?>? value = null,
        CancellationToken cancellationToken = default)
    {
        var results = await RunActionsAsync(new[] { new ActionRequest(did, siid, aiid, value) }, cancellationToken).ConfigureAwait(false);
        return results[0];
    }

    /// <summary>执行动作（逐个请求，便于定位失败项）。</summary>
    public async Task<List<ActionResult>> RunActionsAsync(IEnumerable<ActionRequest> requests, CancellationToken cancellationToken = default)
    {
        const string uri = "/miotspec/action";
        var results = new List<ActionResult>();

        foreach (var request in requests)
        {
            var parameter = new JsonObject
            {
                ["did"] = request.Did,
                ["siid"] = request.Siid,
                ["aiid"] = request.Aiid,
            };

            if (request.Value is { Count: > 0 })
            {
                var array = new JsonArray();
                foreach (var item in request.Value)
                {
                    array.Add(JsonClr.FromClr(item));
                }

                // 动作入参在米家云里叫 in（与 miIO / 中枢网关一致）；写成 value 会被云端忽略，
                // 带参数的动作（如小爱音箱 execute-text-directive）就会因缺参失败
                parameter["in"] = array;
            }

            var result = await RequestAsync(uri, new JsonObject { ["params"] = parameter }, true, cancellationToken).ConfigureAwait(false);
            var single = result?.Deserialize<ActionResult>(JsonDefaults.Model);
            if (single is not null)
            {
                results.Add(single);
            }
        }

        return FillMessages(results);
    }

    /// <summary>获取设备统计数据。</summary>
    public async Task<List<StatisticsItem>> GetStatisticsAsync(StatisticsQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        const string uri = "/v2/user/statistics";
        var now = DateTimeOffset.UtcNow;
        var data = new JsonObject
        {
            ["did"] = query.Did,
            ["key"] = query.Key,
            ["data_type"] = query.DataType,
            ["limit"] = query.Limit,
            ["time_start"] = (query.TimeStart ?? now.AddDays(-30)).ToUnixTimeSeconds(),
            ["time_end"] = (query.TimeEnd ?? now).ToUnixTimeSeconds(),
        };

        var result = await RequestAsync(uri, data, true, cancellationToken).ConfigureAwait(false);
        return ToList<StatisticsItem>(result);
    }

    /// <summary>检查新消息（也用于探活）。</summary>
    public async Task<JsonNode?> CheckNewMsgAsync(long beginAt, bool refreshToken = true, CancellationToken cancellationToken = default)
    {
        const string uri = "/v2/message/v2/check_new_msg";
        return await RequestAsync(uri, new JsonObject { ["begin_at"] = beginAt }, refreshToken, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 调用任意米家云接口，返回响应中的 <c>result</c> 节点。
    /// </summary>
    public async Task<JsonNode?> RequestAsync(string uri, JsonNode? data, bool refreshToken = true, CancellationToken cancellationToken = default)
    {
        if (!_auth.IsComplete)
        {
            throw new MiLoginException(-1, "尚未登录，请先调用 LoginAsync() 扫码登录");
        }

        if (refreshToken && _options.ValidateTokenBeforeRequest)
        {
            await RefreshTokenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        var url = _options.ApiBaseUrl + uri;
        var json = (data ?? new JsonObject()).ToJsonString(JsonDefaults.Compact);

        var nonce = MiCrypto.GenNonce();
        var ssecurity = _auth.SSecurity!;
        var signedNonce = MiCrypto.GetSignedNonce(ssecurity, nonce);
        var encrypted = MiCrypto.GenerateEncParams(
            uri,
            "POST",
            signedNonce,
            nonce,
            new[] { new KeyValuePair<string, string>("data", json) },
            ssecurity);

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new FormUrlEncodedContent(encrypted.Select(kv => new KeyValuePair<string, string>(kv.Key, kv.Value))),
        };
        AddApiHeaders(request);

        var (status, body) = await SendAsync(request, _options.RequestTimeout, cancellationToken).ConfigureAwait(false);
        if (status != HttpStatusCode.OK)
        {
            throw new MiApiException(-1, $"HTTP {(int)status}: {Truncate(body)}");
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            var decrypted = MiCrypto.Decrypt(ssecurity, nonce, body);
            node = JsonNode.Parse(decrypted);
        }

        if (node is not JsonObject obj)
        {
            throw new MiApiException(-1, "响应格式无效");
        }

        var code = obj["code"]?.GetValue<int>() ?? 0;
        if (code != 0 || obj["result"] is null)
        {
            var message = GetString(obj, "message") ?? GetString(obj, "desc");
            throw new MiApiException(code, message);
        }

        return obj["result"];
    }

    // ---------------------------------------------------------------- 内部实现

    private async Task<long> GetHomeOwnerAsync(string homeId, CancellationToken cancellationToken)
    {
        foreach (var home in await GetHomesListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (home.Id == homeId && home.Uid is not null && long.TryParse(home.Uid, out var uid))
            {
                return uid;
            }
        }

        throw new MiApiException(-1, $"未找到 home_id={homeId} 的家庭信息");
    }

    private async Task<Dictionary<string, string>> GetLocationAsync(CancellationToken cancellationToken)
    {
        var url = $"https://account.xiaomi.com/pass/serviceLogin?_json=true&sid=mijia&_locale={Locale}";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddAccountHeaders(request, includeCookie: true);

        var (status, body) = await SendAsync(request, _options.RequestTimeout, cancellationToken).ConfigureAwait(false);
        var data = ParseServiceResponse(status, body, verifyCode: false);

        var location = GetString(data, "location");
        if (location is null)
        {
            throw new MiLoginException(-1, "服务端未返回 location，登录接口可能已变更");
        }

        if ((data["code"]?.GetValue<int>() ?? -1) == 0)
        {
            using var refresh = new HttpRequestMessage(HttpMethod.Get, location);
            AddAccountHeaders(refresh, includeCookie: true);
            var (refreshStatus, refreshBody) = await SendAsync(refresh, _options.RequestTimeout, cancellationToken).ConfigureAwait(false);

            if (refreshStatus == HttpStatusCode.OK && refreshBody == "ok")
            {
                MergeCookies();
                if (GetString(data, "ssecurity") is { } ssecurity)
                {
                    _auth.SSecurity = ssecurity;
                }

                return new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["code"] = "0",
                    ["message"] = "刷新Token成功",
                };
            }
        }

        return ParseQuery(location);
    }

    private static bool IsRefreshOk(IReadOnlyDictionary<string, string> location)
        => location.TryGetValue("code", out var code) && code == "0"
           && location.TryGetValue("message", out var message) && message == "刷新Token成功";

    private static JsonObject ParseServiceResponse(HttpStatusCode status, string body, bool verifyCode = true)
    {
        if (status != HttpStatusCode.OK)
        {
            throw new MiLoginException((int)status, Truncate(body));
        }

        var text = body.Replace("&&&START&&&", string.Empty, StringComparison.Ordinal);
        if (JsonNode.Parse(text) is not JsonObject node)
        {
            throw new MiLoginException(-1, "登录接口返回了非对象响应");
        }

        if (verifyCode)
        {
            var code = node["code"]?.GetValue<int>() ?? 0;
            if (code != 0)
            {
                throw new MiLoginException(code, GetString(node, "desc") ?? "未知错误");
            }
        }

        return node;
    }

    private void AddApiHeaders(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent());
        request.Headers.TryAddWithoutValidation("accept-encoding", "identity");
        request.Headers.TryAddWithoutValidation("Content-Type", "application/x-www-form-urlencoded");
        request.Headers.TryAddWithoutValidation("miot-accept-encoding", "GZIP");
        request.Headers.TryAddWithoutValidation("miot-encrypt-algorithm", "ENCRYPT-RC4");
        request.Headers.TryAddWithoutValidation("x-xiaomi-protocal-flag-cli", "PROTOCAL-HTTP2");
        request.Headers.TryAddWithoutValidation("Cookie", BuildApiCookie());
    }

    private void AddAccountHeaders(HttpRequestMessage request, bool includeCookie)
    {
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent());
        request.Headers.TryAddWithoutValidation("Connection", "keep-alive");
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "gzip");
        request.Headers.TryAddWithoutValidation("Content-Type", "application/x-www-form-urlencoded");

        if (!includeCookie)
        {
            return;
        }

        var pairs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["deviceId"] = _auth.DeviceId ?? DeviceId(),
            ["pass_o"] = PassO(),
            ["passToken"] = _auth.PassToken ?? string.Empty,
            ["userId"] = _auth.UserId ?? string.Empty,
            ["cUserId"] = _auth.CUserId ?? string.Empty,
            ["uLocale"] = Locale,
        };

        // 会话里已经收到过的 cookie 优先：长轮询会把二维码票据绑到这一条会话上，
        // 后续请求必须把它带回去，否则服务端认不出是同一个人在等扫码。
        if (request.RequestUri is { } uri)
        {
            foreach (Cookie cookie in _cookies.GetCookies(uri))
            {
                if (!string.IsNullOrEmpty(cookie.Value))
                {
                    pairs[cookie.Name] = cookie.Value;
                }
            }
        }

        var header = string.Join(
            ";",
            pairs.Where(pair => !string.IsNullOrEmpty(pair.Value))
                 .Select(pair => $"{pair.Key}={pair.Value}"));

        if (header.Length > 0)
        {
            request.Headers.TryAddWithoutValidation("Cookie", header);
        }
    }

    private string BuildApiCookie()
    {
        var tz = TimeZoneInfo.Local;
        var now = DateTimeOffset.Now;
        var offset = tz.GetUtcOffset(now);
        var dstOffset = (long)(offset - tz.BaseUtcOffset).TotalMilliseconds;
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        var abs = offset.Duration();
        var daylight = tz.IsDaylightSavingTime(now) ? 1 : 0;

        return $"cUserId={_auth.CUserId};" +
               $"yetAnotherServiceToken={_auth.ServiceToken};" +
               $"serviceToken={_auth.ServiceToken};" +
               $"timezone_id={tz.Id};" +
               $"timezone=GMT{sign}{abs.Hours:00}:{abs.Minutes:00};" +
               $"is_daylight={daylight};" +
               $"dst_offset={dstOffset};" +
               $"channel=MI_APP_STORE;" +
               $"countryCode={Region};" +
               $"PassportDeviceId={DeviceId()};" +
               $"locale={Locale}";
    }

    private async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpRequestMessage request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cts.Token).ConfigureAwait(false);
        var bytes = await response.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
        var body = DecodeBody(bytes);

        if (request.RequestUri is { } uri)
        {
            CaptureCookies(uri, response);
        }

        return (response.StatusCode, body);
    }

    /// <summary>
    /// 按魔数判断并解开 gzip：账号接口会无视 accept-encoding 直接回 gzip，
    /// 而注册的 handler 关闭了自动解压（避免和 miot-accept-encoding 冲突）。
    /// </summary>
    private static string DecodeBody(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
        {
            using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
            using var reader = new StreamReader(gzip, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        return Encoding.UTF8.GetString(bytes);
    }

    private void CaptureCookies(Uri uri, HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return;
        }

        foreach (var value in values)
        {
            try
            {
                _cookies.SetCookies(uri, value);
            }
            catch (CookieException)
            {
                // 忽略格式异常的 cookie
            }
        }
    }

    /// <summary>把会话里收到的 cookie 合并进凭据。</summary>
    /// <remarks>
    /// <c>serviceToken</c> 是 <c>sts.api.mijia.tech</c> 用
    /// <c>Set-Cookie: serviceToken=…; Domain=sts.api.mijia.tech</c> 下发的，只按
    /// <c>account.xiaomi.com</c> / <c>api.mijia.tech</c> 两个域去取会正好漏掉它，
    /// 所以这里把整只 cookie 容器收一遍。
    /// </remarks>
    private void MergeCookies()
    {
        foreach (Cookie cookie in _cookies.GetAllCookies())
        {
            if (!string.IsNullOrEmpty(cookie.Value))
            {
                ApplyAuthField(cookie.Name, cookie.Value);
            }
        }
    }

    private void ApplyAuthField(string key, string value)
    {
        switch (key)
        {
            case "userId":
                _auth.UserId = value;
                break;
            case "cUserId":
                _auth.CUserId = value;
                break;
            case "serviceToken":
                _auth.ServiceToken = value;
                break;
            case "passToken":
                _auth.PassToken = value;
                break;
            case "ssecurity":
                _auth.SSecurity = value;
                break;
            case "psecurity":
                _auth.PSecurity ??= value;
                break;
            case "nonce":
                _auth.Nonce ??= value;
                break;
            case "deviceId":
                // 账号站下发的是网页会话的 deviceId（形如 wb_…），不能顶掉客户端生成的指纹
                break;
            default:
                // 强类型字段（ua / expireTime / saveTime …）只由代码写，cookie 同名键忽略，
                // 否则序列化时会出现重复键
                if (!MiAuthData.ReservedNames.Contains(key))
                {
                    _auth.SetExtra(key, value);
                }

                break;
        }
    }

    private void SaveAuth()
    {
        _auth.UserAgent ??= CreateUserAgent();
        _auth.DeviceId ??= CreateDeviceId();
        _authStore.Save(_auth);
    }

    private string UserAgent() => _auth.UserAgent ??= CreateUserAgent();

    private string DeviceId() => _auth.DeviceId ??= CreateDeviceId();

    private string PassO()
    {
        if (!string.IsNullOrEmpty(_auth.PassO))
        {
            return _auth.PassO!;
        }

        _auth.PassO = RandomString("0123456789abcdef", 16);
        return _auth.PassO;
    }

    private string CreateUserAgent()
    {
        var id1 = RandomString("0123456789ABCDEF", 40);
        var id2 = RandomString("0123456789ABCDEF", 32);
        var id3 = RandomString("0123456789ABCDEF", 32);
        var id4 = RandomString("0123456789ABCDEF", 40);
        return $"Android-15-11.0.701-Xiaomi-23046RP50C-OS2.0.212.0.VMYCNXM-" +
               $"{id1}-{Region}-{id3}-{id2}-SmartHome-MI_APP_STORE-{id1}|{id4}|{PassO()}-64";
    }

    private static string CreateDeviceId()
        => RandomString("0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ_-", 16);

    private static string RandomString(string alphabet, int length)
    {
        var buffer = new byte[length];
        System.Security.Cryptography.RandomNumberGenerator.Fill(buffer);
        var chars = new char[length];
        for (var i = 0; i < length; i++)
        {
            chars[i] = alphabet[buffer[i] % alphabet.Length];
        }

        return new string(chars);
    }

    private static List<ActionResult> FillMessages(List<ActionResult> results)
    {
        foreach (var result in results)
        {
            result.Message = result.Code is 0 or 1 ? "成功" : MiErrorCodes.GetMessage(result.Code);
        }

        return results;
    }

    private static void AddHomeId(JsonArray array, string homeId)
    {
        foreach (var item in array)
        {
            if (item is JsonObject obj)
            {
                obj["home_id"] = homeId;
            }
        }
    }

    private static List<T> ToList<T>(JsonNode? node) where T : class
    {
        var list = new List<T>();
        if (node is not JsonArray array)
        {
            return list;
        }

        foreach (var item in array)
        {
            if (item is null)
            {
                continue;
            }

            var value = item.Deserialize<T>(JsonDefaults.Model);
            if (value is not null)
            {
                list.Add(value);
            }
        }

        return list;
    }

    private static string? GetString(JsonObject obj, string key)
        => obj[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : obj[key]?.ToString();

    private static int? GetNumber(JsonObject obj, string key)
        => obj[key] is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    private static long ParseLong(string value)
        => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : 0;

    private static string EncodeQuery(IEnumerable<KeyValuePair<string, string>> parameters)
        => string.Join("&", parameters.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value ?? string.Empty)}"));

    private static Dictionary<string, string> ParseQuery(string url)
    {
        var index = url.IndexOf('?', StringComparison.Ordinal);
        var query = index >= 0 ? url[(index + 1)..] : url;
        var result = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=', StringComparison.Ordinal);
            if (separator < 0)
            {
                result[Uri.UnescapeDataString(pair)] = string.Empty;
                continue;
            }

            var key = Uri.UnescapeDataString(pair[..separator]);
            var value = Uri.UnescapeDataString(pair[(separator + 1)..]);
            result[key] = value;
        }

        return result;
    }

    private static string NormalizeLocale(string? locale)
    {
        var value = locale;
        if (string.IsNullOrWhiteSpace(value))
        {
            value = CultureInfo.CurrentUICulture.Name;
        }

        value = (value ?? string.Empty).Replace('-', '_');
        return value.Contains('_') ? value : "zh_CN";
    }

    private static string Truncate(string text, int max = 500)
        => text.Length <= max ? text : text[..max] + "...";

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsHttp)
        {
            _http.Dispose();
        }

        _noRedirectHttp?.Dispose();
        _noRedirectHttp = null;
    }
}
