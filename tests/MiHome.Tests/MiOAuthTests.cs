using Xunit;
using System.Globalization;
using System.Net;
using System.Text;
using MiHome.Cloud;

namespace MiHome.Tests;

public class MiOAuthTests
{
    [Fact]
    public void AuthorizeUrl_UsesRegisteredClientAndDerivedState()
    {
        using var temp = new TempStore();
        using var oauth = new MiOAuthClient(new MiOAuthOptions(), temp.Store);

        var url = oauth.BuildAuthorizeUrl();

        Assert.StartsWith("https://account.xiaomi.com/oauth2/authorize?", url);
        Assert.Contains("client_id=2882303761520251711", url);
        Assert.Contains("response_type=code", url);
        Assert.Contains("redirect_uri=http%3A%2F%2Fhomeassistant.local%3A8123", url);
        Assert.Contains("skip_confirm=true", url);
        Assert.Contains($"state={oauth.State}", url);
        Assert.Contains("device_id=mihome-net.", url);

        Assert.Equal(url, oauth.BuildAuthorizeUrl());
    }

    [Theory]
    [InlineData("http://homeassistant.local:8123/?code=abc123&state=xyz", "abc123")]
    [InlineData("http://homeassistant.local:8123/?state=x&code=abc%2Bdef", "abc+def")]
    [InlineData("  abc123  ", "abc123")]
    [InlineData("", null)]
    [InlineData("http://homeassistant.local:8123/?state=1", null)]
    public void ExtractCode_HandlesRedirectAndRawInput(string input, string? expected)
        => Assert.Equal(expected, MiOAuthClient.ExtractCode(input));

    [Fact]
    public void DeviceId_IsPersistedAcrossInstances()
    {
        using var temp = new TempStore();

        string first;
        using (var oauth = new MiOAuthClient(new MiOAuthOptions(), temp.Store))
        {
            first = oauth.DeviceId;
        }

        using var again = new MiOAuthClient(new MiOAuthOptions(), temp.Store);
        Assert.Equal(first, again.DeviceId);
        Assert.StartsWith("mihome-net.", first);
    }

    [Fact]
    public void Load_ReadsTokenFromAuthFile_AndClearRemovesIt()
    {
        using var temp = new TempStore();
        var auth = new MiAuthData();
        auth.SetExtra("oauth.access_token", "AT");
        auth.SetExtra("oauth.refresh_token", "RT");
        auth.SetExtra(
            "oauth.expires_at",
            DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
        auth.SetExtra("oauth.device_id", "mihome-net.fixed");
        temp.Store.Save(auth);

        using var oauth = new MiOAuthClient(new MiOAuthOptions(), temp.Store);

        Assert.True(oauth.HasToken);
        Assert.Equal("AT", oauth.Token!.AccessToken);
        Assert.Equal("RT", oauth.Token.RefreshToken);
        Assert.False(oauth.Token.IsExpired);
        Assert.Equal("mihome-net.fixed", oauth.DeviceId);

        oauth.Clear();

        Assert.False(oauth.HasToken);
        using var reloaded = new MiOAuthClient(new MiOAuthOptions(), temp.Store);
        Assert.False(reloaded.HasToken);
        Assert.Equal("mihome-net.fixed", reloaded.DeviceId);
    }

    [Fact]
    public async Task ExchangeCode_ParsesTokenAndPersistsIt()
    {
        using var temp = new TempStore();
        var handler = new StubHandler(
            "{\"code\":0,\"result\":{\"access_token\":\"AT-1\",\"refresh_token\":\"RT-1\",\"expires_in\":7200}}");
        using var http = new HttpClient(handler);

        using var oauth = new MiOAuthClient(new MiOAuthOptions(), temp.Store, http);
        var token = await oauth.ExchangeCodeAsync("the-code");

        Assert.Equal("AT-1", token.AccessToken);
        Assert.Equal("RT-1", token.RefreshToken);
        Assert.True(token.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(50));
        Assert.True(token.ExpiresAt < DateTimeOffset.UtcNow.AddHours(2));

        var url = handler.LastUri!.OriginalString;
        Assert.Contains("/app/v2/ha/oauth/get_token?data=", url);
        Assert.Contains("code%22%3A%22the-code", url);
        Assert.Contains("client_id%22%3A2882303761520251711", url);

        using var reloaded = new MiOAuthClient(new MiOAuthOptions(), temp.Store);
        Assert.Equal("AT-1", reloaded.Token!.AccessToken);
    }

    [Fact]
    public async Task Unauthorized_ThrowsLoginException()
    {
        using var temp = new TempStore();
        using var http = new HttpClient(new StubHandler("{}", HttpStatusCode.Unauthorized));

        using var oauth = new MiOAuthClient(new MiOAuthOptions(), temp.Store, http);

        var error = await Assert.ThrowsAsync<MiLoginException>(() => oauth.ExchangeCodeAsync("x"));
        Assert.Equal(401, error.Code);
    }

    [Fact]
    public async Task GetToken_WithoutAuthorization_PromptsLogin()
    {
        using var temp = new TempStore();
        using var oauth = new MiOAuthClient(new MiOAuthOptions(), temp.Store);

        var error = await Assert.ThrowsAsync<MiLoginException>(() => oauth.GetTokenAsync());
        Assert.Contains("login --oauth", error.Message);
    }

    [Fact]
    public void Region_ChangesApiAndBrokerHosts()
    {
        var options = new MiOAuthOptions { CloudServer = "de" };

        Assert.Equal("de.ha.api.io.mi.com", options.EffectiveApiHost);
        Assert.Equal("de-ha.mqtt.io.mi.com", options.BrokerHost);
        Assert.Equal(8883, options.BrokerPort);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly string _body;
        private readonly HttpStatusCode _status;

        public StubHandler(string body, HttpStatusCode status = HttpStatusCode.OK)
        {
            _body = body;
            _status = status;
        }

        public Uri? LastUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(_status)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class TempStore : IDisposable
    {
        public TempStore()
        {
            Root = Path.Combine(Path.GetTempPath(), "mihome-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            Store = new AuthStore(Path.Combine(Root, "auth.json"));
        }

        public string Root { get; }

        public AuthStore Store { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // 清理失败不影响断言结果
            }
        }
    }
}
