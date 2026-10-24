using Xunit;
using System.Text.Json.Nodes;
using MiHome.Central;
using MiHome.Channels;

namespace MiHome.Tests;

public class MipsRpcTests
{
    [Fact]
    public void GetProperty_IsFlatPayload()
    {
        var json = MipsRpc.GetProperty("123456", 2, 1);

        Assert.Equal("""{"did":"123456","siid":2,"piid":1}""", json);
    }

    [Fact]
    public void SetProperty_WrapsRpcObject()
    {
        var root = JsonNode.Parse(MipsRpc.SetProperty("123456", 2, 1, 60))!.AsObject();

        Assert.Equal("123456", root["did"]!.GetValue<string>());

        var rpc = root["rpc"]!.AsObject();
        Assert.Equal("set_properties", rpc["method"]!.GetValue<string>());
        Assert.True(rpc["id"]!.GetValue<long>() > 0);

        var parameter = rpc["params"]!.AsArray()[0]!.AsObject();
        Assert.Equal("123456", parameter["did"]!.GetValue<string>());
        Assert.Equal(2, parameter["siid"]!.GetValue<int>());
        Assert.Equal(1, parameter["piid"]!.GetValue<int>());
        Assert.Equal(60, parameter["value"]!.GetValue<int>());
    }

    [Fact]
    public void SetProperty_KeepsBooleanAndStringValues()
    {
        var on = JsonNode.Parse(MipsRpc.SetProperty("1", 2, 1, true))!.AsObject();
        Assert.True(on["rpc"]!["params"]!.AsArray()[0]!["value"]!.GetValue<bool>());

        var name = JsonNode.Parse(MipsRpc.SetProperty("1", 2, 3, "暖白"))!.AsObject();
        Assert.Equal("暖白", name["rpc"]!["params"]!.AsArray()[0]!["value"]!.GetValue<string>());
    }

    [Fact]
    public void RunAction_BuildsInArray()
    {
        var root = JsonNode.Parse(MipsRpc.RunAction("1", 2, 5, new object?[] { 3, "x" }))!.AsObject();

        var rpc = root["rpc"]!.AsObject();
        Assert.Equal("action", rpc["method"]!.GetValue<string>());

        var parameters = rpc["params"]!.AsObject();
        Assert.Equal(5, parameters["aiid"]!.GetValue<int>());

        var arguments = parameters["in"]!.AsArray();
        Assert.Equal(2, arguments.Count);
        Assert.Equal(3, arguments[0]!.GetValue<int>());
        Assert.Equal("x", arguments[1]!.GetValue<string>());
    }

    [Fact]
    public void RunAction_WithoutArguments_SendsEmptyArray()
    {
        var root = JsonNode.Parse(MipsRpc.RunAction("1", 2, 5))!.AsObject();

        Assert.Empty(root["rpc"]!["params"]!["in"]!.AsArray());
    }

    [Theory]
    [InlineData("""{"code":0,"result":{"value":true}}""", 0)]
    [InlineData("""{"result":[{"did":"1","code":0}]}""", 0)]
    [InlineData("""{"result":{"code":1,"message":"accepted"}}""", 1)]
    [InlineData("""{"error":{"code":-10006,"message":"timeout"}}""", -10006)]
    public void ParseReply_CoversAllShapes(string payload, int expectedCode)
    {
        var reply = MipsReply.Parse(payload);

        Assert.Equal(expectedCode, reply.Code);
    }

    [Fact]
    public void ParseReply_ExposesErrorMessage()
    {
        var reply = MipsReply.Parse("""{"error":{"code":-10006,"message":"timeout"}}""");

        Assert.False(reply.IsSuccess);
        Assert.Equal("timeout", reply.Message);
    }

    [Fact]
    public void ParseReply_RejectsInvalidJson()
    {
        var reply = MipsReply.Parse("<html>");

        Assert.False(reply.IsSuccess);
        Assert.Contains("JSON", reply.Message);
    }

    [Fact]
    public void TryReadValue_SupportsThreeShapes()
    {
        Assert.True(MipsReply.TryReadValue("""{"value":42}""", out var flat));
        Assert.Equal(42L, flat);

        Assert.True(MipsReply.TryReadValue("""{"result":{"value":"on"}}""", out var nested));
        Assert.Equal("on", nested);

        Assert.True(MipsReply.TryReadValue("""{"result":[{"value":true}]}""", out var array));
        Assert.Equal(true, array);

        Assert.False(MipsReply.TryReadValue("""{"code":0}""", out _));
    }

