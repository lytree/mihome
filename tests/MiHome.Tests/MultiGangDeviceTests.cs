using System.Text.Json;
using MiHome.Channels;
using MiHome.Cloud.Models;
using MiHome.Devices;
using MiHome.Spec;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 多键面板虚拟子设备的通道映射：did 后缀 <c>.sN</c> → siid N，读写一律发父 did。
/// </summary>
/// <remarks>
/// 回归的是「三路虚拟设备全在控制第一路」与「每次点击白等 6 秒」两个真实问题：
/// 云端对子 did 的请求要拖到约 6 秒才返回 -704083036，父 did + 该路 siid 只要几十毫秒。
/// </remarks>
public class MultiGangDeviceTests
{
    private const string Parent = "1234567890";

    /// <summary>三键开关：三路 on 分别在 siid 2 / 3 / 4。</summary>
    private const string ThreeGangSpec = """
    {
      "type": "urn:miot-spec-v2:device:switch:0000A006:linp-e3sbw3:1",
      "description": "三键开关",
      "services": [
        {
          "iid": 2,
          "type": "urn:miot-spec-v2:service:switch:00007805:linp-e3sbw3:1",
          "description": "左键",
          "properties": [
            {
              "iid": 1,
              "type": "urn:miot-spec-v2:property:on-2:00000006:linp-e3sbw3:1",
              "description": "开关",
              "format": "bool",
              "access": ["read", "write", "notify"]
            },
            {
              "iid": 2,
              "type": "urn:miot-spec-v2:property:mode-2:00000001:linp-e3sbw3:1",
              "format": "uint8",
              "access": ["read", "write", "notify"]
            }
          ]
        },
        {
          "iid": 3,
          "type": "urn:miot-spec-v2:service:switch:00007805:linp-e3sbw3:1",
          "description": "中键",
          "properties": [
            {
              "iid": 1,
              "type": "urn:miot-spec-v2:property:on-3:00000006:linp-e3sbw3:1",
              "description": "开关",
              "format": "bool",
              "access": ["read", "write", "notify"]
            },
            {
              "iid": 2,
              "type": "urn:miot-spec-v2:property:mode-3:00000001:linp-e3sbw3:1",
              "format": "uint8",
              "access": ["read", "write", "notify"]
            }
          ]
        },
        {
          "iid": 4,
          "type": "urn:miot-spec-v2:service:switch:00007805:linp-e3sbw3:1",
          "description": "右键",
          "properties": [
            {
              "iid": 1,
              "type": "urn:miot-spec-v2:property:on-4:00000006:linp-e3sbw3:1",
              "description": "开关",
              "format": "bool",
              "access": ["read", "write", "notify"]
            }
          ]
        }
      ]
    }
    """;

    /// <summary>单键插座：只有一条 on。</summary>
    private const string SingleGangSpec = """
    {
      "type": "urn:miot-spec-v2:device:outlet:0000A002:chuangmi-plug:1",
      "description": "插座",
      "services": [
        {
          "iid": 2,
          "type": "urn:miot-spec-v2:service:switch:00007805:chuangmi-plug:1",
          "description": "开关",
          "properties": [
            {
              "iid": 1,
              "type": "urn:miot-spec-v2:property:on:00000006:chuangmi-plug:1",
              "format": "bool",
              "access": ["read", "write", "notify"]
            }
          ]
        }
      ]
    }
    """;

    private static MiotSpec Spec(string json) => MiotSpec.Parse(json);

    [Theory]
    [InlineData(Parent + ".s2", 2)]
    [InlineData(Parent + ".s3", 3)]
    [InlineData(Parent + ".s4", 4)]
    [InlineData(Parent + ".s12", 12)]
    public void ChannelOf_ReadsSuffix(string did, int expected)
        => Assert.Equal(expected, MultiGangDevice.ChannelOf(did));

