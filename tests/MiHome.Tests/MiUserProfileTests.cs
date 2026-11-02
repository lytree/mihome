using System.Net;
using System.Text;
using MiHome.Cloud;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 登录响应携带的账号资料（nickName / icon）与头像缓存：
/// 字段来自扫码确认响应（对应原版 pollQrSession 的 cookies.nickName / icon），
/// 头像按魔数落盘，二次调用直接命中缓存。
/// </summary>
public class MiUserProfileTests : IDisposable
{
    private readonly string _workDir = Path.Combine(Path.GetTempPath(), "mihome-tests", Guid.NewGuid().ToString("N"));

    public MiUserProfileTests() => Directory.CreateDirectory(_workDir);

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
    public async Task CompleteLogin_StoresNickNameAndIcon()
    {
        using var handler = new FakeProfileHandler(sendProfile: true);
        using var client = CreateClient(handler);

        var session = await client.BeginQrLoginAsync();
        await client.CompleteQrLoginAsync(session!);

        Assert.Equal("小明", client.NickName);
        Assert.Equal("https://cdn.avatar.example/u/4242.png", client.AvatarUrl);

        // 资料要随凭据一起持久化，重启后仍在
        var persisted = new AuthStore(Path.Combine(_workDir, "auth.json")).Load();
        Assert.Equal("小明", persisted?.GetExtra("nickName"));
        Assert.Equal("https://cdn.avatar.example/u/4242.png", persisted?.GetExtra("icon"));
    }

    [Fact]
    public async Task CompleteLogin_WithoutProfileFields_KeepsPropertiesNull()
    {
        using var handler = new FakeProfileHandler(sendProfile: false);
        using var client = CreateClient(handler);

        var session = await client.BeginQrLoginAsync();
        await client.CompleteQrLoginAsync(session!);

        Assert.Null(client.NickName);
        Assert.Null(client.AvatarUrl);
        Assert.Null(await client.DownloadAvatarAsync());
    }

    [Fact]
    public async Task DownloadAvatar_PersistsByMagicBytesAndHitsCache()
    {
        using var handler = new FakeProfileHandler(sendProfile: true);
        using var client = CreateClient(handler);

        var session = await client.BeginQrLoginAsync();
        await client.CompleteQrLoginAsync(session!);

        var path = await client.DownloadAvatarAsync();

        Assert.NotNull(path);
        Assert.True(File.Exists(path));
        Assert.EndsWith(".png", path, StringComparison.Ordinal);

        // 二次调用命中缓存：服务端不再收到取图请求
        var again = await client.DownloadAvatarAsync();
        Assert.Equal(path, again);
        Assert.Equal(1, handler.AvatarFetchCount);
    }

    private MijiaApiClient CreateClient(FakeProfileHandler handler)
        => new(
            new MijiaApiOptions
            {
                AuthFilePath = Path.Combine(_workDir, "auth.json"),
                Locale = "zh_CN",
                LongPollingTimeout = TimeSpan.FromSeconds(5),
                RequestTimeout = TimeSpan.FromSeconds(5),
            },
            new HttpClient(handler));

    private sealed class FakeProfileHandler(bool sendProfile) : HttpMessageHandler
    {
        private const string QrSession = """
        &&&START&&&{"loginUrl":"https://ak.account.xiaomi.com/longPolling/login?ticket=login","qr":"https://account.xiaomi.com/pass/qr/login?ticket=login","lp":"https://ak.lp.account.xiaomi.com/lp/s?k=ticket","timeout":300,"timeInterval":0,"code":0,"result":"ok"}
        """;

        private const string ServiceLogin = """
        &&&START&&&{"code":70016,"desc":"登录验证失败","location":"https://account.xiaomi.com/fe/service/login?_json=true&sid=mijia&callback=https%3A%2F%2Fsts.api.mijia.tech%2Fmijia%2Fsts&_sign=sign"}
        """;

        /// <summary>PNG 魔数开头的最小图片字节。</summary>
        private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00];

        public int AvatarFetchCount { get; private set; }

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
                var payload = sendProfile
                    ? """{"code":0,"userId":"4242","cUserId":"c-user","passToken":"qr-pass-token","ssecurity":"qr-ssecurity","nickName":"小明","icon":"https://cdn.avatar.example/u/4242.png","location":"https://sts.api.mijia.tech/mijia/sts?userLoginToken=token"}"""
                    : """{"code":0,"userId":"4242","cUserId":"c-user","passToken":"qr-pass-token","ssecurity":"qr-ssecurity","location":"https://sts.api.mijia.tech/mijia/sts?userLoginToken=token"}""";
                return Task.FromResult(Json(payload));
            }

            if (path == "/mijia/sts")
            {
                var sts = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("ok", Encoding.UTF8, "text/plain"),
                };
                sts.Headers.TryAddWithoutValidation(
                    "Set-Cookie",
                    "serviceToken=sts-service-token; Domain=sts.api.mijia.tech; Path=/");
                return Task.FromResult(sts);
            }

            if (path.Contains("/u/4242.png", StringComparison.Ordinal))
            {
                AvatarFetchCount++;
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(PngBytes),
                };
                response.Content.Headers.ContentType = new("image/png");
                return Task.FromResult(response);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json(string body)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            return response;
        }
    }
}