    [Fact]
    public void TryReadDeviceList_ParsesFields()
    {
        const string payload = """
        {"devList":{"1001":{"name":"客厅灯","model":"yeelink.light.lamp4","urn":"urn:miot-spec-v2:device:light","online":true,"specV2Access":true,"pushAvailable":true}}}
        """;

        Assert.True(MipsRpc.TryReadDeviceList(payload, out var devices));
        var device = Assert.Single(devices);

        Assert.Equal("1001", device.Did);
        Assert.Equal("客厅灯", device.Name);
        Assert.Equal("yeelink.light.lamp4", device.Model);
        Assert.True(device.Online);
        Assert.True(device.PushAvailable);
    }

    [Fact]
    public void TryReadDeviceList_ReturnsFalseWithoutDevList()
    {
        Assert.False(MipsRpc.TryReadDeviceList("""{"code":0}""", out var devices));
        Assert.Empty(devices);
    }
}

public class MipsTopicsTests
{
    [Fact]
    public void Builders_ProduceExactTopics()
    {
        Assert.Equal("master/proxy/get", MipsTopics.Publish(MipsTopics.ProxyGet));
        Assert.Equal("master/proxy/rpcReq", MipsTopics.Publish(MipsTopics.ProxyRpc));
        Assert.Equal("master/proxy/getDevList", MipsTopics.Publish(MipsTopics.ProxyDevList));
        Assert.Equal("42/reply", MipsTopics.Reply("42"));
        Assert.Equal("42/#", MipsTopics.SelfWildcard("42"));
        Assert.Equal("master/appMsg/notify/iot/1001/property/#", MipsTopics.PropertyFilter("1001"));
        Assert.Equal("master/appMsg/notify/iot/1001/event/#", MipsTopics.EventFilter("1001"));
        Assert.Equal("1001/appMsg/notify/#", MipsTopics.DeviceNotifyWildcard("1001"));
    }

    [Fact]
    public void IsReplyTopic_MatchesOnlyOwnReply()
    {
        Assert.True(MipsTopics.IsReplyTopic("42/reply", "42"));
        Assert.False(MipsTopics.IsReplyTopic("43/reply", "42"));
        Assert.False(MipsTopics.IsReplyTopic("master/proxy/get", "42"));
    }

    [Fact]
    public void TryParseNotification_ReadsPropertyChange()
    {
        var payload = """{"did":"1001","siid":2,"piid":1,"value":true,"timestamp":1709001070828}""";

        Assert.True(MipsTopics.TryParseNotification(
            "master/appMsg/notify/iot/1001/property/2.1",
            payload,
            out var notification));

        Assert.NotNull(notification);
        Assert.Equal("1001", notification!.Did);
        Assert.Equal(DeviceEventKind.PropertyChanged, notification.Kind);
        Assert.Equal(2, notification.Siid);
        Assert.Equal(1, notification.Piid);
        Assert.Equal(true, notification.Value);
        Assert.Equal(1709001070828, notification.Timestamp.ToUnixTimeMilliseconds());
    }

    [Fact]
    public void TryParseNotification_ReadsEvent()
    {
        var payload = """{"did":"1001","siid":3,"eiid":5,"arguments":[1,"ring"]}""";

        Assert.True(MipsTopics.TryParseNotification(
            "1001/appMsg/notify/iot/1001/event/3.5",
            payload,
            out var notification));

        Assert.NotNull(notification);
        Assert.Equal(DeviceEventKind.Event, notification!.Kind);
        Assert.Equal(5, notification.Piid);
        Assert.Equal(2, notification.Arguments!.Count);
        Assert.Equal("ring", notification.Arguments[1]);
    }

    [Fact]
    public void TryParseNotification_UsesTopicDidWhenPayloadOmitsIt()
    {
        Assert.True(MipsTopics.TryParseNotification(
            "master/appMsg/notify/iot/777/property/2.1",
            """{"siid":2,"piid":1,"value":30}""",
            out var notification));

        Assert.Equal("777", notification!.Did);
    }

