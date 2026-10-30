using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiHome.Web;

/// <summary>外部通知配置（落地为 <c>notify.json</c>）。</summary>
public sealed class NotificationSettings
{
    /// <summary>是否启用。</summary>
    public bool Enabled { get; set; }

    /// <summary>Webhook 地址；企业微信 / 钉钉群机器人直接贴这里。</summary>
    public string? Url { get; set; }

    /// <summary>消息格式：<c>wecom</c>（企业微信群机器人）、<c>dingtalk</c>（钉钉群机器人）、<c>generic</c>（自定义接收端）。</summary>
    public string Format { get; set; } = "wecom";

    /// <summary>什么时候发：<c>always</c> 每次命中都发，<c>failure</c> 只在执行失败时发。</summary>
    public string NotifyOn { get; set; } = "always";

    /// <summary>单次请求超时（秒）。</summary>
    public int TimeoutSeconds { get; set; } = 5;

    /// <summary>相同内容的最小发送间隔（秒）；用来挡住属性抖动导致的刷屏。</summary>
    public int MinIntervalSeconds { get; set; } = 20;
}

/// <summary>一次发送的记录。</summary>
public sealed record NotificationLogDto(DateTimeOffset At, string Status, string Message);

/// <summary>通知配置 + 运行时状态。</summary>
public sealed record NotificationDto(
    bool Enabled,
    string? Url,
    string Format,
    string NotifyOn,
    int MinIntervalSeconds,
    int TimeoutSeconds,
    string UrlMasked,
    int SentCount,
    int FailedCount,
    int SkippedCount,
    DateTimeOffset? LastSentAt,
    string? LastResult,
    string? LastError,
    IReadOnlyList<NotificationLogDto> Recent);

/// <summary>发送结果：<c>sent</c> / <c>failed</c> / <c>skipped</c>。</summary>
public sealed record NotificationSendResult(bool Ok, string Status, string Message)
{
    public static NotificationSendResult Skipped(string message) => new(false, "skipped", message);

    public static NotificationSendResult Failed(string message) => new(false, "failed", message);

    public static NotificationSendResult Sent(string message) => new(true, "sent", message);
}

