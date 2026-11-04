using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.SmartShare;
using MiHome.Interconnect.SmartShare.Thrift;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// SmartShare 契约层测试：宽松成功判定（<c>ParseOkResult</c> 语义）、错误映射、
/// 事件订阅前缀表、回调 token 校验、方法级超时分级。
/// 依据 <c>docs/xiaomipcmanager/03-smartshare-rpc.md</c> §3.3/§3.4/§3.6/§3.9（A 级）。
/// </summary>
public class SmartShareContractTests
{
    [Theory]
    [InlineData("""{"ok":true}""")]
    [InlineData("""{"code":0}""")]
    [InlineData("""{}""")]
    [InlineData("""{"result":{"ok":true,"code":0}}""")]
    [InlineData("""{"result":{}}""")]
    public void IsSuccess_AcceptsAllLenientSuccessShapes(string responseJson)
    {
        var response = (JsonObject)JsonNode.Parse(responseJson)!;

        Assert.True(SmartShareEnvelope.IsSuccess(response));
    }

    [Theory]
    [InlineData("""{"ok":false}""")]
    [InlineData("""{"code":-1}""")]
    [InlineData("""{"code":"STR_FAILED"}""")]
    [InlineData("""{"error":{"code":-32601,"message":"Method not found"}}""")]
    [InlineData("""{"result":{"ok":false}}""")]
    [InlineData("""{"result":{"code":5}}""")]
    public void IsSuccess_RejectsFailureShapes(string responseJson)
    {
        var response = (JsonObject)JsonNode.Parse(responseJson)!;

        Assert.False(SmartShareEnvelope.IsSuccess(response));
    }

    [Fact]
    public void ExtractResult_PrefersResultSlot()
    {
        var response = (JsonObject)JsonNode.Parse("""{"result":{"devices":[]},"id":1}""")!;

        var result = SmartShareEnvelope.ExtractResult(response);

        Assert.Equal("[]", result!["devices"]!.ToJsonString());
    }

    [Fact]
    public void ExtractResult_FallsBackToWholeBodyWhenNoResultSlot()
    {
        var response = (JsonObject)JsonNode.Parse("""{"ok":true,"state":"completed"}""")!;

        var result = SmartShareEnvelope.ExtractResult(response);

        Assert.Equal("completed", result!["state"]!.ToString());
    }

    [Fact]
    public void ExtractErrorMessage_PrefersErrorNodeThenTopLevelMessage()
    {
        Assert.Equal(
            "dispatch failed",
            SmartShareEnvelope.ExtractErrorMessage(
                (JsonObject)JsonNode.Parse("""{"error":{"code":-1,"message":"dispatch failed"}}""")!));

        Assert.Equal(
            "cancelled",
            SmartShareEnvelope.ExtractErrorMessage(
                (JsonObject)JsonNode.Parse("""{"message":"cancelled"}""")!));
    }

    [Fact]
    public void ExtractedErrorCode_UsesNumericCodeAsString()
    {
        Assert.Equal(
            "-1",
            SmartShareEnvelope.ExtractErrorCode(
                (JsonObject)JsonNode.Parse("""{"error":{"code":-1,"message":"x"}}""")!));

        Assert.Equal(
            "CLIENT_COMMAND_FAILED",
            SmartShareEnvelope.ExtractErrorCode(
                (JsonObject)JsonNode.Parse("""{"ok":false}""")!));
    }

    [Fact]
    public void ExtractedErrorCode_SurfacesHostBusinessErrorInsideResult()
    {
        var response = (JsonObject)JsonNode.Parse(
            """
            {
              "id": 5,
              "jsonrpc": "2.0",
              "result": {
                "code": -1,
                "data": {
                  "errorCode": "AI_SEARCH_NOT_FOUND",
                  "launched": false,
                  "method": "smartshare.shareSearch.open",
                  "ok": false
                },
                "message": "AI_SEARCH_NOT_FOUND"
              }
            }
            """)!;

        Assert.Equal("AI_SEARCH_NOT_FOUND", SmartShareEnvelope.ExtractErrorCode(response));
        Assert.Equal("AI_SEARCH_NOT_FOUND", SmartShareEnvelope.ExtractErrorMessage(response));
    }

