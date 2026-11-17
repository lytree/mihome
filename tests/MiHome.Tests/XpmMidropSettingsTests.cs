using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Xpm;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 互传设置类方法的映射：接收目录（<c>midrop.get/setDownloadFolder</c>）与
/// 本机名称（<c>midrop.get/setDeviceName</c>）。
/// <para>字段名按 6.0.0.39 实测：回包 <c>downloadFolder</c> / <c>deviceName</c>，且都是
/// <c>{code, data:{…}, message}</c> 结构。</para>
/// </summary>
public sealed class XpmMidropSettingsTests
{
    [Fact]
    public async Task GetFolder_MapsDownloadFolderField()
    {
        var fake = new RecordingXpm(new JsonObject { ["downloadFolder"] = @"C:\Users\a\Downloads" });

        var result = await CallAsync(fake, InterconnectMethods.GetFileTransferFolder);

        Assert.Equal(@"C:\Users\a\Downloads", result!["folder"]!.GetValue<string>());
        Assert.Equal("smartshare.midrop.getDownloadFolder", fake.LastMethod);
    }

    [Fact]
    public async Task SetFolder_SendsDownloadFolderPayload()
    {
        var fake = new RecordingXpm(new JsonObject { ["ok"] = true });

        await CallAsync(
            fake,
            InterconnectMethods.SetFileTransferFolder,
            new JsonObject { ["folder"] = @"D:\接收" });

        Assert.Equal("smartshare.midrop.setDownloadFolder", fake.LastMethod);
        Assert.Equal(@"D:\接收", fake.LastParameters!["downloadFolder"]!.GetValue<string>());
    }

    [Fact]
    public async Task SetFolder_WithoutFolder_ThrowsInvalidParams()
    {
        var fake = new RecordingXpm(new JsonObject());

        var error = await Assert.ThrowsAsync<InterconnectException>(
            () => CallAsync(fake, InterconnectMethods.SetFileTransferFolder, new JsonObject()));

        Assert.Equal(InterconnectErrors.InvalidParams, error.Code);
    }

    [Fact]
    public async Task GetDeviceName_MapsDeviceNameField()
    {
        var fake = new RecordingXpm(new JsonObject { ["deviceName"] = "杨子豪" });

        var result = await CallAsync(fake, InterconnectMethods.GetLocalDeviceName);

        Assert.Equal("杨子豪", result!["name"]!.GetValue<string>());
        Assert.Equal("smartshare.midrop.getDeviceName", fake.LastMethod);
    }

    [Fact]
    public async Task SetDeviceName_RequiresName()
    {
        var fake = new RecordingXpm(new JsonObject { ["ok"] = true });

        await CallAsync(
            fake,
            InterconnectMethods.SetLocalDeviceName,
            new JsonObject { ["name"] = "lytree 的电脑" });

        Assert.Equal("smartshare.midrop.setDeviceName", fake.LastMethod);
        Assert.Equal("lytree 的电脑", fake.LastParameters!["deviceName"]!.GetValue<string>());
    }

    private static Task<JsonNode?> CallAsync(
        IXpmSmartShareClient fake,
        string method,
        JsonObject? parameters = null)
        => new XpmInterconnectCaller(fake).CallAsync(method, parameters, null, CancellationToken.None);

    /// <summary>记录最后一次调用的方法与载荷，回一段固定 data。</summary>
    private sealed class RecordingXpm(JsonObject response) : IXpmSmartShareClient
    {
        public string? LastMethod { get; private set; }

        public JsonObject? LastParameters { get; private set; }

        public Task<JsonNode?> InvokeAsync(
            string method,
            JsonObject? parameters,
            int? timeoutMs,
            CancellationToken cancellationToken)
        {
            LastMethod = method;
            LastParameters = parameters;
            return Task.FromResult<JsonNode?>(response.DeepClone());
        }
    }
}