    [Theory]
    [InlineData(Parent)]
    [InlineData("blt.3.1fv3aoemc4c01")]
    [InlineData(".s2")]
    [InlineData("")]
    [InlineData(null)]
    public void ChannelOf_IgnoresNonChildDids(string? did)
    {
        Assert.Null(MultiGangDevice.ChannelOf(did));
        Assert.False(MultiGangDevice.IsVirtual(did));
    }

    [Fact]
    public void ParentOf_StripsSuffix()
    {
        Assert.Equal(Parent, MultiGangDevice.ParentOf(Parent + ".s3"));
        Assert.Equal(Parent, MultiGangDevice.TargetOf(Parent + ".s3"));
        Assert.Null(MultiGangDevice.ParentOf(Parent));
        Assert.Equal(Parent, MultiGangDevice.TargetOf(Parent));
    }

    [Theory]
    [InlineData(Parent + ".s2", 2)]
    [InlineData(Parent + ".s3", 3)]
    [InlineData(Parent + ".s4", 4)]
    public void FindPowerProperty_PicksTheMatchingChannel(string did, int expectedSiid)
    {
        var spec = Spec(ThreeGangSpec);

        var property = MultiGangDevice.FindPowerProperty(spec, MultiGangDevice.ChannelOf(did));

        Assert.NotNull(property);
        Assert.Equal(expectedSiid, property!.Service.Iid);
        Assert.Equal(1, property.Iid);
    }

    [Fact]
    public void FindPowerProperty_ParentKeepsFirstChannel()
    {
        var property = MultiGangDevice.FindPowerProperty(Spec(ThreeGangSpec), channel: null);

        Assert.NotNull(property);
        Assert.Equal(2, property!.Service.Iid);
    }

    [Fact]
    public void FindPowerProperty_SingleGangIsUnaffected()
    {
        var spec = Spec(SingleGangSpec);

        Assert.Equal(2, MultiGangDevice.FindPowerProperty(spec, 2)!.Service.Iid);
        Assert.Equal(2, MultiGangDevice.FindPowerProperty(spec, 3)!.Service.Iid);
        Assert.Equal(2, MultiGangDevice.FindPowerProperty(spec, null)!.Service.Iid);
    }

    [Fact]
    public void FindPowerProperty_FallsBackToOrderWhenSuffixSkipsSiid()
    {
        const string Sparse = """
        {
          "type": "urn:miot-spec-v2:device:switch:0000A006:test:1",
          "description": "稀疏通道",
          "services": [
            {
              "iid": 5,
              "type": "urn:miot-spec-v2:service:switch:00007805:test:1",
              "properties": [
                {
                  "iid": 1,
                  "type": "urn:miot-spec-v2:property:on-5:00000006:test:1",
                  "format": "bool",
                  "access": ["read", "write"]
                }
              ]
            },
            {
              "iid": 6,
              "type": "urn:miot-spec-v2:service:switch:00007805:test:1",
              "properties": [
                {
                  "iid": 1,
                  "type": "urn:miot-spec-v2:property:on-6:00000006:test:1",
                  "format": "bool",
                  "access": ["read", "write"]
                }
              ]
            }
          ]
        }
        """;

        var spec = Spec(Sparse);

        // s2 对不上 siid 时按顺序兜底：s2 → 第 1 路
        Assert.Equal(5, MultiGangDevice.FindPowerProperty(spec, 2)!.Service.Iid);
        Assert.Equal(6, MultiGangDevice.FindPowerProperty(spec, 3)!.Service.Iid);
        Assert.Equal(6, MultiGangDevice.FindPowerProperty(spec, 6)!.Service.Iid);
    }

    [Fact]
    public void FindPowerProperty_ReturnsNullWhenNoBooleanProperty()
    {
        const string SensorOnly = """
        {
          "type": "urn:miot-spec-v2:device:sensor:0000A00A:test:1",
          "description": "温度计",
          "services": [
            {
              "iid": 2,
              "type": "urn:miot-spec-v2:service:temperature:00007801:test:1",
              "properties": [
                {
                  "iid": 1,
                  "type": "urn:miot-spec-v2:property:temperature:00000001:test:1",
                  "format": "float",
                  "access": ["read"]
                }
              ]
            }
          ]
        }
        """;

        Assert.Null(MultiGangDevice.FindPowerProperty(Spec(SensorOnly), 2));
    }

