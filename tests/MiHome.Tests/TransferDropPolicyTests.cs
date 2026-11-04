using MiHome.Interconnect.Client;
using Xunit;

namespace MiHome.Tests;

public sealed class TransferDropPolicyTests
{
    private static TransferDropContext ReadyContext => new()
    {
        IsConnected = true,
        IsSending = false,
        HasTargetDevice = true,
        TargetExists = true,
        TargetOnline = true,
        SupportsFileTransfer = true,
        TargetName = "平板",
    };

    [Fact]
    public void Disconnected_IsRejectedBeforeEverythingElse()
    {
        var plan = TransferDropPolicy.Evaluate(
            ["C:\\temp\\a.txt"],
            ReadyContext with { IsConnected = false });

        Assert.Equal(TransferDropBlock.Disconnected, plan.Block);
        Assert.Empty(plan.Paths);
        Assert.Contains("未连接", plan.Message);
    }

    [Fact]
    public void Sending_IsRejected()
    {
        var plan = TransferDropPolicy.Evaluate(
            ["C:\\temp\\a.txt"],
            ReadyContext with { IsSending = true });

        Assert.Equal(TransferDropBlock.Sending, plan.Block);
        Assert.Empty(plan.Paths);
    }

    [Fact]
    public void EmptyList_IsRejected()
    {
        var plan = TransferDropPolicy.Evaluate([], ReadyContext);

        Assert.Equal(TransferDropBlock.Empty, plan.Block);
        Assert.Empty(plan.Paths);
    }

    [Fact]
    public void NoTargetDevice_IsRejected()
    {
        var plan = TransferDropPolicy.Evaluate(
            ["C:\\temp\\a.txt"],
            ReadyContext with { HasTargetDevice = false, TargetExists = false });

        Assert.Equal(TransferDropBlock.NoTargetDevice, plan.Block);
    }

    [Fact]
    public void TargetUnavailable_IsRejected()
    {
        var plan = TransferDropPolicy.Evaluate(
            ["C:\\temp\\a.txt"],
            ReadyContext with { TargetExists = false });

        Assert.Equal(TransferDropBlock.TargetUnavailable, plan.Block);
    }

    [Fact]
    public void TargetOffline_IsRejected()
    {
        var plan = TransferDropPolicy.Evaluate(
            ["C:\\temp\\a.txt"],
            ReadyContext with { TargetOnline = false });

        Assert.Equal(TransferDropBlock.TargetOffline, plan.Block);
        Assert.Contains("离线", plan.Message);
    }

    [Fact]
    public void CapabilityUnsupported_IsRejected()
    {
        var plan = TransferDropPolicy.Evaluate(
            ["C:\\temp\\a.txt"],
            ReadyContext with { SupportsFileTransfer = false });

        Assert.Equal(TransferDropBlock.CapabilityUnsupported, plan.Block);
        Assert.Contains("平板", plan.Message);
        Assert.Contains("不支持小米互传", plan.Message);
    }

    [Fact]
    public void Folder_RejectsWholeBatch()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "mihome-drop-folder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            var plan = TransferDropPolicy.Evaluate([directory], ReadyContext);

            Assert.Equal(TransferDropBlock.InvalidPaths, plan.Block);
            Assert.Empty(plan.Paths);
            Assert.Contains(directory, plan.InvalidPaths);
            Assert.Contains("文件夹不支持", plan.Message);
            Assert.Contains("整体拒绝", plan.Message);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void MixedInvalidItems_RejectWholeBatchInsteadOfSkipping()
    {
        using var valid = new TempFile("ok.txt");
        var missing = Path.Combine(Path.GetTempPath(), "mihome-drop-missing-" + Guid.NewGuid().ToString("N") + ".txt");

        var plan = TransferDropPolicy.Evaluate([valid.FullPath, missing], ReadyContext);

        Assert.Equal(TransferDropBlock.InvalidPaths, plan.Block);
        Assert.Empty(plan.Paths);
        Assert.Single(plan.InvalidPaths);
        Assert.Contains(missing, plan.InvalidPaths);
        Assert.Contains("文件不存在或不可读", plan.Message);
        Assert.Contains("整体拒绝", plan.Message);
    }

    [Fact]
    public void MultipleFiles_PreserveDropOrder()
    {
        using var third = new TempFile("03.txt");
        using var first = new TempFile("01.txt");
        using var second = new TempFile("02.txt");

        var plan = TransferDropPolicy.Evaluate(
            [third.FullPath, first.FullPath, second.FullPath],
            ReadyContext);

        Assert.True(plan.Accepted);
        Assert.Equal(new[] { third.FullPath, first.FullPath, second.FullPath }, plan.Paths);
    }

    [Fact]
    public void RelativePath_IsRejected()
    {
        var plan = TransferDropPolicy.Evaluate(["a.txt"], ReadyContext);

        Assert.Equal(TransferDropBlock.InvalidPaths, plan.Block);
        Assert.Contains("路径无效", plan.Message);
    }

    private sealed class TempFile : IDisposable
    {
        private readonly string _directory;

        public TempFile(string name)
        {
            _directory = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "mihome-drop-tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            FullPath = System.IO.Path.Combine(_directory, name);
            File.WriteAllText(FullPath, "x");
        }

        public string FullPath { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_directory, true);
            }
            catch
            {
                // 临时目录清理失败不影响断言。
            }
        }
    }
}
