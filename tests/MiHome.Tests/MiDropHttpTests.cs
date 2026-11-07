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
