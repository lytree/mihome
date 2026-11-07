using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using MiHome.Interconnect.MiDrop;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// MiDrop 数据面（HTTPS / TCP）契约测试：服务端注册任务 → 客户端拉取 fileinfo / file →
/// fileverify / taskcomplete，以及 clipdata / thumbnail / 取消任务 / 目录发送 / 文件名净化。
/// </summary>
public class MiDropHttpTests
{
    [Fact]
    public async Task ServerAndClient_RoundTripFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "mi-drop-http-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var sourcePath = Path.Combine(root, "hello.txt");
        var content = "hello midrop https data plane";
        await File.WriteAllTextAsync(sourcePath, content);

        try
        {
            await using var server = new MiDropHttpServer(port: 0);
            server.RegisterTask("user1", "task1", new[] { new MiDropHttpFileSource("f1", sourcePath, "hello.txt") });
            await server.StartAsync();

            using var client = new MiDropHttpClient("127.0.0.1", server.BoundPort);
            var files = await client.GetFileInfoAsync("user1", "task1", "device1");

            Assert.Single(files);
            Assert.Equal("f1", files[0].Id);
            Assert.Equal("hello.txt", files[0].Name);
            Assert.Equal(content.Length, files[0].Size);
            Assert.Equal(32, files[0].Md5.Length);

            var destinationPath = Path.Combine(root, "downloaded.txt");
            var download = await client.DownloadFileAsync("user1", "task1", files[0], destinationPath);
            Assert.True(download.Verified);
            Assert.Equal(content, await File.ReadAllTextAsync(destinationPath));

            var verify = await client.VerifyAsync("user1", "task1", files[0].Id, files[0].Md5);
            Assert.True(verify.Verified);
            Assert.Equal(0, verify.Code);

            await client.CompleteAsync("user1", "task1");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ServerAndClient_DownloadAllSanitizesNamesAndCompletes()
    {
        var root = CreateTempRoot();
        var source = Path.Combine(root, "payload.bin");
        await File.WriteAllTextAsync(source, "download-all");
        var completed = 0;

        try
        {
            await using var server = new MiDropHttpServer(port: 0);
            server.RegisterTask("u", "t", new[] { new MiDropHttpFileSource("1", source, "a:b?.txt") });
            server.TaskCompleted += _ => Interlocked.Increment(ref completed);
            await server.StartAsync();

            using var client = new MiDropHttpClient("127.0.0.1", server.BoundPort);
            var destination = Path.Combine(root, "inbox");
            var results = await client.DownloadAllAsync("u", "t", "dev", destination);

            Assert.Single(results);
            Assert.Equal(Path.Combine(destination, "a_b_.txt"), results[0].Path);
            Assert.Equal("download-all", await File.ReadAllTextAsync(results[0].Path));
            Assert.Equal(1, completed);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ServerAndClient_ClipDataAndThumbnailRoundTrip()
    {
        var root = CreateTempRoot();
        var thumbPath = Path.Combine(root, "thumb.bin");
        var thumbBytes = new byte[] { 1, 2, 3, 4 };
        await File.WriteAllBytesAsync(thumbPath, thumbBytes);

        try
        {
            await using var server = new MiDropHttpServer(port: 0);
            server.SetClipData("u", new MiDropClipData([0x68, 0x69], "text/plain"));
            server.RegisterThumbnail("u", "t1", thumbPath, "image/png");
            await server.StartAsync();

            using var client = new MiDropHttpClient("127.0.0.1", server.BoundPort);
            var clip = await client.GetClipDataAsync("u");
            Assert.Equal(new byte[] { 0x68, 0x69 }, clip.Bytes);
            Assert.Equal("text/plain", clip.Subtype);

            var thumbnail = await client.GetThumbnailAsync("u", "t1");
            Assert.Equal(thumbBytes, thumbnail);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Server_CancelTaskBlocksDownload()
    {
        var root = CreateTempRoot();
        var source = Path.Combine(root, "a.txt");
        await File.WriteAllTextAsync(source, "cancel");

        try
        {
            await using var server = new MiDropHttpServer(port: 0);
            server.RegisterTask("u", "t", new[] { new MiDropHttpFileSource("1", source, "a.txt") });
            await server.StartAsync();
            Assert.True(server.CancelTask("u", "t"));

            using var client = new MiDropHttpClient("127.0.0.1", server.BoundPort);
            await Assert.ThrowsAsync<OperationCanceledException>(() => client.GetFileInfoAsync("u", "t", "dev"));

            await Assert.ThrowsAsync<HttpRequestException>(() => client.DownloadFileAsync(
                "u", "t", new MiDropHttpFileInfo("1", "a.txt", 6, new string('0', 32)),
                Path.Combine(root, "blocked.txt")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Server_RegisterDirectoryExposesRelativeNames()
    {
        var root = CreateTempRoot();
        var nested = Path.Combine(root, "sub");
        Directory.CreateDirectory(nested);
        await File.WriteAllTextAsync(Path.Combine(root, "a.txt"), "a");
        await File.WriteAllTextAsync(Path.Combine(nested, "b.txt"), "b");

        try
        {
            await using var server = new MiDropHttpServer(port: 0);
            server.RegisterTask("u", "t", root);
            await server.StartAsync();

            using var client = new MiDropHttpClient("127.0.0.1", server.BoundPort);
            var files = await client.GetFileInfoAsync("u", "t", "dev");

            Assert.Equal(2, files.Count);
            Assert.Equal(["a.txt", "sub/b.txt"], files.Select(file => file.Name).ToArray());
            Assert.Equal(["1", "2"], files.Select(file => file.Id).ToArray());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// 真实对端在收完最后一个字节后，会在同一连接上接着发 <c>fileverify</c> / <c>taskcomplete</c>，
    /// 且 <c>id</c> 是数字、摘要可能是 Base64。这两点之前都会让连接被无响应地断开。
    /// </summary>
    [Fact]
    public async Task Server_AcceptsNumericIdAndBase64DigestInVerify()
    {
        var root = CreateTempRoot();
        var source = Path.Combine(root, "payload.bin");
        var content = "verify-with-base64-digest";
        await File.WriteAllTextAsync(source, content);
        var base64 = Convert.ToBase64String(MD5.HashData(Encoding.UTF8.GetBytes(content)));

        try
        {
            var traces = new List<string>();
            await using var server = new MiDropHttpServer(port: 0);
            server.RegisterTask("u", "t", new[] { new MiDropHttpFileSource("1", source) });
            server.Traced += message =>
            {
                lock (traces)
                {
                    traces.Add(message);
                }
            };
            await server.StartAsync();

            using var ssl = await ConnectAsync(server.BoundPort);
            var body = $$"""{"id":1,"md5":"{{base64}}"}""";
            var request =
                "POST /api/1.0/fileverify?user=u&task=t HTTP/1.1\r\n" +
                "Host: 127.0.0.1\r\n" +
                "Content-Type: application/json\r\n" +
                $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n" +
                body;

            var response = await SendRequestAsync(ssl, request);
            Assert.Contains("\"status\":0", response);
            lock (traces)
            {
                Assert.Contains(traces, line => line.Contains("fileverify", StringComparison.Ordinal));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Server_ServesTwoRequestsOnOneConnection()
    {
        var root = CreateTempRoot();
        var source = Path.Combine(root, "keep.txt");
        await File.WriteAllTextAsync(source, "keep-alive");

        try
        {
            await using var server = new MiDropHttpServer(port: 0);
            server.RegisterTask("u", "t", new[] { new MiDropHttpFileSource("1", source, "keep.txt") });
            await server.StartAsync();

            using var ssl = await ConnectAsync(server.BoundPort);
            const string request = "GET /api/1.0/fileinfo?user=u&task=t HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n";

            Assert.Contains("\"status\":0", await SendRequestAsync(ssl, request));
            Assert.Contains("\"status\":0", await SendRequestAsync(ssl, request));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// 发送端进度与校验事件：对端拉取时按 1 MB 步长上报累计字节，fileverify 回写校验结果。
    /// 这两个事件驱动界面进度条与「已完成 / 失败」状态，字段与 HC 的 transferProgress 一致。
    /// </summary>
    [Fact]
    public async Task Server_ReportsSendProgressAndVerifyResult()
    {
        var root = CreateTempRoot();
        var source = Path.Combine(root, "big.bin");
        var bytes = new byte[3 * 1024 * 1024 + 4096];
        Random.Shared.NextBytes(bytes);
        await File.WriteAllBytesAsync(source, bytes);
        var progress = new List<MiDropFileProgressEventArgs>();
        var verified = new List<MiDropFileVerifiedEventArgs>();

        try
        {
            await using var server = new MiDropHttpServer(port: 0);
            server.RegisterTask("u", "t", new[] { new MiDropHttpFileSource("1", source, "big.bin") });
            server.FileProgressed += args =>
            {
                lock (progress)
                {
                    progress.Add(args);
                }
            };
            server.FileVerified += args =>
            {
                lock (verified)
                {
                    verified.Add(args);
                }
            };
            await server.StartAsync();

            using var client = new MiDropHttpClient("127.0.0.1", server.BoundPort);
            var files = await client.GetFileInfoAsync("u", "t", "dev");
            var download = await client.DownloadFileAsync("u", "t", files[0], Path.Combine(root, "copy.bin"));
            Assert.True(download.Verified);
            var verify = await client.VerifyAsync("u", "t", files[0].Id, files[0].Md5);

            lock (progress)
            {
                Assert.NotEmpty(progress);
                Assert.All(progress, item =>
                {
                    Assert.Equal("u", item.User);
                    Assert.Equal("t", item.TaskId);
                    Assert.Equal(bytes.Length, item.TotalSize);
                    Assert.Equal("running", item.Status);
                });
                Assert.Equal(bytes.Length, progress[^1].CurrentSize);
            }

            lock (verified)
            {
                Assert.True(Assert.Single(verified).Verified);
            }

            Assert.True(verify.Verified);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<SslStream> ConnectAsync(int port)
    {
        var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, port);
        var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false, static (_, _, _, _) => true);
        await ssl.AuthenticateAsClientAsync("127.0.0.1");
        return ssl;
    }

    /// <summary>发一条原始请求并读回一整条响应（按 Content-Length 截断）。</summary>
    private static async Task<string> SendRequestAsync(SslStream stream, string request)
    {
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
        await stream.FlushAsync();

        var header = new StringBuilder();
        var single = new byte[1];
        while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            var read = await stream.ReadAsync(single.AsMemory(0, 1));
            if (read == 0)
            {
                throw new IOException("连接在响应头结束前被关闭。");
            }

            header.Append((char)single[0]);
        }

        var headerText = header.ToString();
        var contentLength = 0;
        foreach (var line in headerText.Split("\r\n"))
        {
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                contentLength = int.Parse(line["Content-Length:".Length..].Trim());
            }
        }

        var body = new byte[contentLength];
        var offset = 0;
        while (offset < contentLength)
        {
            var read = await stream.ReadAsync(body.AsMemory(offset));
            if (read == 0)
            {
                throw new IOException("连接在响应体结束前被关闭。");
            }

            offset += read;
        }

        return headerText + Encoding.UTF8.GetString(body);
    }

    [Theory]
    [InlineData("a:b?.txt", "a_b_.txt")]
    [InlineData("CON", "_CON")]
    [InlineData("...", "file")]
    [InlineData("report. .txt", "report. .txt")]
    public void SanitizeFileName_HandlesWindowsRules(string input, string expected)
        => Assert.Equal(expected, MiDropHttpClient.SanitizeFileName(input));

    [Fact]
    public void SanitizeRelativePath_DropsTraversalSegments()
        => Assert.Equal(Path.Combine("sub", "b.txt"), MiDropHttpClient.SanitizeRelativePath("../sub/./b.txt"));

    private static string CreateTempRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "mi-drop-http-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
