using MiHome.Web;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 访问令牌：回环判断、令牌生成与复用、Cookie 派生、固定时间比较、登录节流。
/// 中间件的 401/302 行为由接口冒烟覆盖，这里只测纯逻辑。
/// </summary>
public sealed class AccessTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mihome-tests", Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // 临时目录删不掉不影响断言
        }
    }

    private PlatformOptions Options(string listen = "http://127.0.0.1:5080", string? token = null, bool noAuth = false)
        => new() { Listen = listen, DataDirectory = _directory, AuthToken = token, DisableAuth = noAuth };

    private string TokenFile => Path.Combine(_directory, "access.json");

    // ------------------------------------------------------------ 监听地址

    [Theory]
    [InlineData("http://127.0.0.1:5080")]
    [InlineData("http://localhost:5080")]
    [InlineData("http://[::1]:5080")]
    [InlineData("http://127.0.0.1:5080;http://localhost:5081")]
    public void LoopbackListen_NeedsNoToken(string listen)
    {
        Assert.True(AccessControl.IsLoopbackOnly(listen));
        Assert.False(new AccessControl(Options(listen)).Required);
    }

    [Theory]
    [InlineData("http://0.0.0.0:5080")]
    [InlineData("http://192.168.1.5:5080")]
    [InlineData("http://*:5080")]
    [InlineData("http://127.0.0.1:5080;http://0.0.0.0:5080")]
    public void PublicListen_RequiresToken(string listen)
    {
        Assert.False(AccessControl.IsLoopbackOnly(listen));
        Assert.True(new AccessControl(Options(listen)).Required);
    }

    [Fact]
    public void EmptyListen_TreatedAsLoopback()
    {
        Assert.True(AccessControl.IsLoopbackOnly(null));
        Assert.True(AccessControl.IsLoopbackOnly("   "));
    }

    [Fact]
    public void LoopbackHost_RecognizesIpv6Brackets()
    {
        Assert.True(AccessControl.IsLoopbackHost("[::1]"));
        Assert.True(AccessControl.IsLoopbackHost("::1"));
        Assert.True(AccessControl.IsLoopbackHost("127.0.0.5"));
        Assert.False(AccessControl.IsLoopbackHost("10.0.0.1"));
        Assert.False(AccessControl.IsLoopbackHost(null));
    }

    // ------------------------------------------------------------ 令牌来源

    [Fact]
    public void PublicListen_GeneratesTokenOnceAndReusesIt()
    {
        var first = new AccessControl(Options("http://0.0.0.0:5080"));

        Assert.True(first.Required);
        Assert.Equal(32, first.Token.Length);
        Assert.True(File.Exists(TokenFile));

        // 重启：同一个令牌，否则每次重启手机都要重新输一遍
        var second = new AccessControl(Options("http://0.0.0.0:5080"));
        Assert.Equal(first.Token, second.Token);
        Assert.Contains(first.Token, File.ReadAllText(TokenFile));
    }

    [Fact]
    public void LoopbackListen_WritesNoTokenFile()
    {
        var access = new AccessControl(Options());

        Assert.False(access.Required);
        Assert.Empty(access.Token);
        Assert.False(File.Exists(TokenFile));
    }

    [Fact]
    public void LoopbackListen_KeepsExistingTokenFile()
    {
        // 先对外监听生成一份，再改回本机：文件不能被清掉，否则下次对外又换令牌
        new AccessControl(Options("http://0.0.0.0:5080"));
        var token = File.ReadAllText(TokenFile);

        var local = new AccessControl(Options());
        Assert.False(local.Required);
        Assert.Equal(token, File.ReadAllText(TokenFile));
    }

    [Fact]
    public void ExplicitToken_WinsOnLoopbackAndIsNotPersisted()
    {
        var access = new AccessControl(Options(token: "my-own-secret"));

        Assert.True(access.Required);
        Assert.Equal("my-own-secret", access.Token);
        Assert.False(File.Exists(TokenFile));
    }

    [Fact]
    public void TooShortToken_IsRejected()
    {
        var error = Assert.Throws<ArgumentException>(() => new AccessControl(Options(token: "abc")));
        Assert.Contains("8", error.Message);
    }

    [Fact]
    public void DisableAuth_TurnsOffEvenOnPublicListen()
    {
        var access = new AccessControl(Options("http://0.0.0.0:5080", noAuth: true));

        Assert.False(access.Required);
        Assert.False(access.LoopbackOnly);
    }

    [Fact]
    public void CorruptTokenFile_FallsBackToNewToken()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(TokenFile, "{ 半截");

        var access = new AccessControl(Options("http://0.0.0.0:5080"));

        Assert.Equal(32, access.Token.Length);
        Assert.Contains(access.Token, File.ReadAllText(TokenFile));
    }

    // ------------------------------------------------------------ 校验

    [Fact]
    public void Matches_AcceptsTokenAndRejectsOthers()
    {
        var access = new AccessControl(Options(token: "correct-horse-battery"));

        Assert.True(access.Matches("correct-horse-battery"));
        Assert.True(access.Matches("  correct-horse-battery  "));
        Assert.False(access.Matches("correct-horse-batterY"));
        Assert.False(access.Matches("correct-horse-batter"));
        Assert.False(access.Matches(""));
        Assert.False(access.Matches(null));
    }

    [Fact]
    public void CookieValue_IsDerivedNotTheToken()
    {
        var access = new AccessControl(Options(token: "correct-horse-battery"));

        // 44 字节的 SHA-256 做 Base64Url 是 43 个字符，且原样搜不到令牌
        Assert.Equal(43, access.CookieValue.Length);
        Assert.DoesNotContain("correct-horse-battery", access.CookieValue);
        Assert.DoesNotContain('+', access.CookieValue);
        Assert.DoesNotContain('/', access.CookieValue);

        // 同一个令牌换进程也得到同一个 Cookie：服务重启后浏览器不用重新登录
        var other = new AccessControl(Options(token: "correct-horse-battery"));
        Assert.Equal(access.CookieValue, other.CookieValue);
    }

    [Fact]
    public void CookieValue_DiffersPerToken()
    {
        var a = new AccessControl(Options(token: "token-aaaaaaaa"));
        var b = new AccessControl(Options(token: "token-bbbbbbbb"));

        Assert.NotEqual(a.CookieValue, b.CookieValue);
    }

    [Fact]
    public void PublicPath_CoversStaticAndAuthOnly()
    {
        Assert.True(AccessControl.IsPublicPath("/"));
        Assert.True(AccessControl.IsPublicPath("/app.js"));
        Assert.True(AccessControl.IsPublicPath("/index.html"));
        Assert.True(AccessControl.IsPublicPath("/api/auth/status"));
        Assert.True(AccessControl.IsPublicPath("/api/auth/login"));
        Assert.False(AccessControl.IsPublicPath("/api/devices"));
        Assert.False(AccessControl.IsPublicPath("/api/events/stream"));
        Assert.False(AccessControl.IsPublicPath("/api/history/demo-ht/export"));
    }

    // ------------------------------------------------------------ 节流

    [Fact]
    public void Throttle_BlocksAfterFiveFailuresThenRecovers()
    {
        var throttle = new AccessThrottle(maxFailures: 5, window: TimeSpan.FromMinutes(10), penalty: TimeSpan.FromSeconds(60));
        var now = DateTimeOffset.UnixEpoch;

        for (var i = 0; i < 4; i++)
        {
            throttle.RecordFailure("1.2.3.4", now);
            Assert.False(throttle.Blocked("1.2.3.4", now));
        }

        throttle.RecordFailure("1.2.3.4", now);
        Assert.True(throttle.Blocked("1.2.3.4", now));

        // 换一个来源不受影响
        Assert.False(throttle.Blocked("5.6.7.8", now));

        // 锁定到期后放行，并从头计数
        Assert.False(throttle.Blocked("1.2.3.4", now.AddSeconds(61)));
        throttle.RecordFailure("1.2.3.4", now.AddSeconds(61));
        Assert.False(throttle.Blocked("1.2.3.4", now.AddSeconds(61)));
    }

    [Fact]
    public void Throttle_SuccessResetsCounter()
    {
        var throttle = new AccessThrottle(maxFailures: 3);
        var now = DateTimeOffset.UnixEpoch;

        throttle.RecordFailure("1.2.3.4", now);
        throttle.RecordFailure("1.2.3.4", now);
        throttle.Reset("1.2.3.4");
        throttle.RecordFailure("1.2.3.4", now);

        Assert.False(throttle.Blocked("1.2.3.4", now));
    }

    [Fact]
    public void Throttle_FailuresOutsideWindowDoNotAccumulate()
    {
        var throttle = new AccessThrottle(maxFailures: 3, window: TimeSpan.FromMinutes(10));
        var now = DateTimeOffset.UnixEpoch;

        throttle.RecordFailure("1.2.3.4", now);
        throttle.RecordFailure("1.2.3.4", now.AddMinutes(6));
        throttle.RecordFailure("1.2.3.4", now.AddMinutes(12));

        // 第三次落在第二次之后 6 分钟，窗口内只剩 2 次
        Assert.False(throttle.Blocked("1.2.3.4", now.AddMinutes(12)));
    }
}
