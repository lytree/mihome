using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Rpc;

namespace MiHome.Interconnect.Xpm;

/// <summary><c>MiSmartShareHost.exe</c> 的位置（随小米电脑管家安装）。</summary>
public sealed record XpmHostLocation(string Path, string Source);

/// <summary>
/// 定位 <c>MiSmartShareHost.exe</c>：设置里的路径 → 安装目录里版本号最大的一个。
/// <para>
/// 它是小米电脑管家的 SmartShare 业务宿主，也是 <c>xpmcli.exe</c> 背后真正干活的进程；
/// 直接连它的命名管道就绕开了 CLI 子进程。
/// </para>
/// </summary>
public static class XpmHostLocator
{
    private const string InstallRoot = @"C:\Program Files\MI\XiaomiPCManager";
    private const string RelativePath = @"MiSmartShare\MiSmartShareHost.exe";

    public static XpmHostLocation? Locate(string? overridePath = null)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            return File.Exists(overridePath)
                ? new XpmHostLocation(overridePath, "设置")
                : null;
        }

        if (!Directory.Exists(InstallRoot))
        {
            return null;
        }

        var candidate = Directory.EnumerateDirectories(InstallRoot)
            .Select(dir => new { Dir = dir, Version = Version.TryParse(Path.GetFileName(dir), out var v) ? v : null })
            .Where(item => item.Version is not null)
            .OrderByDescending(item => item.Version)
            .Select(item => Path.Combine(item.Dir, RelativePath))
            .FirstOrDefault(File.Exists);

        return candidate is null ? null : new XpmHostLocation(candidate, "安装目录");
    }
}

/// <summary>XPM 宿主 RPC 的最小接口：只为让载荷映射与接收链路可以脱离真实管道的单元测试替换实现。</summary>
public interface IXpmSmartShareClient
{
    /// <summary>发一条 JSON-RPC 请求，返回 <c>result.data</c>；业务失败抛 <see cref="InterconnectException"/>。</summary>
    Task<JsonNode?> InvokeAsync(
        string method,
        JsonObject? parameters,
        int? timeoutMs,
        CancellationToken cancellationToken);
}

