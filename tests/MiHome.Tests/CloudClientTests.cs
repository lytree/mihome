using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using MiHome.Cloud;
using MiHome.Devices;
using MiHome.Spec;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 云客户端端到端测试：用假的 HTTP 通道校验「加密 → 签名 → 解密」全链路。
/// </summary>
public class CloudClientTests : IDisposable
{
    private readonly string _workDir = Path.Combine(Path.GetTempPath(), "mihome-tests", Guid.NewGuid().ToString("N"));

    public CloudClientTests()
    {
        Directory.CreateDirectory(_workDir);
        File.WriteAllText(Path.Combine(_workDir, "auth.json"), Fixtures.AuthJson);
    }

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
    public async Task GetProperty_SignsEncryptsAndDecrypts()
    {
        using var handler = new FakeCloudHandler(new Dictionary<string, JsonNode?>
        {
            ["/miotspec/prop/get"] = JsonNode.Parse("""[{"did":"123","siid":2,"piid":1,"code":0,"value":true}]"""),
        });

        using var client = CreateClient(handler);
        var result = await client.GetPropertyAsync("123", 2, 1);

        Assert.Equal(0, result.Code);
        Assert.Equal(true, result.Value);
        Assert.Equal("/miotspec/prop/get", handler.LastUri);
        Assert.Contains("\"siid\":2", handler.LastPlainData);
        Assert.Contains("\"datasource\":1", handler.LastPlainData);
    }

    [Fact]
    public async Task ApiError_IsThrownWithCode()
    {
        using var handler = new FakeCloudHandler(new Dictionary<string, JsonNode?>
        {
            ["/miotspec/prop/get"] = null,
        }, errorCode: -704042011);

        using var client = CreateClient(handler);
        var error = await Assert.ThrowsAsync<MiApiException>(() => client.GetPropertyAsync("123", 2, 1));

        Assert.Equal(-704042011, error.Code);
        Assert.Contains("设备离线", error.Message);
    }

    [Fact]
    public async Task GetHomesList_ReturnsHomes()
    {
        using var handler = new FakeCloudHandler(new Dictionary<string, JsonNode?>
        {
            ["/v2/homeroom/gethome_merged"] = JsonNode.Parse("""{"homelist":[{"id":"1","name":"我的家","uid":100}]}"""),
        });

        using var client = CreateClient(handler);
        var homes = await client.GetHomesListAsync();

        Assert.Single(homes);
        Assert.Equal("1", homes[0].Id);
        Assert.Equal("我的家", homes[0].Name);
    }

    [Fact]
    public async Task Device_ResolvesSpecAndReadsProperty()
    {
        using var handler = new FakeCloudHandler(new Dictionary<string, JsonNode?>
        {
            ["/v2/homeroom/gethome_merged"] = JsonNode.Parse("""{"homelist":[{"id":"1","name":"我的家","uid":100}]}"""),
            ["/home/home_device_list"] = JsonNode.Parse("""
            {
              "device_info": [
                { "did": "123", "name": "台灯", "model": "yeelink.light.lamp4",
                  "spec_type": "urn:miot-spec-v2:device:light:0000A001:yeelink-lamp4:1" }
              ],
              "has_more": false,
              "max_did": ""
            }
            """),
            ["/miotspec/prop/get"] = JsonNode.Parse("""[{"did":"123","siid":2,"piid":1,"code":0,"value":true}]"""),
            ["/miotspec/prop/set"] = JsonNode.Parse("""[{"did":"123","siid":2,"piid":2,"code":0}]"""),
        });

        using var client = CreateClient(handler);
        var specClient = new MiotSpecClient(Path.Combine(_workDir, "spec-cache"), new HttpClient(new StubHandler(Fixtures.LampSpec)));
        var device = await MijiaDevice.CreateAsync(client, name: "台灯", specClient: specClient, sleepBetweenRequests: TimeSpan.Zero);

        Assert.Equal("123", device.Did);
        Assert.Equal("yeelink.light.lamp4", device.Model);
        Assert.Contains("brightness", device.Properties.Keys);

        Assert.Equal(true, await device.GetAsync("on"));
        Assert.Equal("灯光.开关", $"{device.Properties["on"].Service.Description}.{device.Properties["on"].Description}");

        var setResult = await device.SetAsync("brightness", 60);
        Assert.Equal(0, setResult.Code);
        Assert.Contains("\"value\":60", handler.LastPlainData);

        await Assert.ThrowsAsync<ArgumentException>(() => device.SetAsync("brightness", 150));
        await Assert.ThrowsAsync<InvalidOperationException>(() => device.SetAsync("firmware-revision", "x"));
        await Assert.ThrowsAsync<ArgumentException>(() => device.GetAsync("not-exists"));
    }

    [Fact]
    public async Task RunAction_SendsArgumentsUnderInKey()
    {
        using var handler = new FakeCloudHandler(new Dictionary<string, JsonNode?>
        {
            ["/miotspec/action"] = JsonNode.Parse("""{"code":0}"""),
        });

        using var client = CreateClient(handler);
        var result = await client.RunActionAsync("123", 7, 4, new object?[] { "open lamp", 1 });

        Assert.Equal(0, result.Code);
        Assert.Equal("/miotspec/action", handler.LastUri);
        // 米家云的动作入参字段是 in，不是 value
        Assert.Contains("\"in\":[\"open lamp\",1]", handler.LastPlainData);
        Assert.DoesNotContain("\"value\"", handler.LastPlainData);
    }

