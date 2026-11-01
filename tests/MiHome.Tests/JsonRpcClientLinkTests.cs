using System.IO;
using System.Text.Json.Nodes;
using MiHome.Interconnect;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;
using MiHome.Interconnect.Transport;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// JSON-RPC 客户端连接状态机：握手失败必须回滚连接（否则后续 ConnectAsync 会误判已连接），
/// 以及断开时对流的释放。
/// </summary>
public class JsonRpcClientLinkTests
{
    [Fact]
    public async Task ConnectAsync_HandshakeTimeoutRollsBackConnectionState()
    {
        var connector = new CountingConnector();
        await using var client = new JsonRpcClientLink(
            new JsonRpcClientOptions { AutoReconnect = false, HandshakeTimeoutMs = 150 },
            connector);

        await Assert.ThrowsAsync<InterconnectException>(() => client.ConnectAsync());

        Assert.False(client.IsConnected);
        Assert.False(client.IsHandshaked);
        Assert.Equal(1, connector.CallCount);

        // 第二次必须真的再连一次，而不是因为 IsConnected 短路直接返回
        await Assert.ThrowsAsync<InterconnectException>(() => client.ConnectAsync());
        Assert.Equal(2, connector.CallCount);
    }

    [Fact]
    public async Task CallAsync_BeforeHandshakeThrowsNativeHostNotReady()
    {
        var connector = new CountingConnector();
        await using var client = new JsonRpcClientLink(
            new JsonRpcClientOptions { AutoReconnect = false },
            connector);

        var error = await Assert.ThrowsAsync<InterconnectException>(
            () => client.CallAsync(InterconnectMethods.Ping));

        Assert.Equal(InterconnectErrors.NativeHostNotReady, error.Code);
        Assert.Equal(0, connector.CallCount);
    }

    /// <summary>接受连接但从不回包（模拟宿主卡死/握手超时），并记录连接次数。</summary>
    private sealed class CountingConnector : IRpcConnector
    {
        private readonly List<Stream> _serverSides = [];

        public int CallCount { get; private set; }

        public Task<Stream> ConnectAsync(CancellationToken cancellationToken)
        {
            CallCount++;
            var pair = InMemoryDuplexStream.CreatePair();
            _serverSides.Add(pair.Server);
            return Task.FromResult<Stream>(pair.Client);
        }

        public ValueTask DisposeAsync()
        {
            foreach (var stream in _serverSides)
            {
                stream.Dispose();
            }

            return ValueTask.CompletedTask;
        }
    }
}
