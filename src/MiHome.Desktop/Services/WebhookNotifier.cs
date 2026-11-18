using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace MiHome.Desktop.Services;

/// <summary>一次 Webhook 发送的结果。</summary>
/// <param name="Ok">是否成功发出。</param>
/// <param name="Message">给界面看的一句话（地址已脱敏）。</param>
public readonly record struct WebhookResult(bool Ok, string Message);

/// <summary>
/// 规则命中通知：把文本 POST 到企业微信 / 钉钉群机器人或自建接收端。
/// </summary>
/// <remarks>
/// <para>企业微信与钉钉的文本消息结构一致（<c>msgtype=text</c>），一套载荷覆盖两家；
/// <c>generic</c> 发 <c>{title,text,at}</c> 给自建接收端。</para>
/// <para>同样内容在最小间隔内只发一次：规则在冷却时间外被反复触发时，界面提示可以有，手机不该被刷屏。</para>
/// <para>5xx 与网络错误重试一次；对面明确返回错误码（4xx / errcode≠0）不重试 —— 密钥错了重试没有意义。</para>
/// </remarks>
public sealed class WebhookNotifier
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    private readonly object _gate = new();
    private string? _lastText;
    private DateTimeOffset _lastSentAt;

    /// <summary>发送一条通知。</summary>
    /// <param name="settings">Webhook 配置。</param>
    /// <param name="title">标题（generic 用）。</param>
    /// <param name="text">正文。</param>
    /// <param name="isTest">测试发送：绕过去重，连点两次都真的发。</param>
    /// <param name="cancellationToken">取消标记。</param>
    public async Task<WebhookResult> SendAsync(
        WebhookSettings settings,
        string title,
        string text,
        bool isTest = false,
        CancellationToken cancellationToken = default)
    {
        if (!settings.Enabled)
        {
            return new WebhookResult(false, "通知未启用");
        }

        if (!TryValidate(settings.Url, out var url, out var error))
        {
            return new WebhookResult(false, error);
        }

        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            if (!isTest
                && _lastText is { } previous
                && string.Equals(previous, text, StringComparison.Ordinal)
                && now - _lastSentAt < TimeSpan.FromSeconds(Math.Clamp(settings.MinIntervalSeconds, 0, 3600)))
            {
                return new WebhookResult(false, "内容重复，已跳过");
            }

            _lastText = text;
            _lastSentAt = now;
        }

        var payload = JsonSerializer.Serialize(BuildPayload(settings.Format, title, text), JsonOptions);
        Exception? lastError = null;

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json"),
                };

                using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    lastError = new HttpRequestException($"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
                    if ((int)response.StatusCode < 500)
                    {
                        break;
                    }
                }
                else if (ResponseError(body) is { } responseError)
                {
                    lastError = new InvalidOperationException(responseError);
                    break;
                }
                else
                {
                    return new WebhookResult(true, $"已发送到 {MaskUrl(settings.Url)}");
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                lastError = new TimeoutException("请求超时");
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

        return new WebhookResult(false, lastError?.Message ?? "发送失败");
    }

    /// <summary>把 URL 的查询串整体遮掉：群机器人的 key 就在 query 里，界面与日志都不该出现。</summary>
    public static string MaskUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }

        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? $"{uri.GetLeftPart(UriPartial.Path)}{(string.IsNullOrEmpty(uri.Query) ? string.Empty : "?***")}"
            : "***";
    }

    /// <summary>校验地址格式（http/https 绝对地址）。</summary>
    public static bool TryValidate(string? url, out string normalized, out string error)
    {
        normalized = url?.Trim() ?? string.Empty;
        error = string.Empty;

        if (normalized.Length == 0)
        {
            error = "还没填 Webhook 地址";
            return false;
        }

        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            error = "Webhook 地址必须是 http(s) 绝对地址";
            return false;
        }

        return true;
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
            if (!document.RootElement.TryGetProperty("errcode", out var code) || code.ValueKind != JsonValueKind.Number)
            {
                return null;
            }

            var value = code.GetInt32();
            if (value == 0)
            {
                return null;
            }

            var message = document.RootElement.TryGetProperty("errmsg", out var errmsg)
                ? errmsg.GetString()
                : null;

            return $"机器人返回 errcode={value}{(string.IsNullOrWhiteSpace(message) ? string.Empty : $"（{message}）")}";
        }
        catch (JsonException)
        {
            // 自建接收端可能返回纯文本，不算错误
            return null;
        }
    }
}
