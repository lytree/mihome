using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 最近应用 / 环境自检 / 网络状态 / 隐私协议的形状用例。
/// 载荷全部取自 2026-11-04 对 HC 2.0.3.566（宿主 1.0.0.100）的实测回包。
/// </summary>
public sealed class InterconnectDiagnosticsTests
{
    [Fact]
    public async Task GetRecentApps_SendsDeviceId_AndParsesApps()
    {
        var caller = new FakeCaller
        {
            Responder = (method, _) => method == InterconnectMethods.GetRecentApps
                ? new JsonObject
                {
                    ["apps"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["id"] = "com.miui.gallery",
                            ["name"] = "相册",
                            ["packageName"] = "com.miui.gallery",
                            ["iconUrl"] = "UklGRjQfAABXRUJQ",
                        },
                        new JsonObject
                        {
                            ["id"] = "com.android.mms",
                            ["name"] = "短信",
                        },
                    },
                }
                : null,
        };
        var client = new InterconnectClient(caller);

        var apps = await client.GetRecentAppsAsync("D367017C");

        var call = Assert.Single(caller.Calls, c => c.Method == InterconnectMethods.GetRecentApps);
        // 原生按字符串精确查设备表，大小写必须与 listDevices 返回的一致（详见 DeviceIdCaseTests）。
        Assert.Equal("D367017C", call.Parameters?["deviceId"]?.GetValue<string>());
        Assert.Equal(2, apps.Count);
        Assert.Equal("相册", apps[0].DisplayName);
        Assert.Equal("UklGRjQfAABXRUJQ", apps[0].IconBase64);
        // 缺 icon / packageName 时不能抛，也不能把 id 当名字丢掉
        Assert.Null(apps[1].IconBase64);
        Assert.Equal("短信", apps[1].DisplayName);
    }

    [Fact]
    public async Task GetRecentApps_WithoutDevice_SendsEmptyObject()
    {
        var caller = new FakeCaller
        {
            Responder = (_, _) => new JsonObject { ["apps"] = new JsonArray() },
        };
        var client = new InterconnectClient(caller);

        var apps = await client.GetRecentAppsAsync();

        var call = Assert.Single(caller.Calls);
        Assert.Empty(call.Parameters?.Select(kv => kv.Key) ?? []);
        Assert.Empty(apps);
    }

    [Fact]
    public async Task CheckAppIsValid_ReadsValidFlag()
    {
        var caller = new FakeCaller
        {
            Responder = (method, _) => method == InterconnectMethods.CheckAppIsValid
                ? new JsonObject { ["valid"] = false }
                : null,
        };
        var client = new InterconnectClient(caller);

        Assert.False(await client.CheckAppIsValidAsync("d367017c", "com.miui.gallery"));

        var call = Assert.Single(caller.Calls);
        Assert.Equal("com.miui.gallery", call.Parameters?["appId"]?.GetValue<string>());
        Assert.Equal("d367017c", call.Parameters?["deviceId"]?.GetValue<string>());
    }

    [Fact]
    public async Task CheckEnv_ParsesRealPayload()
    {
        var caller = new FakeCaller
        {
            Responder = (method, _) => method == InterconnectMethods.CheckEnv
                ? new JsonObject
                {
                    ["accountLoggedIn"] = false,
                    ["allReady"] = false,
                    ["bluetoothEnabled"] = true,
                    ["fixedItems"] = new JsonArray(),
                    ["interconnectEnabled"] = true,
                    ["wifiEnabled"] = true,
                }
                : null,
        };
        var client = new InterconnectClient(caller);

        var env = await client.CheckEnvAsync();

        Assert.False(env.AccountLoggedIn);
        Assert.True(env.WifiEnabled);
        Assert.True(env.BluetoothEnabled);
        Assert.True(env.InterconnectEnabled);
        Assert.False(env.AllReady);
        Assert.Empty(env.FixedItems);
    }

    [Fact]
    public async Task GetNetworkStatus_ParsesRealPayload()
    {
        var caller = new FakeCaller
        {
            Responder = (method, _) => method == InterconnectMethods.GetNetworkStatus
                ? new JsonObject
                {
                    ["connected"] = false,
                    ["hotspotActive"] = false,
                    ["lanAvailable"] = true,
                    ["networkType"] = "wifi",
                }
                : null,
        };
        var client = new InterconnectClient(caller);

        var network = await client.GetNetworkStatusAsync();

        Assert.False(network.Connected);
        Assert.True(network.LanAvailable);
        Assert.False(network.HotspotActive);
        Assert.Equal("wifi", network.NetworkType);
    }

    [Fact]
    public async Task AcceptPrivacyConsent_SendsHcPayloadAndReadsRejection()
    {
        var caller = new FakeCaller
        {
            Responder = (method, _) => method == InterconnectMethods.AcceptPrivacyConsent
                ? new JsonObject { ["accepted"] = false, ["reason"] = "policy-not-loaded" }
                : null,
        };
        var client = new InterconnectClient(caller);

        var result = await client.AcceptPrivacyConsentAsync();

        var call = Assert.Single(caller.Calls);
        Assert.Equal("settings", call.Parameters?["source"]?.GetValue<string>());
        Assert.Equal("user", call.Parameters?["reason"]?.GetValue<string>());
        Assert.True(call.Parameters?["requestedAt"] is JsonValue);
        Assert.False(result.Accepted);
        Assert.Equal("policy-not-loaded", result.Reason);
    }

    [Fact]
    public void WithdrawPrivacyConsent_DefaultsToAccepted()
    {
        // 原生只在明确拒绝时回 accepted:false，空回包按成功处理
        Assert.True(ConsentResult.FromJson(new JsonObject()).Accepted);
        Assert.False(ConsentResult.FromJson(new JsonObject { ["accepted"] = false }).Accepted);
    }

    [Fact]
    public void RecentAppsChange_ParsesEventPayload()
    {
        var change = RecentAppsChange.FromJson(new JsonObject
        {
            ["deviceId"] = "D367017C",
            ["apps"] = new JsonArray
            {
                new JsonObject { ["id"] = "com.android.browser", ["name"] = "小米浏览器" },
            },
        });

        Assert.Equal("D367017C", change.DeviceId);
        var app = Assert.Single(change.Apps);
        Assert.Equal("com.android.browser", app.Id);
        Assert.Equal("小米浏览器", app.DisplayName);
    }

    [Fact]
    public void AddDeviceQrStatus_ReadsDeviceFromNestedPayload()
    {
        // 成功事件的 device 可能在顶层 deviceId，也可能在 device.id（两种都实测出现过）
        var nested = AddDeviceQrStatus.FromJson(new JsonObject
        {
            ["sessionId"] = "qr-1",
            ["status"] = "success",
            ["device"] = new JsonObject { ["id"] = "D367017C", ["name"] = "lytree 的平板" },
        });
        Assert.True(nested.IsTerminal);
        Assert.True(nested.IsSuccess);
        Assert.Equal("D367017C", nested.DeviceId);
        Assert.Equal("lytree 的平板", nested.DeviceName);

        var flat = AddDeviceQrStatus.FromJson(new JsonObject
        {
            ["sessionId"] = "qr-1",
            ["status"] = "success",
            ["deviceId"] = "d367017c",
        });
        Assert.Equal("d367017c", flat.DeviceId);
        Assert.Null(flat.DeviceName);
    }

    [Fact]
    public void AddDeviceQrStatus_ReadsScannedAndFailure()
    {
        var scanned = AddDeviceQrStatus.FromJson(new JsonObject
        {
            ["sessionId"] = "qr-2",
            ["status"] = "scanned",
        });
        Assert.Equal("scanned", scanned.Status);
        Assert.False(scanned.IsTerminal);

        // 事件里带新二维码（过期自动换码）时要把 qr.value 读出来
        var refreshed = AddDeviceQrStatus.FromJson(new JsonObject
        {
            ["sessionId"] = "qr-2",
            ["status"] = "waiting",
            ["expiresAt"] = 1730000000000L,
            ["qr"] = new JsonObject { ["kind"] = "url", ["value"] = "miclaw://add?token=abc" },
        });
        Assert.Equal("miclaw://add?token=abc", refreshed.QrValue);
        Assert.Equal(1730000000000L, refreshed.ExpiresAt);

        var failed = AddDeviceQrStatus.FromJson(new JsonObject
        {
            ["sessionId"] = "qr-2",
            ["status"] = "failed",
            ["error"] = new JsonObject { ["code"] = "TIMEOUT", ["message"] = "手机未确认" },
        });
        Assert.True(failed.IsTerminal);
        Assert.False(failed.IsSuccess);
        Assert.Equal("TIMEOUT", failed.ErrorCode);
        Assert.Equal("手机未确认", failed.ErrorMessage);
    }

    [Fact]
    public void AddDeviceQrStatus_EmptyPayloadIsHarmless()
    {
        var empty = AddDeviceQrStatus.FromJson(null);
        Assert.Equal(string.Empty, empty.Status);
        Assert.False(empty.IsTerminal);
    }

    private sealed class FakeCaller : IInterconnectCaller
    {
        public List<(string Method, JsonObject? Parameters)> Calls { get; } = [];

        public Func<string, JsonObject?, JsonNode?>? Responder { get; set; }

        public Task<JsonNode?> CallAsync(
            string method,
            JsonObject? parameters,
            int? timeoutMs,
            CancellationToken cancellationToken)
        {
            Calls.Add((method, parameters));
            return Task.FromResult(Responder?.Invoke(method, parameters));
        }
    }
}
