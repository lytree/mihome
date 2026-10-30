using System.Net;
using System.Text;
using System.Text.Json;
using MiHome.Web;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 规则命中通知：载荷格式、错误码、重试、去重、URL 脱敏与配置持久化。
/// 全部走假 <see cref="HttpMessageHandler"/>，不发真实请求。
/// </summary>
public sealed class NotificationTests : IDisposable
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
        }
    }

    // ------------------------------------------------------------ 假接收端

    private sealed class Recorder : HttpMessageHandler
    {
        private readonly Func<int, HttpResponseMessage> _respond;

        public Recorder(Func<int, HttpResponseMessage> respond) => _respond = respond;

        public List<(string Url, string Body)> Calls { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add((request.RequestUri?.ToString() ?? string.Empty, body));
            return _respond(Calls.Count);
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static NotificationService NewService(string directory, Recorder recorder)
        => new(directory, new HttpClient(recorder));

    private static NotificationSettings Enabled(string format = "wecom", int minInterval = 0)
        => new()
        {
            Enabled = true,
            Url = "https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=abc123",
            Format = format,
            MinIntervalSeconds = minInterval,
        };

    // ------------------------------------------------------------ 载荷

    [Fact]
    public async Task Send_WecomPayload_IsTextMessage()
    {
        var recorder = new Recorder(_ => Json("{\"errcode\":0,\"errmsg\":\"ok\"}"));
        var service = NewService(_directory, recorder);
        service.Update(Enabled());

        var result = await service.SendAsync("规则", "【米家】客厅灯已打开");

        Assert.True(result.Ok);
        Assert.Equal("sent", result.Status);
        var body = JsonDocument.Parse(Assert.Single(recorder.Calls).Body);
        Assert.Equal("text", body.RootElement.GetProperty("msgtype").GetString());
        Assert.Equal("【米家】客厅灯已打开", body.RootElement.GetProperty("text").GetProperty("content").GetString());
    }

    [Fact]
    public async Task Send_Dingtalk_UsesSamePayloadShape()
    {
        var recorder = new Recorder(_ => Json("{\"errcode\":0}"));
        var service = NewService(_directory, recorder);
        service.Update(Enabled("dingtalk"));

        await service.SendAsync("规则", "门磁打开");

        var body = JsonDocument.Parse(Assert.Single(recorder.Calls).Body);
        Assert.Equal("text", body.RootElement.GetProperty("msgtype").GetString());
    }

    [Fact]
    public async Task Send_GenericFormat_CarriesTitleAndText()
    {
        var recorder = new Recorder(_ => Json("{}"));
        var service = NewService(_directory, recorder);
        service.Update(Enabled("generic"));

        await service.SendAsync("回家开灯", "客厅灯已打开");

        var body = JsonDocument.Parse(Assert.Single(recorder.Calls).Body);
        Assert.Equal("回家开灯", body.RootElement.GetProperty("title").GetString());
        Assert.Equal("客厅灯已打开", body.RootElement.GetProperty("text").GetString());
    }

    // ------------------------------------------------------------ 失败路径

    [Fact]
    public async Task Send_ErrcodeNonZero_IsFailureAndNotRetried()
    {
        var recorder = new Recorder(_ => Json("{\"errcode\":93000,\"errmsg\":\"invalid webhook url\"}"));
        var service = NewService(_directory, recorder);
        service.Update(Enabled());

        var result = await service.SendAsync("规则", "hello");

        Assert.False(result.Ok);
        Assert.Equal("failed", result.Status);
        Assert.Contains("93000", service.Snapshot().LastError);
        Assert.Single(recorder.Calls);
    }

    [Fact]
    public async Task Send_ServerError_IsRetriedOnce()
    {
        var recorder = new Recorder(count => count == 1
            ? Json("boom", HttpStatusCode.InternalServerError)
            : Json("{\"errcode\":0}"));
        var service = NewService(_directory, recorder);
        service.Update(Enabled());

        var result = await service.SendAsync("规则", "hello");

        Assert.True(result.Ok);
        Assert.Equal(2, recorder.Calls.Count);
        Assert.Equal(1, service.Snapshot().SentCount);
    }

    [Fact]
    public async Task Send_ClientError_IsNotRetried()
    {
        var recorder = new Recorder(_ => Json("nope", HttpStatusCode.Forbidden));
        var service = NewService(_directory, recorder);
        service.Update(Enabled());

        var result = await service.SendAsync("规则", "hello");

        Assert.False(result.Ok);
        Assert.Single(recorder.Calls);
        Assert.Contains("403", service.Snapshot().LastError);
    }

    // ------------------------------------------------------------ 去重与开关

    [Fact]
    public async Task Send_SameTextTwice_WithinInterval_IsSkipped()
    {
        var recorder = new Recorder(_ => Json("{\"errcode\":0}"));
        var service = NewService(_directory, recorder);
        service.Update(Enabled(minInterval: 60));

        Assert.True((await service.SendAsync("规则", "同一句话")).Ok);
        var second = await service.SendAsync("规则", "同一句话");

        Assert.Equal("skipped", second.Status);
        Assert.Single(recorder.Calls);
        Assert.Equal(1, service.Snapshot().SkippedCount);
    }

    [Fact]
    public async Task Send_TestMessage_BypassesDedupe()
    {
        var recorder = new Recorder(_ => Json("{\"errcode\":0}"));
        var service = NewService(_directory, recorder);
        service.Update(Enabled(minInterval: 600));

        await service.SendAsync("测试", "同一句话", isTest: true);
        await service.SendAsync("测试", "同一句话", isTest: true);

        Assert.Equal(2, recorder.Calls.Count);
    }

    [Fact]
    public async Task Send_WhenDisabled_IsSkippedWithoutRequest()
    {
        var recorder = new Recorder(_ => Json("{\"errcode\":0}"));
        var service = NewService(_directory, recorder);

        var result = await service.SendAsync("规则", "hello");

        Assert.Equal("skipped", result.Status);
        Assert.Empty(recorder.Calls);
    }

    // ------------------------------------------------------------ 配置

    [Fact]
    public void Update_EnabledWithoutUrl_Throws400()
    {
        var service = NewService(_directory, new Recorder(_ => Json("{}")));

        var ex = Assert.Throws<PlatformException>(() => service.Update(new NotificationSettings { Enabled = true }));

        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public void Update_NonHttpUrl_Throws400()
    {
        var service = NewService(_directory, new Recorder(_ => Json("{}")));

        var ex = Assert.Throws<PlatformException>(() => service.Update(new NotificationSettings
        {
            Enabled = true,
            Url = "file:///c:/temp/notify.json",
        }));

        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public void Update_ClampsAndNormalizes()
    {
        var service = NewService(_directory, new Recorder(_ => Json("{}")));

        var dto = service.Update(new NotificationSettings
        {
            Enabled = false,
            Url = "  https://example.com/hook  ",
            Format = "WECOM",
            NotifyOn = "sometimes",
            MinIntervalSeconds = 99999,
            TimeoutSeconds = 1,
        });

        Assert.Equal("wecom", dto.Format);
        Assert.Equal("always", dto.NotifyOn);
        Assert.Equal(3600, dto.MinIntervalSeconds);
        Assert.Equal(2, dto.TimeoutSeconds);
        Assert.Equal("https://example.com/hook", dto.Url);
    }

    [Fact]
    public void Snapshot_MasksQueryString()
    {
        var service = NewService(_directory, new Recorder(_ => Json("{}")));
        service.Update(Enabled());

        var dto = service.Snapshot();

        Assert.Equal("https://qyapi.weixin.qq.com/cgi-bin/webhook/send?***", dto.UrlMasked);
        Assert.DoesNotContain("abc123", dto.UrlMasked);
    }

    [Fact]
    public void Settings_PersistAndReload()
    {
        NewService(_directory, new Recorder(_ => Json("{}"))).Update(Enabled("dingtalk", minInterval: 45));

        var reloaded = NewService(_directory, new Recorder(_ => Json("{}"))).Snapshot();

        Assert.True(reloaded.Enabled);
        Assert.Equal("dingtalk", reloaded.Format);
        Assert.Equal(45, reloaded.MinIntervalSeconds);
        Assert.True(File.Exists(Path.Combine(_directory, "notify.json")));
    }

    [Fact]
    public void Settings_CorruptFile_FallsBackToDisabled()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "notify.json"), "{ 半截");

        var dto = NewService(_directory, new Recorder(_ => Json("{}"))).Snapshot();

        Assert.False(dto.Enabled);
    }
}