/// <summary>
/// 直接以 Thrift 客户端连接 <c>MiSmartShareHost.exe</c>：命名管道
/// <c>\\.\pipe\xpm2_mi_smart_share_host_thrift_v1</c>，Apache Thrift TBinaryProtocol（strict、无 framing），
/// 服务方法 <c>InvokeJson(method: string, request: string)</c>，返回一个 JSON-RPC 2.0 文本。
/// <para>
/// 不依赖 <c>xpmcli.exe</c>：宿主不存在时自己拉起（与 <c>xpmcli</c> 的行为一致，宿主空闲会自行退出）。
/// </para>
/// </summary>
public sealed class XpmSmartShareClient(string hostPath, Action<string>? log = null)
    : IXpmSmartShareClient, IAsyncDisposable
{
    /// <summary>宿主管道的固定名字（6.0.0.39 实测）。</summary>
    public const string PipeName = "xpm2_mi_smart_share_host_thrift_v1";

    private const string InvokeMethod = "InvokeJson";
    private const int DefaultTimeoutMs = 10_000;
    private const int HostStartTimeoutMs = 10_000;

    private readonly string _hostPath = hostPath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly XpmChildProcessPolicy _childProcesses = new(hostPath, log);
    private NamedPipeClientStream? _pipe;
    private int _sequence;
    private bool _disposed;

    public string HostPath => _hostPath;

    /// <summary>
    /// 是否允许宿主的投屏类子进程（<c>MiSmartShareHandoff</c> / <c>MiScreenShare</c>）存活。
    /// 默认 <c>false</c>：设备互联、小米互传只用宿主，妙享桌面打开期间才由会话层放行。
    /// </summary>
    public bool MediaChildProcessesAllowed
    {
        get => _childProcesses.MediaAllowed;
        set => _childProcesses.SetMediaAllowed(value);
    }

    /// <summary>发一条 JSON-RPC 请求，返回 <c>result.data</c>；业务失败抛 <see cref="InterconnectException"/>。</summary>
    public async Task<JsonNode?> InvokeAsync(
        string method,
        JsonObject? parameters,
        int? timeoutMs,
        CancellationToken cancellationToken)
    {
        var reply = await InvokeRawAsync(method, parameters, timeoutMs, cancellationToken).ConfigureAwait(false);
        return ParseReply(method, reply);
    }

    /// <summary>
    /// 发一条 JSON-RPC 请求并返回宿主的原始回包文本（不做业务码翻译）。
    /// 供真机排查 / 方法面探测使用；业务调用请走 <see cref="InvokeAsync"/>。
    /// </summary>
    public async Task<string> InvokeRawAsync(
        string method,
        JsonObject? parameters,
        int? timeoutMs,
        CancellationToken cancellationToken)
    {
        var request = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = $"{Environment.ProcessId}-{Interlocked.Increment(ref _sequence)}",
            ["method"] = method,
            ["params"] = parameters ?? new JsonObject(),
        };

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await InvokeCoreAsync(method, request.ToJsonString(), timeoutMs, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string> InvokeCoreAsync(
        string method,
        string requestJson,
        int? timeoutMs,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var pipe = await EnsurePipeAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var seq = Interlocked.Increment(ref _sequence);
                var payload = ThriftBinary.EncodeInvokeJson(InvokeMethod, method, requestJson, seq);

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(timeoutMs ?? DefaultTimeoutMs);

                await pipe.WriteAsync(payload, cts.Token).ConfigureAwait(false);
                await pipe.FlushAsync(cts.Token).ConfigureAwait(false);
                var reply = await ThriftBinary.ReadResultStringAsync(pipe, cts.Token).ConfigureAwait(false);
                log?.Invoke($"xpm {method} → {Summarize(reply)}");
                return reply;
            }
            catch (Exception ex) when (ex is IOException or EndOfStreamException && attempt == 0)
            {
                // 宿主退出 / 管道被对端关掉：丢连接重连一次（重连会按需重新拉起宿主）。
                log?.Invoke($"xpm 管道中断（{ex.Message}），重连后重试 {method}");
                await DropPipeAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                await DropPipeAsync().ConfigureAwait(false);
                throw new InterconnectException(
                    InterconnectErrors.NativeOperationFailed,
                    $"小米电脑管家宿主响应超时：{method}");
            }
        }

        throw new InterconnectException(
            InterconnectErrors.NativeOperationFailed,
            $"小米电脑管家宿主连接已断开：{method}");
    }

    /// <summary>确保有一条可用连接；宿主没在跑就拉起来。</summary>
    private async Task<NamedPipeClientStream> EnsurePipeAsync(CancellationToken cancellationToken)
    {
        var existing = _pipe;
        if (existing is { IsConnected: true })
        {
            return existing;
        }

        await DropPipeAsync().ConfigureAwait(false);

        if (await TryConnectAsync(TimeSpan.FromMilliseconds(400), cancellationToken).ConfigureAwait(false)
            is { } fast)
        {
            log?.Invoke("XPM：已连接 MiSmartShareHost 管道");
            _pipe = fast;
            _childProcesses.Start();
            return fast;
        }

        StartHost();

        if (await TryConnectAsync(TimeSpan.FromMilliseconds(HostStartTimeoutMs), cancellationToken)
            .ConfigureAwait(false) is { } started)
        {
            log?.Invoke("XPM：已拉起 MiSmartShareHost 并连上管道");
            _pipe = started;
            // 宿主启动时会派生投屏接力 / 音频子进程，连上就按「只留宿主」巡检。
            _childProcesses.Start();
            return started;
        }

        throw new InterconnectException(
            InterconnectErrors.NativeHostNotReady,
            "MiSmartShareHost 管道不可用（宿主未启动或拒绝连接）");
    }

    private static async Task<NamedPipeClientStream?> TryConnectAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeout);
            await pipe.ConnectAsync(cts.Token).ConfigureAwait(false);
            return pipe;
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or IOException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    private void StartHost()
    {
        try
        {
            var startInfo = new ProcessStartInfo(_hostPath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                // 不把我们的控制台句柄继承给宿主：它会一直持有管道写端，
                // 让调用方的 stdout 永远不会结束（命令行探针 / CI 里表现为挂住）。
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            // 宿主监视 owner 进程，owner 退出后自行退出：用户不需要启动小米电脑管家 UI，
            // 也不会在 MiHome 关闭后留下一个只能靠官方客户端回收的孤儿宿主。
            startInfo.ArgumentList.Add("--owner-pid");
            startInfo.ArgumentList.Add(Environment.ProcessId.ToString());

            var process = Process.Start(startInfo);
            if (process is null)
            {
                log?.Invoke("XPM：拉起 MiSmartShareHost 失败（进程未启动）");
                return;
            }

            // 只是排空缓冲，避免宿主写满管道后阻塞。
            _ = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            log?.Invoke($"XPM：拉起 MiSmartShareHost（{_hostPath}）pid={process.Id}");
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            log?.Invoke($"XPM：拉起 MiSmartShareHost 失败：{ex.Message}");
        }
    }

    private async Task DropPipeAsync()
    {
        var pipe = _pipe;
        _pipe = null;
        if (pipe is null)
        {
            return;
        }

        try
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// 把 JSON-RPC 回包翻译成业务数据，并把失败统一成 <see cref="InterconnectException"/>。
    /// </summary>
    private static JsonNode? ParseReply(string method, string reply)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(reply);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException)
        {
            throw new InterconnectException(
                InterconnectErrors.NativeOperationFailed,
                $"小米电脑管家返回无法解析：{reply}");
        }

        if (root?["error"] is JsonObject error)
        {
            var code = TryInt(error["code"]);
            var message = error["message"]?.GetValue<string>() ?? $"JSON-RPC 错误 {code}";
            throw code switch
            {
                -32601 => new InterconnectException(
                    InterconnectErrors.MethodNotFound, $"XPM 后端未实现 {method}"),
                -32600 or -32602 => new InterconnectException(InterconnectErrors.InvalidParams, message),
                _ => new InterconnectException(InterconnectErrors.NativeOperationFailed, message),
            };
        }

        var result = root?["result"];
        var data = result?["data"];
        var bizCode = TryInt(result?["code"]);

        if (bizCode != 0 || TryBool(data?["ok"]) == false)
        {
            var reason = data?["error"]?.GetValue<string>()
                ?? result?["message"]?.GetValue<string>()
                ?? $"code={bizCode}";
            throw reason switch
            {
                "AccountNotReady" => new InterconnectException(
                    InterconnectErrors.AccountRequired, "小米账号未登录（AccountNotReady）"),
                _ => new InterconnectException(InterconnectErrors.NativeOperationFailed, reason),
            };
        }

        return data;
    }

    private static int TryInt(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<int>(out var parsed) ? parsed : 0;

    private static bool? TryBool(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<bool>(out var parsed) ? parsed : null;

    private static string Summarize(string reply)
        => reply.Length <= 160 ? reply : string.Concat(reply.AsSpan(0, 160), "…");

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _childProcesses.StopAsync().ConfigureAwait(false);
        // 会话收尾：本端不再持有投屏，媒体类子进程一律按「不放行」清理，避免宿主留着投屏画面。
        _childProcesses.SetMediaAllowed(false);
        await DropPipeAsync().ConfigureAwait(false);
        _gate.Dispose();
    }
}

