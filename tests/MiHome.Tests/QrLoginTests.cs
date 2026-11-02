using System.Net;
using System.Text;
using MiHome.Cloud;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 扫码登录链路：四步跳转里最容易被漏掉的是最后一步 —— <c>serviceToken</c> 只在
/// <c>sts.api.mijia.tech</c> 的 Set-Cookie 上，收不全就会存下一份没有令牌的凭据。
/// </summary>
public class QrLoginTests : IDisposable
{
    private readonly string _workDir = Path.Combine(Path.GetTempPath(), "mihome-tests", Guid.NewGuid().ToString("N"));

    public QrLoginTests() => Directory.CreateDirectory(_workDir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workDir, true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task CompleteLogin_CollectsServiceTokenFromStsCookie()
    {
        using var handler = new FakeLoginHandler();
        using var client = CreateClient(handler);

        var session = await client.BeginQrLoginAsync();

        Assert.NotNull(session);
        Assert.Equal("https://ak.lp.account.xiaomi.com/lp/s?k=ticket", session!.LongPollingUrl);
        Assert.Equal(TimeSpan.FromSeconds(300), session.Timeout);
        Assert.Equal(TimeSpan.FromSeconds(1), session.PollInterval);

        var auth = await client.CompleteQrLoginAsync(session);

        Assert.Equal("sts-service-token", auth.ServiceToken);
        Assert.Equal("4242", auth.UserId);
        Assert.Equal("c-user", auth.CUserId);
        Assert.Equal("qr-pass-token", auth.PassToken);
        Assert.True(client.HasCredentials);
        Assert.True(handler.SawCookieOnCallback);
    }

    [Fact]
    public async Task CompleteLogin_WithoutServiceToken_ThrowsInsteadOfSavingHalfCredentials()
    {
        using var handler = new FakeLoginHandler { SendServiceToken = false };
        using var client = CreateClient(handler);

        var session = await client.BeginQrLoginAsync();
        var error = await Assert.ThrowsAsync<MiLoginException>(() => client.CompleteQrLoginAsync(session!));

        Assert.Contains("serviceToken", error.Message);
        Assert.False(client.HasCredentials);
    }

    [Fact]
    public async Task CompleteLogin_RetriesWhileServerIsNotReady()
    {
        using var handler = new FakeLoginHandler { PendingPolls = 2 };
        using var client = CreateClient(handler);

        var session = await client.BeginQrLoginAsync();
        var auth = await client.CompleteQrLoginAsync(session!);

        Assert.Equal("sts-service-token", auth.ServiceToken);
        Assert.Equal(3, handler.PollCount);
    }

    [Fact]
    public void SavedCredentials_HaveNoDuplicateKeys()
    {
        var store = new AuthStore(Path.Combine(_workDir, "auth.json"));
        var auth = new MiAuthData { UserId = "1", SSecurity = "s", CUserId = "c", ServiceToken = "t" };
        auth.SetExtra("userId", "cookie-version");
        auth.SetExtra("uLocale", "zh_CN");

        store.Save(auth);
        var text = File.ReadAllText(store.FilePath);

        Assert.Equal(1, CountOccurrences(text, "\"userId\":"));
        Assert.Contains("uLocale", text);
    }

    private MijiaApiClient CreateClient(HttpMessageHandler handler)
        => new(
            new MijiaApiOptions
            {
                AuthFilePath = Path.Combine(_workDir, "auth.json"),
                Locale = "zh_CN",
                LongPollingTimeout = TimeSpan.FromSeconds(5),
                RequestTimeout = TimeSpan.FromSeconds(5),
            },
            new HttpClient(handler));

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }

    private sealed class FakeLoginHandler : HttpMessageHandler
    {
        private const string ServiceLogin = """
        &&&START&&&{"code":70016,"desc":"登录验证失败","location":"https://account.xiaomi.com/fe/service/login?_json=true&sid=mijia&qs=%3Fsid%3Dmijia%26_json%3Dtrue&callback=https%3A%2F%2Fsts.api.mijia.tech%2Fmijia%2Fsts&_sign=sign"}
        """;

        private const string QrSession = """
        &&&START&&&{"loginUrl":"https://ak.account.xiaomi.com/longPolling/login?ticket=login","qr":"https://account.xiaomi.com/pass/qr/login?ticket=login","lp":"https://ak.lp.account.xiaomi.com/lp/s?k=ticket","timeout":300,"timeInterval":0,"code":0,"result":"ok"}
        """;

        private const string ScanConfirmed = """
        {"code":0,"userId":"4242","cUserId":"c-user","passToken":"qr-pass-token","ssecurity":"qr-ssecurity","location":"https://sts.api.mijia.tech/mijia/sts?userLoginToken=token"}
        """;

        /// <summary>是否下发 serviceToken，模拟回调没有带 cookie 的情况。</summary>
        public bool SendServiceToken { get; init; } = true;

        /// <summary>前几次轮询返回 500，验证客户端会重试。</summary>
        public int PendingPolls { get; init; }

        public int PollCount { get; private set; }

        public bool SawCookieOnCallback { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;

            if (path.EndsWith("/pass/serviceLogin", StringComparison.Ordinal))
            {
                return Task.FromResult(Json(ServiceLogin));
            }

            if (path.EndsWith("/longPolling/loginUrl", StringComparison.Ordinal))
            {
                return Task.FromResult(Json(QrSession));
            }

            if (path == "/lp/s")
            {
                PollCount++;
                if (PollCount <= PendingPolls)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
                }

                return Task.FromResult(Json(ScanConfirmed));
            }

            if (path == "/mijia/sts")
            {
                SawCookieOnCallback = request.Headers.TryGetValues("Cookie", out var cookie)
                                      && cookie.Any(v => v.Contains("passToken=qr-pass-token", StringComparison.Ordinal));

                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("ok", Encoding.UTF8, "text/plain"),
                };

                if (SendServiceToken)
                {
                    response.Headers.TryAddWithoutValidation(
                        "Set-Cookie",
                        "serviceToken=sts-service-token; Domain=sts.api.mijia.tech; Path=/");
                }

                return Task.FromResult(response);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json(string body)
            => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