    [Fact]
    public void Subscriptions_MatchNativeWildcardTable()
    {
        // 原生一次性注册 31 条（SmartShareService.cs:3279）
        Assert.Equal(31, SmartShareEvents.Subscriptions.Count);
        Assert.Contains("smartshare.common.event.*", SmartShareEvents.Subscriptions);
        Assert.Contains("register_smart_share_service_error", SmartShareEvents.Subscriptions);
        Assert.Contains("smartshare.handoff.event.*", SmartShareEvents.Subscriptions);
        Assert.Equal(31, SmartShareEvents.Subscriptions.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void TimeoutOf_UsesTenSecondsExceptDisableRuntime()
    {
        Assert.Equal(10_000, SmartShareProtocol.TimeoutOf(SmartShareMethods.DesktopOpen));
        Assert.Equal(35_000, SmartShareProtocol.TimeoutOf(SmartShareMethods.DisableMiContRuntime));
    }

    [Fact]
    public void CallbackPipeNames_FollowNativeTemplates()
    {
        var nonce = SmartShareProtocol.CreateNonce();

        // GetHexString(16) 的参数是字符数 → 16 位十六进制，且输出为大写（03 文档写的「32 hex」为推测，见实现注释）
        Assert.Equal(16, nonce.Length);
        Assert.Matches("^[0-9A-F]{16}$", nonce);
        Assert.Equal($"xpm2_mi_smart_share_callback_thrift_pcm2_1234_{nonce}", SmartShareProtocol.GetCallbackPipeName(1234, nonce));
        Assert.Equal($"mi_pc_ui_business_callback_thrift_1234_{nonce}", SmartShareProtocol.GetBusinessCallbackPipeName(1234, nonce));
        Assert.Equal("XiaomiPCManager2-1234", SmartShareProtocol.GetClientId(1234));
    }

    [Fact]
    public void Envelope_BuildsJsonRpcRequestShape()
    {
        var request = SmartShareEnvelope.Request(SmartShareMethods.Ping, null, 7);

        Assert.Equal("2.0", request["jsonrpc"]!.ToString());
        Assert.Equal(SmartShareMethods.Ping, request["method"]!.ToString());
        Assert.Equal("7", request["id"]!.ToString());
        Assert.NotNull(request["params"]);
    }

    [Fact]
    public async Task CallbackServer_DropsEventWhenTokenMismatches()
    {
        await using var server = SmartShareCallbackServer.CreateBusinessServer("expected-token", processId: 1, nonce: "abc");

        SmartShareCallbackEvent? received = null;
        server.EventReceived += evt => received = evt;

        var dispatched = server.DispatchEvent("""{"callbackToken":"wrong","method":"iot.evt.bind","response":{}}""");
        Assert.False(dispatched);
        Assert.Null(received);
        Assert.Equal(1, server.DroppedByTokenMismatch);
        Assert.Equal(1, server.ReceivedCount);

        var routed = server.DispatchEvent("""{"callbackToken":"expected-token","method":"iot.evt.bind","response":{"id":5}}""");
        Assert.True(routed);
        Assert.NotNull(received);
        Assert.Equal("iot.evt.bind", received!.Method);
        Assert.Equal("5", received.Payload!["id"]!.ToString());
    }

    [Fact]
    public async Task CallbackServer_DispatchesSmartShareShapeWithoutToken()
    {
        await using var server = SmartShareCallbackServer.CreateEventServer(processId: 1, nonce: "abc");

        SmartShareCallbackEvent? received = null;
        server.EventReceived += evt => received = evt;

        var dispatched = server.DispatchEvent("""{"method":"smartshare.deviceCenter.event.devicesChanged","params":{"count":2}}""");

        Assert.True(dispatched);
        Assert.Equal(SmartShareEvents.DevicesChanged, received!.Method);
        Assert.Equal("2", received.Payload!["count"]!.ToString());
        Assert.Equal(0, server.DroppedByTokenMismatch);
    }

    [Fact]
    public async Task CallbackServer_IgnoresMalformedPayload()
    {
        await using var server = SmartShareCallbackServer.CreateEventServer(processId: 1, nonce: "abc");

        Assert.False(server.DispatchEvent("not-json"));
        Assert.False(server.DispatchEvent("""{"params":{}}"""));
    }

    [Fact]
    public async Task Backend_StopsAtOfflineWhenHostPipeIsMissing()
    {
        var factory = (ThriftTransportFactory)((_, _) => throw new InterconnectException(
            SmartShareErrors.HostNotFound, "no host"));

        await using var backend = new SmartShareBackend(new SmartShareBackendOptions
        {
            Client = new SmartShareClientOptions { TransportFactory = factory, CallTimeoutOverrideMs = 1_000 },
            EnableCallbacks = false,
            ConnectTimeoutMs = 1_000,
        });

        var state = await backend.StartAsync();

        Assert.Equal(SmartShareBackendState.Offline, state);
    }
}