    [Fact]
    public async Task RunAction_OmitsInKeyWhenNoArguments()
    {
        using var handler = new FakeCloudHandler(new Dictionary<string, JsonNode?>
        {
            ["/miotspec/action"] = JsonNode.Parse("""{"code":0}"""),
        });

        using var client = CreateClient(handler);
        await client.RunActionAsync("123", 2, 1);

        Assert.Equal("/miotspec/action", handler.LastUri);
        Assert.DoesNotContain("\"in\"", handler.LastPlainData);
    }

    [Fact]
    public async Task SpecClient_UsesCacheOnSecondCall()
    {
        var stub = new StubHandler(Fixtures.LampSpec, countOnly: false);
        using var http = new HttpClient(stub);
        var cacheDir = Path.Combine(_workDir, "spec-cache");
        var specClient = new MiotSpecClient(cacheDir, http);
        const string specType = "urn:miot-spec-v2:device:light:0000A001:yeelink-lamp4:1";

        var first = await specClient.GetAsync(specType);
        var second = await specClient.GetAsync(specType);

        Assert.Equal(1, stub.CallCount);
        Assert.Equal(first.Type, second.Type);
        Assert.Equal(first.Properties.Count, second.Properties.Count);
        Assert.True(File.Exists(Path.Combine(cacheDir, specType.Replace(':', '_') + ".json")));
    }

    private MijiaApiClient CreateClient(HttpMessageHandler handler)
        => new(
            new MijiaApiOptions
            {
                AuthFilePath = _workDir,
                ValidateTokenBeforeRequest = false,
                RequestTimeout = TimeSpan.FromSeconds(5),
            },
            new HttpClient(handler));
}

/// <summary>模拟米家云：解密请求、校验签名，并返回 RC4 加密的响应。</summary>
internal sealed class FakeCloudHandler : HttpMessageHandler
{
    private readonly Dictionary<string, JsonNode?> _routes;
    private readonly string _ssecurity;
    private readonly int _errorCode;

    public FakeCloudHandler(Dictionary<string, JsonNode?> routes, string? ssecurity = null, int errorCode = 0)
    {
        _routes = routes;
        _ssecurity = ssecurity ?? Fixtures.SSecurity;
        _errorCode = errorCode;
    }

    public string? LastUri { get; private set; }

    public string? LastPlainData { get; private set; }

    public int Requests { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests++;

        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var form = ParseForm(body);

        Assert.True(form.ContainsKey("signature"), "请求缺少 signature");
        Assert.True(form.ContainsKey("rc4_hash__"), "请求缺少 rc4_hash__");
        Assert.True(form.ContainsKey("ssecurity"), "请求缺少 ssecurity");
        Assert.True(form.ContainsKey("_nonce"), "请求缺少 _nonce");
        Assert.Equal(_ssecurity, form["ssecurity"]);

        LastUri = request.RequestUri!.AbsolutePath;
        if (LastUri.StartsWith("/app/", StringComparison.Ordinal))
        {
            // 业务 API 的 BaseUrl 为 https://api.mijia.tech/app，签名只覆盖相对路径
            LastUri = LastUri[4..];
        }
        var signedNonce = MiCrypto.GetSignedNonce(_ssecurity, form["_nonce"]);
        LastPlainData = MiCrypto.DecryptRc4(signedNonce, form["data"]);

        // 1) 明文参数签名 = 解密后的 rc4_hash__
        var plainSignature = MiCrypto.Sign(LastUri, "POST", signedNonce, new[]
        {
            new KeyValuePair<string, string>("data", LastPlainData),
        });
        Assert.True(plainSignature == MiCrypto.DecryptRc4(signedNonce, form["rc4_hash__"]),
            $"uri={LastUri}\nplain={LastPlainData}\nsn={signedNonce}\nexp={plainSignature}\nact={MiCrypto.DecryptRc4(signedNonce, form["rc4_hash__"])}\nraw={form["data"]}\nnonce={form["_nonce"]}");

        // 2) 密文参数签名 = signature
        var encryptedSignature = MiCrypto.Sign(LastUri, "POST", signedNonce, new[]
        {
            new KeyValuePair<string, string>("data", form["data"]),
            new KeyValuePair<string, string>("rc4_hash__", form["rc4_hash__"]),
        });
        Assert.Equal(encryptedSignature, form["signature"]);

        var payload = new JsonObject { ["code"] = _errorCode };
        if (_errorCode == 0 && _routes.TryGetValue(LastUri, out var result))
        {
            payload["result"] = result?.DeepClone();
        }
        else if (_errorCode != 0)
        {
            // 故意不返回 message，验证客户端会回退到内置错误码字典
        }

        var cipher = MiCrypto.EncryptRc4(signedNonce, payload.ToJsonString());
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(cipher, Encoding.UTF8, "text/plain"),
        };
    }

    private static Dictionary<string, string> ParseForm(string body)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var index = pair.IndexOf('=', StringComparison.Ordinal);
            var key = Uri.UnescapeDataString(pair[..index].Replace('+', ' '));
            var value = Uri.UnescapeDataString(pair[(index + 1)..].Replace('+', ' '));
            map[key] = value;
        }

        return map;
    }
}

/// <summary>固定返回一段 JSON 的桩通道（用于模拟 miot-spec.org）。</summary>
internal sealed class StubHandler : HttpMessageHandler
{
    private readonly string _body;

    public StubHandler(string body, bool countOnly = true) => _body = body;

    public int CallCount { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        CallCount++;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(_body, Encoding.UTF8, "application/json"),
        });
    }
}