/// <summary>一条 Thrift 调用消息（方法名 / 序号 / 1 号字段字符串参数）。</summary>
internal readonly record struct ThriftCall(string Name, int SeqId, string? Text);

/// <summary>
/// 只为 <c>InvokeJson</c> 服务的极简 Apache Thrift TBinaryProtocol 编解码：
/// strict 写、无 framing，参数是 <c>(1: string method, 2: string request)</c>，返回值是 <c>_result</c> 的 0 号字段。
/// </summary>
internal static class ThriftBinary
{
    private const int Version1 = unchecked((int)0x80010000);
    private const int MessageCall = 1;
    private const int MessageException = 3;

    private const byte TypeStop = 0;
    private const byte TypeBool = 2;
    private const byte TypeByte = 3;
    private const byte TypeDouble = 4;
    private const byte TypeI16 = 6;
    private const byte TypeI32 = 8;
    private const byte TypeI64 = 10;
    private const byte TypeString = 11;
    private const byte TypeStruct = 12;
    private const byte TypeMap = 13;
    private const byte TypeSet = 14;
    private const byte TypeList = 15;

    public static byte[] EncodeInvokeJson(string method, string rpcMethod, string request, int seqId)
    {
        var body = new List<byte>(256 + request.Length);
        void WriteI32(int value)
        {
            var buffer = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(buffer, value);
            body.AddRange(buffer);
        }
        void WriteI16(short value)
        {
            var buffer = new byte[2];
            BinaryPrimitives.WriteInt16BigEndian(buffer, value);
            body.AddRange(buffer);
        }
        void WriteString(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            WriteI32(bytes.Length);
            body.AddRange(bytes);
        }

        WriteI32(Version1 | MessageCall);
        WriteString(method);
        WriteI32(seqId);

        body.Add(TypeString);
        WriteI16(1);
        WriteString(rpcMethod);

        body.Add(TypeString);
        WriteI16(2);
        WriteString(request);

        body.Add(TypeStop);
        return body.ToArray();
    }