    [Fact]
    public async Task Router_SendsChildRequestToParentDid()
    {
        var channel = new RecordingChannel();
        var router = new MiChannelRouter().Add(channel);

        var results = await router.GetPropertiesAsync(new[] { new PropertyRequest(Parent + ".s3", 3, 1) });

        var batch = Assert.Single(channel.Reads);
        var request = Assert.Single(batch);
        Assert.Equal(Parent, request.Did);
        Assert.Equal(3, request.Siid);

        Assert.Single(results);
        Assert.Equal(3, results[0].Siid);
        Assert.True((bool)results[0].Value!);

        // 通道只登记了父 did：用子 did 选通道会失败，说明路由已按父设备选路
        Assert.False(channel.CanHandle(Parent + ".s3"));
        Assert.Equal(ChannelKind.CentralMqtt, router.LastChannel(Parent + ".s3"));
    }

    [Fact]
    public async Task Router_MergesThreeChannelsIntoOneRequest()
    {
        var channel = new RecordingChannel();
        var router = new MiChannelRouter().Add(channel);

        var results = await router.GetPropertiesAsync(new[]
        {
            new PropertyRequest(Parent + ".s2", 2, 1),
            new PropertyRequest(Parent + ".s3", 3, 1),
            new PropertyRequest(Parent + ".s4", 4, 1),
        });

        var batch = Assert.Single(channel.Reads);
        Assert.Equal(3, batch.Count);
        Assert.All(batch, request => Assert.Equal(Parent, request.Did));
        Assert.Equal(new[] { 2, 3, 4 }, results.Select(result => result.Siid));
    }

    [Fact]
    public async Task Router_SendsChildWriteToParentDidWithItsOwnSiid()
    {
        var channel = new RecordingChannel();
        var router = new MiChannelRouter().Add(channel);

        var results = await router.SetPropertiesAsync(new[] { new PropertyWrite(Parent + ".s4", 4, 1, false) });

        var write = Assert.Single(Assert.Single(channel.Writes));
        Assert.Equal(Parent, write.Did);
        Assert.Equal(4, write.Siid);
        Assert.Equal(false, write.Value);
        Assert.Single(results);
    }

    /// <summary>只认父 did 的假通道（模拟中枢网关：虚拟子设备没有自己的 did）。</summary>
    private sealed class RecordingChannel : IDeviceChannel
    {
        public ChannelKind Kind => ChannelKind.CentralMqtt;

        public string Name => "recording";

        public List<List<PropertyRequest>> Reads { get; } = new();

        public List<List<PropertyWrite>> Writes { get; } = new();

        public IObservable<DeviceEvent>? Events => null;

        public bool CanHandle(string did) => string.Equals(did, Parent, StringComparison.Ordinal);

        public Task<List<PropertyResult>> GetPropertiesAsync(
            IReadOnlyList<PropertyRequest> requests,
            CancellationToken cancellationToken = default)
        {
            Reads.Add(requests.ToList());
            return Task.FromResult(requests
                .Select(request => new PropertyResult
                {
                    Did = request.Did,
                    Siid = request.Siid,
                    Piid = request.Piid,
                    Code = 0,
                    ValueElement = JsonSerializer.SerializeToElement(request.Siid == 3),
                })
                .ToList());
        }

        public Task<List<ActionResult>> SetPropertiesAsync(
            IReadOnlyList<PropertyWrite> writes,
            CancellationToken cancellationToken = default)
        {
            Writes.Add(writes.ToList());
            return Task.FromResult(writes
                .Select(write => new ActionResult { Did = write.Did, Siid = write.Siid, Piid = write.Piid, Code = 0 })
                .ToList());
        }

        public Task<ActionResult> RunActionAsync(
            string did,
            int siid,
            int aiid,
            IReadOnlyList<object?>? arguments = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ActionResult { Did = did, Siid = siid, Aiid = aiid, Code = 0 });
    }
}
