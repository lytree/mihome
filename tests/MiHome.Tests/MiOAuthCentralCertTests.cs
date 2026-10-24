using Xunit;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using MiHome.Cloud;

namespace MiHome.Tests;

public sealed class MiOAuthCentralCertTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "mihome-central-oauth-" + Guid.NewGuid().ToString("N"));

    public MiOAuthCentralCertTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // 文件仍被占用时忽略
        }
    }

    [Fact]
    public async Task GetCentralCertificate_SendsCsrWithHaHeaders()
    {
        var handler = new QueueHandler(
            ("""{"code":0,"result":{"access_token":"AT-1","refresh_token":"RT-1","expires_in":7200}}""", HttpStatusCode.OK),
            ("""{"code":0,"result":{"cert":"-----BEGIN CERTIFICATE-----\nMIIB\n-----END CERTIFICATE-----\n"}}""", HttpStatusCode.OK));

        using var http = new HttpClient(handler);
        using var oauth = new MiOAuthClient(
            new MiOAuthOptions(),
            new AuthStore(Path.Combine(_root, "auth.json")),
            http);

        await oauth.ExchangeCodeAsync("the-code");
        var cert = await oauth.GetCentralCertificateAsync(
            "-----BEGIN CERTIFICATE REQUEST-----\nMIIB\n-----END CERTIFICATE REQUEST-----\n");

        Assert.Contains("BEGIN CERTIFICATE", cert);

        var request = handler.Requests[1];
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Contains("/app/v2/ha/oauth/get_central_crt", request.RequestUri!.AbsolutePath);

        // 官方实现的 Authorization 里 Bearer 与令牌之间没有空格，不能“修正”
        Assert.Equal("BearerAT-1", request.Headers.GetValues("Authorization").Single());
        Assert.Equal("haapi", request.Headers.GetValues("X-Client-BizId").Single());
        Assert.Equal(MiOAuthOptions.DefaultClientId, request.Headers.GetValues("X-Client-AppId").Single());

        var body = JsonNode.Parse(handler.Bodies[1])!.AsObject();
        var encoded = body["csr"]!.GetValue<string>();
        var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
        Assert.Contains("BEGIN CERTIFICATE REQUEST", decoded);
    }

    [Fact]
    public async Task GetCentralCertificate_ThrowsWhenCertMissing()
    {
        var handler = new QueueHandler(
            ("""{"code":0,"result":{"access_token":"AT-1","expires_in":7200}}""", HttpStatusCode.OK),
            ("""{"code":0,"result":{}}""", HttpStatusCode.OK));

        using var http = new HttpClient(handler);
        using var oauth = new MiOAuthClient(
            new MiOAuthOptions(),
            new AuthStore(Path.Combine(_root, "auth.json")),
            http);

        await oauth.ExchangeCodeAsync("the-code");

        var error = await Assert.ThrowsAsync<MiLoginException>(
            () => oauth.GetCentralCertificateAsync("csr"));

        Assert.Contains("证书签发失败", error.Message);
    }

    private sealed class QueueHandler : HttpMessageHandler
    {
        private readonly Queue<(string Body, HttpStatusCode Status)> _responses;

        public QueueHandler(params (string Body, HttpStatusCode Status)[] responses)
            => _responses = new Queue<(string, HttpStatusCode)>(responses);

        public List<HttpRequestMessage> Requests { get; } = new();

        public List<string> Bodies { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null
                ? string.Empty
                : request.Content.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult());

            var (body, status) = _responses.Count > 0 ? _responses.Dequeue() : ("{}", HttpStatusCode.OK);

            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }
}