    /// <summary>读回包，取 <c>_result</c> 里的字符串（0 号字段）；服务端异常转成互联层错误。</summary>
    public static async Task<string> ReadResultStringAsync(Stream stream, CancellationToken cancellationToken)
    {
        var head = await ReadI32Async(stream, cancellationToken).ConfigureAwait(false);
        string name;
        int messageType;
        if (head < 0)
        {
            messageType = head & 0xff;
            name = await ReadStringAsync(stream, cancellationToken).ConfigureAwait(false);
            await ReadI32Async(stream, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            name = await ReadRawStringAsync(stream, head, cancellationToken).ConfigureAwait(false);
            messageType = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
            await ReadI32Async(stream, cancellationToken).ConfigureAwait(false);
        }

        if (messageType == MessageException)
        {
            var exception = await ReadStructStringAsync(stream, cancellationToken).ConfigureAwait(false);
            throw new InterconnectException(
                InterconnectErrors.NativeOperationFailed,
                $"小米电脑管家宿主异常：{exception ?? "未知"}");
        }

        var result = await ReadStructStringAsync(stream, cancellationToken).ConfigureAwait(false);
        if (result is null)
        {
            throw new InterconnectException(
                InterconnectErrors.NativeOperationFailed,
                $"小米电脑管家 {name} 返回空结果");
        }

        return result;
    }

    /// <summary>
    /// 读一条调用消息（回调服务 <c>OnJsonEvent</c>），取 1 号字段的字符串参数；
    /// 对端关闭管道时返回 <c>null</c>。
    /// </summary>
    public static async Task<ThriftCall?> ReadCallStringAsync(Stream stream, CancellationToken cancellationToken)
    {
        int head;
        try
        {
            head = await ReadI32Async(stream, cancellationToken).ConfigureAwait(false);
        }
        catch (EndOfStreamException)
        {
            return null;
        }

        string name;
        if (head < 0)
        {
            name = await ReadStringAsync(stream, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            name = await ReadRawStringAsync(stream, head, cancellationToken).ConfigureAwait(false);
            await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
        }

        var seqId = await ReadI32Async(stream, cancellationToken).ConfigureAwait(false);

        string? text = null;
        while (true)
        {
            var type = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
            if (type == TypeStop)
            {
                break;
            }

            var fieldId = await ReadI16Async(stream, cancellationToken).ConfigureAwait(false);
            if (type == TypeString && fieldId == 1 && text is null)
            {
                text = await ReadStringAsync(stream, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await SkipAsync(stream, type, cancellationToken).ConfigureAwait(false);
            }
        }

        return new ThriftCall(name, seqId, text);
    }

    /// <summary>回一条空 <c>_result</c>（只有 STOP），void 方法用。</summary>
    public static byte[] EncodeEmptyReply(string method, int seqId)
    {
        var body = new List<byte>(64);
        void WriteI32(int value)
        {
            var buffer = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(buffer, value);
            body.AddRange(buffer);
        }

        WriteI32(Version1 | 2);
        var name = Encoding.UTF8.GetBytes(method);
        WriteI32(name.Length);
        body.AddRange(name);
        WriteI32(seqId);
        body.Add(TypeStop);
        return body.ToArray();
    }

    private static async Task<string?> ReadStructStringAsync(Stream stream, CancellationToken cancellationToken)
    {
        string? value = null;
        while (true)
        {
            var type = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
            if (type == TypeStop)
            {
                return value;
            }

            await ReadI16Async(stream, cancellationToken).ConfigureAwait(false);
            if (type == TypeString && value is null)
            {
                value = await ReadStringAsync(stream, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await SkipAsync(stream, type, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async Task SkipAsync(Stream stream, byte type, CancellationToken cancellationToken)
    {
        switch (type)
        {
            case TypeBool:
            case TypeByte:
                await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
                break;
            case TypeI16:
                await ReadI16Async(stream, cancellationToken).ConfigureAwait(false);
                break;
            case TypeI32:
                await ReadI32Async(stream, cancellationToken).ConfigureAwait(false);
                break;
            case TypeI64:
            case TypeDouble:
                await ReadExactAsync(stream, 8, cancellationToken).ConfigureAwait(false);
                break;
            case TypeString:
                await ReadStringAsync(stream, cancellationToken).ConfigureAwait(false);
                break;
            case TypeStruct:
                while (true)
                {
                    var fieldType = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
                    if (fieldType == TypeStop)
                    {
                        break;
                    }

                    await ReadI16Async(stream, cancellationToken).ConfigureAwait(false);
                    await SkipAsync(stream, fieldType, cancellationToken).ConfigureAwait(false);
                }
                break;
            case TypeMap:
            {
                var keyType = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
                var valueType = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
                var count = await ReadI32Async(stream, cancellationToken).ConfigureAwait(false);
                for (var i = 0; i < count; i++)
                {
                    await SkipAsync(stream, keyType, cancellationToken).ConfigureAwait(false);
                    await SkipAsync(stream, valueType, cancellationToken).ConfigureAwait(false);
                }
                break;
            }
            case TypeList:
            case TypeSet:
            {
                var elementType = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
                var count = await ReadI32Async(stream, cancellationToken).ConfigureAwait(false);
                for (var i = 0; i < count; i++)
                {
                    await SkipAsync(stream, elementType, cancellationToken).ConfigureAwait(false);
                }
                break;
            }
            default:
                throw new InterconnectException(
                    InterconnectErrors.NativeOperationFailed,
                    $"未知的 Thrift 字段类型 {type}");
        }
    }

    private static async Task<string> ReadStringAsync(Stream stream, CancellationToken cancellationToken)
    {
        var length = await ReadI32Async(stream, cancellationToken).ConfigureAwait(false);
        return await ReadRawStringAsync(stream, length, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> ReadRawStringAsync(
        Stream stream,
        int length,
        CancellationToken cancellationToken)
    {
        if (length < 0 || length > 8 * 1024 * 1024)
        {
            throw new InterconnectException(
                InterconnectErrors.NativeOperationFailed,
                $"Thrift 字符串长度非法：{length}");
        }

        var bytes = await ReadExactAsync(stream, length, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(bytes);
    }

    private static async Task<byte> ReadByteAsync(Stream stream, CancellationToken cancellationToken)
        => (await ReadExactAsync(stream, 1, cancellationToken).ConfigureAwait(false))[0];

    private static async Task<short> ReadI16Async(Stream stream, CancellationToken cancellationToken)
        => BinaryPrimitives.ReadInt16BigEndian(await ReadExactAsync(stream, 2, cancellationToken).ConfigureAwait(false));

    private static async Task<int> ReadI32Async(Stream stream, CancellationToken cancellationToken)
        => BinaryPrimitives.ReadInt32BigEndian(await ReadExactAsync(stream, 4, cancellationToken).ConfigureAwait(false));

    private static async Task<byte[]> ReadExactAsync(Stream stream, int count, CancellationToken cancellationToken)
    {
        var buffer = new byte[count];
        var read = 0;
        while (read < count)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read, count - read), cancellationToken)
                .ConfigureAwait(false);
            if (n == 0)
            {
                throw new EndOfStreamException("管道提前关闭");
            }

            read += n;
        }

        return buffer;
    }
}
