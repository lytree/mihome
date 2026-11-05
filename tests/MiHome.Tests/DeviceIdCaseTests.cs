using System.Text.Json.Nodes;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 妙享桌面「点了完全没反应」的根因回归：原生 <c>smart_share::DevicesManager</c> 按字符串
/// **精确匹配**查设备表，deviceId 大小写被改就会判定为「非 Lyra 设备」，走进不投屏的
/// <c>sdk_type 1</c> 兜底分支。因此发往原生的 id 必须与 <c>listDevices</c> 返回的原样一致。
/// </summary>
public sealed class DeviceIdCaseTests
{
    [Theory]
    [InlineData("7A6B12A2", "7A6B12A2")]
    [InlineData("7a6b12a2", "7a6b12a2")]
    [InlineData("D367017C", "D367017C")]
    public void ForNative_KeepsEightHexCaseAsIs(string input, string expected)
        => Assert.Equal(expected, DeviceIdCodec.ForNative(input));

    [Theory]
    [InlineData("10001", "00010001")]
    [InlineData("0X10001", "00010001")]
    [InlineData("A1B", "00000A1B")]
    [InlineData("  7A6B12A2  ", "7A6B12A2")]
    [InlineData("not-a-hex-device", "not-a-hex-device")]
    public void ForNative_PadsShortFormsAndPreservesStyle(string input, string expected)
        => Assert.Equal(expected, DeviceIdCodec.ForNative(input));

    [Fact]
    public void Normalize_StillProducesLowercaseForHostEcho()
        => Assert.Equal("7a6b12a2", DeviceIdCodec.Normalize("7A6B12A2"));

    [Fact]
    public async Task OpenSharedDesktop_SendsNativeCasedDeviceId()
    {
        var caller = new CapturingCaller();
        var client = new InterconnectClient(caller);

        await client.OpenSharedDesktopAsync("7A6B12A2");

        var call = Assert.Single(caller.Calls, c => c.Method == InterconnectMethods.OpenSharedDesktop);
        Assert.Equal("7A6B12A2", call.Parameters?["deviceId"]?.GetValue<string>());
    }

    [Fact]
    public async Task ActivateSharedDesktop_SendsNativeCasedDeviceId()
    {
        var caller = new CapturingCaller();
        var client = new InterconnectClient(caller);

        await client.ActivateSharedDesktopAsync("7A6B12A2");

        var call = Assert.Single(caller.Calls, c => c.Method == InterconnectMethods.ActivateSharedDesktop);
        Assert.Equal("7A6B12A2", call.Parameters?["deviceId"]?.GetValue<string>());
    }

    [Fact]
    public async Task GetRecentApps_SendsNativeCasedDeviceId()
    {
        var caller = new CapturingCaller();
        var client = new InterconnectClient(caller);

        await client.GetRecentAppsAsync("7A6B12A2");

        var call = Assert.Single(caller.Calls, c => c.Method == InterconnectMethods.GetRecentApps);
        Assert.Equal("7A6B12A2", call.Parameters?["deviceId"]?.GetValue<string>());
    }

    [Fact]
    public async Task OpenRecentApp_SendsNativeCasedDeviceId()
    {
        var caller = new CapturingCaller();
        var client = new InterconnectClient(caller);

        await client.OpenRecentAppAsync("7A6B12A2", "com.miui.gallery");

        var call = Assert.Single(caller.Calls, c => c.Method == InterconnectMethods.OpenRecentApp);
        Assert.Equal("7A6B12A2", call.Parameters?["deviceId"]?.GetValue<string>());
    }

    private sealed class CapturingCaller : IInterconnectCaller
    {
        public List<(string Method, JsonObject? Parameters)> Calls { get; } = [];

        public Task<JsonNode?> CallAsync(
            string method,
            JsonObject? parameters,
            int? timeoutMs,
            CancellationToken cancellationToken)
        {
            Calls.Add((method, parameters));
            return Task.FromResult<JsonNode?>(new JsonObject { ["accepted"] = true });
        }
    }
}
