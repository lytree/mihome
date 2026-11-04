using System.Collections.Concurrent;
using System.Threading.Channels;
using MiHome.Interconnect.Hosting;
using MiHome.Interconnect.Transport;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// MiService 登录通知管道：帧编码黄金向量、应答解码、内存管道端到端，以及账号统一门面的去重与合并。
/// </summary>
public class MiServicePipeTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    // ---- 帧编码：与原版 miservice-pipe.ts 的 GMi / KMi 逐字节一致 ----

    [Fact]
    public void LoginRequest_MatchesOriginalGoldenFrame()
    {
        var frame = MiServicePipeProtocol.EncodeLoginRequest();

        // 4 字节 0 头 + 字段 3（0x1A）长度 4 + { 1: 44, 2: 1 }
        Assert.Equal(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x1A, 0x04, 0x08, 0x2C, 0x10, 0x01 }, frame);
    }

    [Fact]
    public void LogoutRequest_MatchesOriginalGoldenFrame()
    {
        var frame = MiServicePipeProtocol.EncodeLogoutRequest();

        // 字段 11 的 tag = (11 << 3) | 2 = 0x5A
        Assert.Equal(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x5A, 0x04, 0x08, 0x2C, 0x10, 0x01 }, frame);
    }

    [Fact]
    public void RequestBody_UsesVarintForMultiByteAppId()
    {
        // appId 300 需要两个 varint 字节（0xAC 0x02）
        var frame = MiServicePipeProtocol.EncodeLoginRequest(300);

        Assert.Equal(
            new byte[] { 0x00, 0x00, 0x00, 0x00, 0x1A, 0x05, 0x08, 0xAC, 0x02, 0x10, 0x01 },
            frame);
    }

    [Fact]
    public void RequestBody_RejectsNegativeAppId()
        => Assert.Throws<ArgumentOutOfRangeException>(() => MiServicePipeProtocol.EncodeLoginRequest(-1));

    // ---- 应答解码 ----

    [Fact]
    public void Decode_LoginResponseUnwrapsNestedField()
    {
        // login_rsp：字段 4 -> { 1: { 1: 44, 2: 0 } }
        var frame = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x22, 0x06, 0x0A, 0x04, 0x08, 0x2C, 0x10, 0x00 };

        var response = MiServicePipeProtocol.Decode(frame);

        Assert.NotNull(response);
        Assert.Equal(MiServiceNotification.Login, response!.Value.Kind);
        Assert.Equal(44, response.Value.AppId);
        Assert.Equal(0, response.Value.Result);
        Assert.True(response.Value.Succeeded);
    }

    [Fact]
    public void Decode_LoginResponseKeepsFailureResult()
    {
        var frame = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x22, 0x06, 0x0A, 0x04, 0x08, 0x2C, 0x10, 0x05 };

        var response = MiServicePipeProtocol.Decode(frame);

        Assert.NotNull(response);
        Assert.Equal(5, response!.Value.Result);
        Assert.False(response.Value.Succeeded);
    }

    [Fact]
    public void Decode_LogoutResponseIsFlat()
    {
        // logout_rsp：字段 12 -> { 1: 44, 2: 0 }
        var frame = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x62, 0x04, 0x08, 0x2C, 0x10, 0x00 };

        var response = MiServicePipeProtocol.Decode(frame);

        Assert.NotNull(response);
        Assert.Equal(MiServiceNotification.Logout, response!.Value.Kind);
        Assert.Equal(44, response.Value.AppId);
        Assert.True(response.Value.Succeeded);
    }

    [Fact]
    public void Decode_IgnoresUnknownField()
    {
        // 字段 9 的应答不是登录/登出响应
        var frame = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x4A, 0x02, 0x08, 0x2C };

        Assert.Null(MiServicePipeProtocol.Decode(frame));
    }

    // ---- 帧长度（分包读取） ----

    [Fact]
    public void TryGetFrameLength_ReportsNeedMoreForTruncatedFrame()
    {
        var frame = MiServicePipeProtocol.EncodeLoginRequest();

        for (var take = 0; take < frame.Length; take++)
        {
            Assert.False(MiServicePipeProtocol.TryGetFrameLength(frame.AsSpan(0, take), out _, out var needMore));
            Assert.True(needMore);
        }

        Assert.True(MiServicePipeProtocol.TryGetFrameLength(frame, out var length, out _));
        Assert.Equal(frame.Length, length);
    }

    [Fact]
    public void TryGetFrameLength_RejectsVarintWireType()
    {
        var bogus = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x18, 0x01 };

        Assert.False(MiServicePipeProtocol.TryGetFrameLength(bogus, out _, out var needMore));
        Assert.False(needMore);
    }

    // ---- 端到端：内存管道 + 假 MiService ----

    [Fact]
    public async Task Client_SendsLoginFrameAndRaisesResponse()
    {
        await using var harness = await PipeHarness.StartAsync();
        var response = new TaskCompletionSource<MiServiceResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Client.ResponseReceived += r => response.TrySetResult(r);

        Assert.True(await harness.Client.NotifyLoginAsync());
        var sent = await harness.Server.WaitForFrameAsync(Timeout);

        Assert.Equal(MiServicePipeProtocol.EncodeLoginRequest(), sent);

        await harness.Server.SendAsync(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x22, 0x06, 0x0A, 0x04, 0x08, 0x2C, 0x10, 0x00 });

        var acknowledged = await response.Task.WaitAsync(Timeout);
        Assert.Equal(MiServiceNotification.Login, acknowledged.Kind);
        Assert.True(acknowledged.Succeeded);
    }

    [Fact]
    public async Task Client_ReportsNotConnectedBeforeStart()
    {
        await using var client = new MiServicePipeClient(
            new MiServicePipeOptions { ReconnectDelay = TimeSpan.FromMilliseconds(50) },
            InMemoryTransport.Create().Client);

        Assert.False(await client.NotifyLoginAsync());
    }

    [Fact]
    public async Task Bridge_FoldsBothSourcesIntoOneNotification()
    {
        await using var harness = await PipeHarness.StartAsync();
        await using var bridge = new MiServiceAccountBridge(harness.Client, ownsPipe: false);

        // 米家账号登录 -> 发 login_req
        await bridge.ReportAsync(MiAccountSource.Mijia, true);
        Assert.Equal(MiServicePipeProtocol.EncodeLoginRequest(), await harness.Server.WaitForFrameAsync(Timeout));
        Assert.True(bridge.IsSignedIn);

        // 重复上报同一状态 -> 不再发
        await bridge.ReportAsync(MiAccountSource.Mijia, true);
        await harness.Server.ExpectNoFrameAsync(TimeSpan.FromMilliseconds(250));

        // 第二路登录 -> 整体仍是已登录，不发
        await bridge.ReportAsync(MiAccountSource.Interconnect, true);
        await harness.Server.ExpectNoFrameAsync(TimeSpan.FromMilliseconds(250));

        // 退出米家但仍有一路登录 -> 不发
        await bridge.ReportAsync(MiAccountSource.Mijia, false);
        await harness.Server.ExpectNoFrameAsync(TimeSpan.FromMilliseconds(250));
        Assert.True(bridge.IsSignedIn);

        // 全部退出 -> logout_req
        await bridge.ReportAsync(MiAccountSource.Interconnect, false);
        Assert.Equal(MiServicePipeProtocol.EncodeLogoutRequest(), await harness.Server.WaitForFrameAsync(Timeout));
        Assert.False(bridge.IsSignedIn);
    }

    [Fact]
    public async Task Bridge_ResendsStateAfterReconnect()
    {
        await using var harness = await PipeHarness.StartAsync();
        await using var bridge = new MiServiceAccountBridge(harness.Client, ownsPipe: false);

        await bridge.ReportAsync(MiAccountSource.Mijia, true);
        await harness.Server.WaitForFrameAsync(Timeout);

        // 服务端主动断开：客户端重连后应补发当前状态
        await harness.Server.CloseAsync();
        var resent = await harness.Server.WaitForFrameAsync(Timeout);

        Assert.Equal(MiServicePipeProtocol.EncodeLoginRequest(), resent);
    }

    [Fact]
    public async Task Bridge_IgnoresEchoFromOwnNotification()
    {
        await using var harness = await PipeHarness.StartAsync();
        await using var bridge = new MiServiceAccountBridge(harness.Client, ownsPipe: false, echoWindow: TimeSpan.FromSeconds(1));

        MiServiceNotification? external = null;
        bridge.ExternalNotificationReceived += kind => external = kind;

        await bridge.ReportAsync(MiAccountSource.Mijia, true);
        await harness.Server.WaitForFrameAsync(Timeout);

        // 服务端把 login_req 的应答推回来：这属于自己请求的回包，不能当成外部广播
        await harness.Server.SendAsync(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x22, 0x06, 0x0A, 0x04, 0x08, 0x2C, 0x10, 0x00 });
        await Task.Delay(300);

        Assert.Null(external);
    }

    [Fact]
    public async Task Bridge_RaisesExternalBroadcast()
    {
        await using var harness = await PipeHarness.StartAsync();
        await using var bridge = new MiServiceAccountBridge(harness.Client, ownsPipe: false, echoWindow: TimeSpan.FromMilliseconds(50));

        MiServiceNotification? external = null;
        bridge.ExternalNotificationReceived += kind => external = kind;

        // 没有本进程请求，MiService 直接广播登录成功（账号中心里登录的典型路径）
        await harness.Server.SendAsync(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x22, 0x06, 0x0A, 0x04, 0x08, 0x2C, 0x10, 0x00 });

        var deadline = DateTime.UtcNow + Timeout;
        while (external is null && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.Equal(MiServiceNotification.Login, external);
    }

    [Fact]
    public async Task Bridge_AcceptExternalStateAlignsLocalAccountWithoutSending()
    {
        await using var harness = await PipeHarness.StartAsync();
        await using var bridge = new MiServiceAccountBridge(harness.Client, ownsPipe: false);

        await bridge.ReportAsync(MiAccountSource.Mijia, true);
        await harness.Server.WaitForFrameAsync(Timeout);

        // 外部登出广播：本地对齐为未登录，但不再把 logout_req 打回去
        bridge.AcceptExternalState(MiServiceNotification.Logout);
        Assert.False(bridge.IsSignedIn);
        await harness.Server.ExpectNoFrameAsync(TimeSpan.FromMilliseconds(300));

        // 随后的常规上报（如扫码状态同步为未登录）也不该再发帧
        await bridge.ReportAsync(MiAccountSource.Mijia, false);
        await harness.Server.ExpectNoFrameAsync(TimeSpan.FromMilliseconds(300));
    }

    /// <summary>内存管道 + 对端"假 MiService"的测试台。</summary>
    private sealed class PipeHarness : IAsyncDisposable
    {
        private PipeHarness(MiServicePipeClient client, FakeMiServiceServer server)
        {
            Client = client;
            Server = server;
        }

        public MiServicePipeClient Client { get; }

        public FakeMiServiceServer Server { get; }

        public static async Task<PipeHarness> StartAsync()
        {
            var transport = InMemoryTransport.Create();
            var accept = transport.AcceptAsync(CancellationToken.None);

            var client = new MiServicePipeClient(
                new MiServicePipeOptions { ReconnectDelay = TimeSpan.FromMilliseconds(50) },
                transport.Client);
            client.Start();

            var stream = await accept.WaitAsync(Timeout);
            var server = new FakeMiServiceServer(stream, transport);
            await WaitUntilAsync(() => client.IsConnected);
            return new PipeHarness(client, server);
        }

        public async ValueTask DisposeAsync()
        {
            await Server.DisposeAsync();
            await Client.DisposeAsync();
        }
    }

    /// <summary>对端：后台按帧收集请求，可按需回包 / 断开。</summary>
    private sealed class FakeMiServiceServer : IAsyncDisposable
    {
        private readonly InMemoryTransport _transport;
        private readonly ConcurrentQueue<byte[]> _frames = new();

        private CancellationTokenSource _cts = new();
        private Stream _stream;
        private Task _loop;

        public FakeMiServiceServer(Stream stream, InMemoryTransport transport)
        {
            _stream = stream;
            _transport = transport;
            _loop = Task.Run(() => ReadLoopAsync(_cts.Token));
        }

        public async Task<byte[]> WaitForFrameAsync(TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (_frames.TryDequeue(out var frame))
                {
                    return frame;
                }

                await Task.Delay(10);
            }

            throw new TimeoutException("假 MiService 没收到请求帧");
        }

        public async Task ExpectNoFrameAsync(TimeSpan window)
        {
            await Task.Delay(window);
            Assert.False(_frames.TryDequeue(out var unexpected), $"不该再发帧：{Convert.ToHexString(unexpected ?? [])}");
        }

        public Task SendAsync(byte[] frame, CancellationToken cancellationToken = default)
            => _stream.WriteAsync(frame, cancellationToken).AsTask();

        /// <summary>模拟服务端断开并接受客户端的下一次重连。</summary>
        public async Task CloseAsync()
        {
            await _cts.CancelAsync();
            _stream.Dispose();
            await Task.WhenAny(_loop, Task.Delay(200));

            _cts.Dispose();
            _cts = new CancellationTokenSource();
            _stream = await _transport.AcceptAsync(CancellationToken.None).WaitAsync(Timeout);
            _loop = Task.Run(() => ReadLoopAsync(_cts.Token));
        }

        private async Task ReadLoopAsync(CancellationToken cancellationToken)
        {
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    var frame = await ReadFrameAsync(cancellationToken);
                    if (frame is null)
                    {
                        return;
                    }

                    _frames.Enqueue(frame);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or IOException)
            {
            }
        }

        private async Task<byte[]?> ReadFrameAsync(CancellationToken cancellationToken)
        {
            var preamble = new byte[MiServicePipeProtocol.PreambleLength];
            if (!await ReadExactAsync(preamble, cancellationToken))
            {
                return null;
            }

            var frame = new List<byte>(32);
            frame.AddRange(preamble);

            var tag = await ReadVarintAsync(frame, cancellationToken);
            if (tag is null)
            {
                return null;
            }

            var size = await ReadVarintAsync(frame, cancellationToken);
            if (size is null || size.Value > 4096)
            {
                return null;
            }

            var body = new byte[(int)size.Value];
            if (body.Length > 0 && !await ReadExactAsync(body, cancellationToken))
            {
                return null;
            }

            frame.AddRange(body);
            return [.. frame];
        }

        private async Task<bool> ReadExactAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            var offset = 0;
            while (offset < buffer.Length)
            {
                var read = await _stream.ReadAsync(buffer[offset..], cancellationToken);
                if (read <= 0)
                {
                    return false;
                }

                offset += read;
            }

            return true;
        }

        private async Task<ulong?> ReadVarintAsync(List<byte> sink, CancellationToken cancellationToken)
        {
            var one = new byte[1];
            ulong value = 0;
            var shift = 0;

            while (shift < 64)
            {
                if (!await ReadExactAsync(one, cancellationToken))
                {
                    return null;
                }

                var current = one[0];
                sink.Add(current);
                value |= (ulong)(current & 0x7F) << shift;
                if ((current & 0x80) == 0)
                {
                    return value;
                }

                shift += 7;
            }

            return null;
        }

        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync();
            _stream.Dispose();
            await Task.WhenAny(_loop, Task.Delay(500));
            await _transport.DisposeAsync();
            _cts.Dispose();
        }
    }

    /// <summary>测试用内存连接器：每次 Connect 生成一对双向流，服务端流排队等待 Accept。</summary>
    private sealed class InMemoryTransport : IAsyncDisposable
    {
        private readonly Channel<Stream> _pending = Channel.CreateUnbounded<Stream>();
        private readonly ConcurrentBag<Stream> _streams = new();

        private InMemoryTransport() => Client = new InMemoryConnector(this);

        public IRpcConnector Client { get; }

        public static InMemoryTransport Create() => new();

        public async Task<Stream> AcceptAsync(CancellationToken cancellationToken)
            => await _pending.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);

        public ValueTask DisposeAsync()
        {
            _pending.Writer.TryComplete();
            while (_streams.TryTake(out var stream))
            {
                stream.Dispose();
            }

            return ValueTask.CompletedTask;
        }

        private Task<Stream> ConnectClientAsync(CancellationToken cancellationToken)
        {
            var pair = InMemoryDuplexStream.CreatePair();
            _streams.Add(pair.Server);
            _streams.Add(pair.Client);
            if (!_pending.Writer.TryWrite(pair.Server))
            {
                throw new InvalidOperationException("内存传输已关闭");
            }

            return Task.FromResult<Stream>(pair.Client);
        }

        /// <summary>给 <see cref="MiServicePipeClient"/> 用的连接器；Dispose 不关闭服务端通道。</summary>
        private sealed class InMemoryConnector(InMemoryTransport owner) : IRpcConnector
        {
            public Task<Stream> ConnectAsync(CancellationToken cancellationToken)
                => owner.ConnectClientAsync(cancellationToken);

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException("等待条件超时");
    }
}