    [Fact]
    public void TryParseNotification_IgnoresReplies()
    {
        Assert.False(MipsTopics.TryParseNotification("42/reply", """{"code":0,"result":{"value":1}}""", out _));
        Assert.False(MipsTopics.TryParseNotification("42/reply", string.Empty, out _));
        Assert.False(MipsTopics.TryParseNotification("42/reply", "<html>", out _));
    }

    [Fact]
    public void GetActionGroupList_IsEmptyObject()
    {
        Assert.Equal("{}", MipsRpc.GetActionGroupList());
        Assert.Equal("proxy/getMijiaActionGroupList", MipsTopics.ProxyActionGroupList);
        Assert.Equal("proxy/execMijiaActionGroup", MipsTopics.ProxyExecActionGroup);
    }

    [Fact]
    public void ExecActionGroup_SendsOnlyId()
    {
        Assert.Equal("""{"id":"1234567"}""", MipsRpc.ExecActionGroup("1234567"));
    }

    [Fact]
    public void ExecActionGroup_RejectsEmptyId()
    {
        Assert.Throws<ArgumentException>(() => MipsRpc.ExecActionGroup("  "));
    }

    [Fact]
    public void TryReadActionGroupList_ParsesResultArray()
    {
        Assert.True(MipsRpc.TryReadActionGroupList(
            """{"code":0,"result":["123","456"]}""",
            out var ids));

        Assert.Equal(new[] { "123", "456" }, ids);
    }

    [Fact]
    public void TryReadActionGroupList_ToleratesNumericIdsAndObjects()
    {
        Assert.True(MipsRpc.TryReadActionGroupList(
            """{"result":[1700000000123,{"id":"456"},{"ag_id":"789"},"456"]}""",
            out var ids));

        Assert.Equal(new[] { "1700000000123", "456", "789" }, ids);
    }

    [Fact]
    public void TryReadActionGroupList_ParsesBareArray()
    {
        Assert.True(MipsRpc.TryReadActionGroupList("""["a","b"]""", out var ids));
        Assert.Equal(new[] { "a", "b" }, ids);
    }

    [Fact]
    public void TryReadActionGroupList_RejectsJunk()
    {
        Assert.False(MipsRpc.TryReadActionGroupList("{}", out var empty));
        Assert.Empty(empty);
        Assert.False(MipsRpc.TryReadActionGroupList("不合法", out _));
    }

    [Fact]
    public void GetDeviceList_WithDids_MatchesGatewayShape()
    {
        // filter + info 是官方 get_dev_list_async 的增量查询形态
        Assert.Equal(
            """{"filter":{"did":["111","222"]},"info":["name","model","urn","online","specV2Access","pushAvailable"]}""",
            MipsRpc.GetDeviceList(new[] { "111", "222" }));
    }

    [Fact]
    public void GetDeviceList_WithoutDids_FallsBackToFullRequest()
    {
        Assert.Equal("{}", MipsRpc.GetDeviceList(Array.Empty<string>()));
    }

    [Fact]
    public void TryReadDeviceListChanges_ReadsDidArray()
    {
        // devListChange 的载荷是「变化的 did 列表」，不是完整设备表
        Assert.True(MipsRpc.TryReadDeviceListChanges("""{"devList":["111","222"]}""", out var dids));
        Assert.Equal(new[] { "111", "222" }, dids);
    }

    [Fact]
    public void TryReadDeviceListChanges_ReadsObjectEntries()
    {
        Assert.True(MipsRpc.TryReadDeviceListChanges(
            """{"devList":[{"did":"111"},{"did":"222"},{"did":"111"}]}""",
            out var dids));

        Assert.Equal(new[] { "111", "222" }, dids);
    }

    [Fact]
    public void TryReadDeviceListChanges_ReadsDeviceMapKeys()
    {
        Assert.True(MipsRpc.TryReadDeviceListChanges(
            """{"devList":{"111":{"online":true},"222":{"online":false}}}""",
            out var dids));

        Assert.Equal(new[] { "111", "222" }, dids);
    }

    [Fact]
    public void TryReadDeviceListChanges_RejectsJunk()
    {
        Assert.False(MipsRpc.TryReadDeviceListChanges("{}", out var empty));
        Assert.Empty(empty);
        Assert.False(MipsRpc.TryReadDeviceListChanges("不合法", out _));
    }
}
