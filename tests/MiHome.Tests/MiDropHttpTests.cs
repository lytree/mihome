using MiHome.Interconnect.MiDrop;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// MiDrop 数据面（HTTPS / TCP）契约测试：服务端注册任务 → 客户端拉取 fileinfo / file →
/// fileverify / taskcomplete，全链路走内嵌自签名证书。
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
}