/// <summary>
/// 把规则执行结果推送到外部 Webhook（企业微信 / 钉钉群机器人或自定义地址）。
/// </summary>
/// <remarks>
/// <para>企业微信与钉钉的文本消息结构一致（<c>msgtype=text</c>），只有返回体的错误码字段相同，因此一套载荷覆盖两家；
/// <c>generic</c> 走 <c>{title,text,at}</c>，给自建接收端用。</para>
/// <para>去重按「文本内容 + 最小间隔」：同一条规则在冷却时间外被反复触发时，页面会一直跳，但手机不该被刷屏。</para>
/// <para>失败重试一次即可：webhook 大多是同步转发，网络抖动重试有意义，对面 4xx / errcode 重试没有意义。</para>
/// </remarks>
public sealed class NotificationService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly string[] Formats = { "wecom", "dingtalk", "generic" };
    private static readonly string[] NotifyOnValues = { "always", "failure" };

    private readonly string _path;
    private readonly HttpClient _http;
    private readonly object _gate = new();
    private readonly LinkedList<NotificationLogDto> _recent = new();

    private NotificationSettings _settings = new();
    private string? _lastHash;
    private DateTimeOffset _lastAttempt;
    private int _sentCount;
    private int _failedCount;
    private int _skippedCount;
    private DateTimeOffset? _lastSentAt;
    private string? _lastResult;
    private string? _lastError;

    public NotificationService(string dataDirectory, HttpClient? httpClient = null)
    {
        _path = Path.Combine(dataDirectory, "notify.json");
        _http = httpClient ?? new HttpClient();
        Load();
    }

    /// <summary>当前配置（快照，修改请走 <see cref="Update"/>）。</summary>
    public NotificationSettings Settings
    {
        get
        {
            lock (_gate)
            {
                return new NotificationSettings
                {
                    Enabled = _settings.Enabled,
                    Url = _settings.Url,
                    Format = _settings.Format,
                    NotifyOn = _settings.NotifyOn,
                    TimeoutSeconds = _settings.TimeoutSeconds,
                    MinIntervalSeconds = _settings.MinIntervalSeconds,
                };
            }
        }
    }

    /// <summary>配置 + 运行时状态。</summary>
    public NotificationDto Snapshot()
    {
        lock (_gate)
        {
            return new NotificationDto(
                _settings.Enabled,
                _settings.Url,
                _settings.Format,
                _settings.NotifyOn,
                _settings.MinIntervalSeconds,
                _settings.TimeoutSeconds,
                MaskUrl(_settings.Url),
                _sentCount,
                _failedCount,
                _skippedCount,
                _lastSentAt,
                _lastResult,
                _lastError,
                _recent.ToArray());
        }
    }

    /// <summary>保存配置；越界字段会被夹到合法范围，启用时地址必须是 http(s)。</summary>
    public NotificationDto Update(NotificationSettings settings)
    {
        var normalized = Normalize(settings);

        lock (_gate)
        {
            _settings = normalized;
        }

        Save();
        return Snapshot();
    }

    /// <summary>发送一条消息；未启用、去重命中都返回 <c>skipped</c>，不算失败。</summary>
    public async Task<NotificationSendResult> SendAsync(
        string title,
        string text,
        bool isTest = false,
        CancellationToken cancellationToken = default)
    {
        NotificationSettings settings;
        lock (_gate)
        {
            settings = new NotificationSettings
            {
                Enabled = _settings.Enabled,
                Url = _settings.Url,
                Format = _settings.Format,
                NotifyOn = _settings.NotifyOn,
                TimeoutSeconds = _settings.TimeoutSeconds,
                MinIntervalSeconds = _settings.MinIntervalSeconds,
            };
        }

        if (!settings.Enabled || string.IsNullOrWhiteSpace(settings.Url))
        {
            return Skip("通知未启用或未填写地址");
        }

        var hash = Hash(text);
        lock (_gate)
        {
            if (!isTest
                && _lastHash == hash
                && DateTimeOffset.UtcNow - _lastAttempt < TimeSpan.FromSeconds(settings.MinIntervalSeconds))
            {
                _skippedCount++;
                _recent.AddFirst(new NotificationLogDto(DateTimeOffset.Now, "skipped", "内容重复，已按最小间隔忽略"));
                Trim();
                return NotificationSendResult.Skipped("内容与上一条相同，已按最小间隔忽略");
            }

            _lastHash = hash;
            _lastAttempt = DateTimeOffset.UtcNow;
        }

        var payload = JsonSerializer.Serialize(BuildPayload(settings.Format, title, text), JsonOptions);
        Exception? lastError = null;

        // 两次尝试：网络层问题重试有意义，对面明确返回错误码就不必再试
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));

                using var request = new HttpRequestMessage(HttpMethod.Post, settings.Url)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json"),
                };

                using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    lastError = new HttpRequestException($"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
                    if ((int)response.StatusCode < 500)
                    {
                        break;
                    }
                }
                else if (ResponseError(body) is { } error)
                {
                    lastError = new InvalidOperationException(error);
                    break;
                }
                else
                {
                    return Record("sent", $"已发送到 {MaskUrl(settings.Url)}");
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                lastError = new TimeoutException($"请求超过 {settings.TimeoutSeconds} 秒");
            }
            catch (HttpRequestException ex)
            {
                lastError = ex;
            }

            if (attempt == 1)
            {
                try
                {
                    await Task.Delay(400, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        return Record("failed", lastError switch
        {
            null => "发送失败",
            TimeoutException timeout => timeout.Message,
            _ => lastError.Message,
        });
    }

    /// <summary>把 URL 的查询串整体遮掉：群机器人的 key 就在 query 里，日志和页面都不该出现。</summary>
    public static string MaskUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }

        // 用 GetLeftPart 而不是手拼 Host：自建接收端常常带端口，漏掉端口会让人误判到底发去了哪
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? $"{uri.GetLeftPart(UriPartial.Path)}{(string.IsNullOrEmpty(uri.Query) ? string.Empty : "?***")}"
            : "***";
    }

    private static NotificationSettings Normalize(NotificationSettings settings)
    {
        var format = (settings.Format ?? string.Empty).Trim().ToLowerInvariant();
        if (!Formats.Contains(format))
        {
            format = "wecom";
        }

        var notifyOn = (settings.NotifyOn ?? string.Empty).Trim().ToLowerInvariant();
        if (!NotifyOnValues.Contains(notifyOn))
        {
            notifyOn = "always";
        }

        var url = string.IsNullOrWhiteSpace(settings.Url) ? null : settings.Url.Trim();
        if (settings.Enabled)
        {
            if (url is null)
            {
                throw new PlatformException(400, "启用通知需要填写 Webhook 地址");
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new PlatformException(400, "Webhook 地址必须是 http(s) 绝对地址");
            }
        }

        return new NotificationSettings
        {
            Enabled = settings.Enabled,
            Url = url,
            Format = format,
            NotifyOn = notifyOn,
            TimeoutSeconds = Math.Clamp(settings.TimeoutSeconds, 2, 30),
            MinIntervalSeconds = Math.Clamp(settings.MinIntervalSeconds, 0, 3600),
        };
    }

    private static object BuildPayload(string format, string title, string text)
        => format switch
        {
            "generic" => new { title, text, at = DateTimeOffset.Now.ToString("O") },
            _ => new { msgtype = "text", text = new { content = text } },
        };

    /// <summary>企业微信 / 钉钉成功都返回 <c>errcode:0</c>；非 0 表示密钥或内容被拒。</summary>
    private static string? ResponseError(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("errcode", out var code)
                || code.ValueKind != JsonValueKind.Number
                || !code.TryGetInt32(out var value)
                || value == 0)
            {
                return null;
            }

            var message = document.RootElement.TryGetProperty("errmsg", out var errmsg) ? errmsg.GetString() : null;
            return string.IsNullOrWhiteSpace(message) ? $"errcode {value}" : $"errcode {value}：{message}";
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private NotificationSendResult Skip(string message)
    {
        lock (_gate)
        {
            _skippedCount++;
            _recent.AddFirst(new NotificationLogDto(DateTimeOffset.Now, "skipped", message));
            Trim();
        }

        return NotificationSendResult.Skipped(message);
    }

    private NotificationSendResult Record(string status, string message)
    {
        var ok = status == "sent";
        lock (_gate)
        {
            if (ok)
            {
                _sentCount++;
                _lastSentAt = DateTimeOffset.Now;
                _lastResult = message;
                _lastError = null;
            }
            else
            {
                _failedCount++;
                _lastError = message;
            }

            _recent.AddFirst(new NotificationLogDto(DateTimeOffset.Now, status, message));
            Trim();
        }

        return ok ? NotificationSendResult.Sent(message) : NotificationSendResult.Failed(message);
    }

    private void Trim()
    {
        while (_recent.Count > 10)
        {
            _recent.RemoveLast();
        }
    }

    private static string Hash(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes.AsSpan(0, 8));
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return;
            }

            var settings = JsonSerializer.Deserialize<NotificationSettings>(File.ReadAllText(_path), JsonOptions);
            if (settings is not null)
            {
                _settings = Normalize(settings);
            }
        }
        catch (JsonException)
        {
            // 配置损坏不该阻止平台启动，按默认（未启用）处理
        }
        catch (PlatformException)
        {
            // 历史配置里地址非法时同样退回默认值，不让启动失败
        }
    }

    private void Save()
    {
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_settings, JsonOptions));
            File.Move(temp, _path, overwrite: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
