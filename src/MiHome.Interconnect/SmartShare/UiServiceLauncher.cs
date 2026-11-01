using MiHome.Interconnect.SmartShare.Thrift;

namespace MiHome.Interconnect.SmartShare;

/// <summary>
/// 宿主拉起：<c>mi_pc_ui_service_thrift</c> 上的 <c>UiService.LaunchHosts()</c>。
/// <para>
/// 逆向依据（A 级）：这是「打开互联」的唯一入口，由 <c>XiaomiService.exe</c> 拉起
/// <c>MiSmartShareHost.exe</c> / <c>XiaomiHost.exe</c> / <c>XiaomiPcHost.exe</c>；
/// 帧上限 64 KB、超时 3 s。
/// </para>
/// <para>
/// 实测依据（2026-11-01 P-1/P-3 探针）：调用被服务端接受、连接未被重置、**无回包**，
/// 即实际按 <c>oneway</c> 处理 —— 因此本实现**不等待回包**，成功判据是「管道连上且帧写出成功」，
/// 宿主是否真的拉起要靠随后的管道探测确认。
/// </para>
/// </summary>
public static class UiServiceLauncher
{
    /// <summary>调用 <c>LaunchHosts()</c>；返回值表示「请求已发出」，不代表宿主已就绪。</summary>
    public static async Task<bool> LaunchHostsAsync(
        string pipeName = SmartShareProtocol.UiServicePipeName,
        int timeoutMs = SmartShareProtocol.Timeouts.UiService,
        CancellationToken cancellationToken = default)
    {
        var transport = new NamedPipeThriftTransport(pipeName, timeoutMs);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(timeoutMs);

            await transport.ConnectAsync(timeout.Token).ConfigureAwait(false);

            var payload = TBinaryCodec.EncodeOneway(ThriftContract.LaunchHosts, 1, null);
            await transport.WriteAsync(payload, timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ThriftException)
        {
            return false;
        }
        finally
        {
            await transport.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 拉起宿主并等待目标管道出现（500 ms 轮询）。用于「宿主未运行时」的自愈流程（探针 P-3）。
    /// </summary>
    public static async Task<bool> EnsureHostAsync(
        string hostPipeName = SmartShareProtocol.HostPipeName,
        int waitMs = SmartShareProtocol.Timeouts.Connect,
        CancellationToken cancellationToken = default)
    {
        if (await PipeExistsAsync(hostPipeName).ConfigureAwait(false))
        {
            return true;
        }

        await LaunchHostsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        var deadline = Environment.TickCount64 + waitMs;
        while (Environment.TickCount64 < deadline)
        {
            if (await PipeExistsAsync(hostPipeName).ConfigureAwait(false))
            {
                return true;
            }

            try
            {
                await Task.Delay(SmartShareProtocol.Timeouts.ProbeInterval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>枚举 <c>\\.\pipe\</c> 判断目标管道是否存在（SRV 与宿主的命名管道都在这个命名空间）。</summary>
    public static Task<bool> PipeExistsAsync(string pipeName)
    {
        var name = NamedPipeThriftTransport.NormalizePipeName(pipeName);
        try
        {
            return Task.FromResult(
                Directory.GetFiles(@"\\.\pipe\").Any(path => path.EndsWith(name, StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(false);
        }
    }
}
