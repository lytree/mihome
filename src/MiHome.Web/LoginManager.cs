using System.Collections.Concurrent;
using QRCoder;

namespace MiHome.Web;

/// <summary>
/// 扫码登录会话管理：浏览器拿二维码，服务端长轮询小米账号，成功后刷新设备目录。
/// </summary>
/// <remarks>
/// 二维码内容就是 <see cref="MiHome.Cloud.QrLoginSession.LoginUrl"/>，由 QRCoder 渲染成 SVG 直接内联到页面，
/// 不需要把图片落盘，也不需要第三方 JS 库。
/// </remarks>
public sealed class LoginManager
{
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(5);

    private readonly PlatformService _platform;
    private readonly ConcurrentDictionary<string, Entry> _sessions = new(StringComparer.Ordinal);

    public LoginManager(PlatformService platform) => _platform = platform;

    /// <summary>开始一次扫码登录，返回内联二维码。</summary>
    public async Task<QrSessionDto> StartAsync(CancellationToken cancellationToken)
    {
        Cleanup();

        var api = _platform.Api;
        MiHome.Cloud.QrLoginSession? session;
        try
        {
            session = await api.BeginQrLoginAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw new PlatformException(502, $"获取登录二维码失败：{ex.Message}", ex);
        }

        if (session is null)
        {
            // 凭据仍然有效，不需要重新扫码
            await _platform.OnLoggedInAsync(cancellationToken).ConfigureAwait(false);
            return new QrSessionDto(string.Empty, string.Empty, "success", "登录状态有效，无需扫码");
        }

        var id = Guid.NewGuid().ToString("n")[..12];
        var entry = new Entry();
        _sessions[id] = entry;

        _ = Task.Run(async () =>
        {
            try
            {
                await api.CompleteQrLoginAsync(session, CancellationToken.None).ConfigureAwait(false);
                entry.Status = "success";
                entry.Message = "登录成功";
                await _platform.OnLoggedInAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                entry.Status = "failed";
                entry.Message = ex.Message;
            }
            finally
            {
                entry.FinishedAt = DateTimeOffset.UtcNow;
            }
        });

        return new QrSessionDto(id, RenderQr(session.LoginUrl), "pending", "请用米家 App 扫码");
    }

    /// <summary>轮询登录结果。</summary>
    public QrPollDto Poll(string sessionId)
    {
        if (!_sessions.TryGetValue(sessionId, out var entry))
        {
            return new QrPollDto("expired", "会话已过期，请重新获取二维码");
        }

        return new QrPollDto(entry.Status, entry.Message);
    }

    /// <summary>把登录链接渲染成 SVG 二维码。</summary>
    private static string RenderQr(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var svg = new SvgQRCode(data).GetGraphic(6);
        return svg;
    }

    private void Cleanup()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (id, entry) in _sessions)
        {
            if (entry.FinishedAt is { } finished && now - finished > SessionLifetime)
            {
                _sessions.TryRemove(id, out _);
            }
        }
    }

    private sealed class Entry
    {
        public volatile string Status = "pending";
        public string? Message;
        public DateTimeOffset? FinishedAt;
    }
}
