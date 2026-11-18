using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using MiHome.Interconnect.PcBusiness;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 电脑管家「界面业务」账号接口：<c>mi_pc_business_thrift</c> 上的 <c>get_login_info</c>。
/// <para>
/// 回包形状取自反编译的 <c>XiaomiPCManager2.Services.AccountService.ParseLoginInfo</c>：
/// <c>{code, data:{is_login, user_name, user_icon|icon, user_id}}</c>，且 <c>is_login</c>
/// 兼容 bool / 0|1 / "true"|"1"。传输层是 Apache Thrift TBinaryProtocol + 命名管道。
/// </para>
/// </summary>
public sealed class PcBusinessAccountTests
{
    private const string LoggedInPayload = """
        {"code":0,"data":{"is_login":true,"user_name":"lytree","user_icon":"https://cdn.example/avatar.png","user_id":"2218394416"}}
        """;

    [Fact]
    public void Parse_ReadsLoggedInProfile()
    {
        var info = PcAccountParser.Parse(LoggedInPayload);

        Assert.NotNull(info);
        Assert.True(info!.IsLoggedIn);
        Assert.Equal("lytree", info.NickName);
        Assert.Equal("https://cdn.example/avatar.png", info.AvatarUrl);
        Assert.Equal("2218394416", info.UserId);
    }

    [Theory]
    [InlineData("""{"data":{"is_login":1,"user_name":"a","user_id":"1"}}""")]
    [InlineData("""{"data":{"is_login":"true","user_name":"a","user_id":"1"}}""")]
    [InlineData("""{"data":{"is_login":"1","user_name":"a","user_id":"1"}}""")]
    public void Parse_AcceptsNumericOrStringLoginState(string payload)
    {
        var info = PcAccountParser.Parse(payload);

        Assert.NotNull(info);
        Assert.True(info!.IsLoggedIn);
    }

    [Fact]
    public void Parse_UsesIconWhenUserIconMissing()
    {
        var info = PcAccountParser.Parse(
            """{"code":0,"data":{"is_login":true,"user_name":"a","icon":"https://cdn.example/i.png","user_id":"1"}}""");

        Assert.Equal("https://cdn.example/i.png", info!.AvatarUrl);
    }

    [Fact]
    public void Parse_ClearsProfileWhenLoggedOut()
    {
        var info = PcAccountParser.Parse(
            """{"code":0,"data":{"is_login":false,"user_name":"stale","user_id":"1"}}""");

        Assert.NotNull(info);
        Assert.False(info!.IsLoggedIn);
        // 与原版一致：未登录时不保留上一次的昵称 / 头像 / uid
        Assert.Null(info.NickName);
        Assert.Null(info.AvatarUrl);
        Assert.Null(info.UserId);
    }

    [Fact]
    public void Parse_RejectsBusinessErrorCode()
    {
        Assert.Null(PcAccountParser.Parse("""{"code":10001,"message":"not ready"}"""));
    }

    [Fact]
    public void Parse_RejectsPayloadWithoutLoginState()
    {
        Assert.Null(PcAccountParser.Parse("""{"code":0,"data":{"user_name":"a"}}"""));
        Assert.Null(PcAccountParser.Parse("not json"));
        Assert.Null(PcAccountParser.Parse(null));
    }

    [Fact]
    public async Task GetLoginInfo_TalksThriftOverNamedPipe()
    {
        var pipeName = "mihome-test-" + Guid.NewGuid().ToString("N");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var host = Task.Run(() => ServeOnceAsync(pipeName, LoggedInPayload, cts.Token), cts.Token);

        await using var client = new PcBusinessAccountClient(
            pipeName,
            connectTimeout: TimeSpan.FromSeconds(3),
            callTimeout: TimeSpan.FromSeconds(5));

        var info = await client.GetLoginInfoAsync(cts.Token);
        await host;

        Assert.NotNull(info);
        Assert.True(info!.IsLoggedIn);
        Assert.Equal("lytree", info.NickName);
        Assert.Equal("2218394416", info.UserId);
    }

    [Fact]
    public async Task GetLoginInfo_ReturnsNullWhenHostNotRunning()
    {
        await using var client = new PcBusinessAccountClient(
            "mihome-test-absent-" + Guid.NewGuid().ToString("N"),
            connectTimeout: TimeSpan.FromMilliseconds(200));

        Assert.Null(await client.GetLoginInfoAsync());
        Assert.False(await client.IsHostAvailableAsync());
    }

    [Fact]
    public async Task RequestLogin_InvokesRequestLoginAndReadsProfile()
    {
        var pipeName = "mihome-test-" + Guid.NewGuid().ToString("N");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        string? requestText = null;
        var host = Task.Run(
            async () => requestText = await ServeOnceCaptureAsync(pipeName, LoggedInPayload, cts.Token),
            cts.Token);

        await using var client = new PcBusinessAccountClient(
            pipeName,
            connectTimeout: TimeSpan.FromSeconds(3),
            callTimeout: TimeSpan.FromSeconds(5));

        var info = await client.RequestLoginAsync(cts.Token);
        await host;

        // 方法名直接编进 Thrift 消息（TMessage），断言请求里确实是 request_login
        Assert.NotNull(requestText);
        Assert.Contains("request_login", requestText);
        Assert.NotNull(info);
        Assert.True(info!.IsLoggedIn);
        Assert.Equal("2218394416", info.UserId);
    }

    /// <summary>迷你服务端：收一条请求并把请求原文回给测试，用于断言方法名。</summary>
    private static async Task<string> ServeOnceCaptureAsync(
        string pipeName,
        string responseJson,
        CancellationToken cancellationToken)
    {
        await using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);

        await server.WaitForConnectionAsync(cancellationToken);

        var scratch = new byte[4096];
        var read = await server.ReadAsync(scratch, cancellationToken);
        var requestText = Encoding.UTF8.GetString(scratch, 0, read);

        await server.WriteAsync(BuildReply(responseJson), cancellationToken);
        await server.FlushAsync(cancellationToken);

        await Task.Delay(200, cancellationToken);
        return requestText;
    }

    /// <summary>迷你服务端：收一条请求，回一条 TBinary reply（0 号字段是 JSON 字符串）。</summary>
    private static async Task ServeOnceAsync(string pipeName, string responseJson, CancellationToken cancellationToken)
    {
        await using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);

        await server.WaitForConnectionAsync(cancellationToken);

        // 请求只有一百多字节，读一次就够；读掉是为了不留下残余字节
        var scratch = new byte[4096];
        if (await server.ReadAsync(scratch, cancellationToken) == 0)
        {
            return;
        }

        await server.WriteAsync(BuildReply(responseJson), cancellationToken);
        await server.FlushAsync(cancellationToken);

        // 等客户端把回包读完再释放管道
        await Task.Delay(200, cancellationToken);
    }

    private static byte[] BuildReply(string json)
    {
        using var stream = new MemoryStream();

        void WriteI32(int value)
        {
            var buffer = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(buffer, value);
            stream.Write(buffer);
        }

        void WriteI16(short value)
        {
            var buffer = new byte[2];
            BinaryPrimitives.WriteInt16BigEndian(buffer, value);
            stream.Write(buffer);
        }

        void WriteString(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            WriteI32(bytes.Length);
            stream.Write(bytes);
        }

        // TMessage: version | REPLY(2)，方法名，seqId
        WriteI32(unchecked((int)0x80010002));
        WriteString("InvokeJson");
        WriteI32(1);

        // _result struct: field 0 (string)
        stream.WriteByte(11);
        WriteI16(0);
        WriteString(json);
        stream.WriteByte(0);

        return stream.ToArray();
    }
}
