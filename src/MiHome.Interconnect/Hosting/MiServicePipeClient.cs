using MiHome.Interconnect.Transport;

namespace MiHome.Interconnect.Hosting;

/// <summary>MiService 管道客户端参数。</summary>
public sealed class MiServicePipeOptions
{
    /// <summary>裸管道名（默认固定 GUID）。</summary>
    public string PipeName { get; init; } = MiServicePipeProtocol.PipeName;

    /// <summary>上报时带的 appId。</summary>
    public int AppId { get; init; } = MiServicePipeProtocol.DefaultAppId;

    /// <summary>断线后的重连间隔（原版 5 s）。</summary>
    public TimeSpan ReconnectDelay { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>单次连接超时；连不上只记日志，等下轮重连。</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// 小米 PC 侧账号服务（MiService）的登录通知管道客户端，对应原版
/// <c>src/main/libs/xiaomi/miservice-pipe.ts</c> 的 <c>MiServicePipe</c>。
/// </summary>
/// <remarks>
/// 单向通知：本地账号登录 / 登出后发 <c>login_req</c> / <c>logout_req</c>，服务端只回
/// <c>result</c> 成败，不承载业务数据。连接失败或断开后每 <see cref="MiServicePipeOptions.ReconnectDelay"/>
/// 重连一次，<see cref="ConnectionChanged"/> 只在 0/1 变化时上报。
/// <para>
/// 非 Windows 平台默认不启用（<see cref="IsSupported"/> 为 <c>false</c>），但工程仍可跨平台编译；
/// 测试可以通过注入 <see cref="IRpcConnector"/> 在内存传输上跑完整帧流程。
/// </para>
/// </remarks>
public sealed class MiServicePipeClient : IAsyncDisposable
{
    private readonly MiServicePipeOptions _options;
    private readonly IRpcConnector? _connector;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();

    private Task? _loop;
    private volatile Stream? _stream;
    private volatile bool _connected;
    private bool _disposed;

    public MiServicePipeClient(MiServicePipeOptions? options = null, IRpcConnector? connector = null)
    {
        _options = options ?? new MiServicePipeOptions();
        _connector = connector;

        // 默认走固定管道路径；注入 connector 时由调用方保证平台可用
        IsSupported = connector is not null || OperatingSystem.IsWindows();
    }

    /// <summary>当前平台 / 注入条件是否支持这条管道。</summary>
    public bool IsSupported { get; }

    /// <summary>管道是否已连接。</summary>
    public bool IsConnected => _connected;

    /// <summary>最近一次连接失败的原因。</summary>
    public string? LastError { get; private set; }

    /// <summary>连接状态变化（<c>true</c> = 已连接）；只在变化时触发。</summary>
    public event Action<bool>? ConnectionChanged;

    /// <summary>收到 <c>login_rsp</c> / <c>logout_rsp</c>。</summary>
    public event Action<MiServiceResponse>? ResponseReceived;

    /// <summary>启动后台连接循环；重复调用无副作用。</summary>
    public void Start()
    {
        if (!IsSupported)
        {
            return;
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _loop ??= Task.Run(() => RunAsync(_cts.Token));
        }
    }

    /// <summary>发送登录通知；未连接时返回 <c>false</c>（调用方等连上后重发）。</summary>
    public Task<bool> NotifyLoginAsync(CancellationToken cancellationToken = default)
        => NotifyAsync(MiServicePipeProtocol.EncodeLoginRequest(_options.AppId), cancellationToken);

    /// <summary>发送登出通知；未连接时返回 <c>false</c>。</summary>
    public Task<bool> NotifyLogoutAsync(CancellationToken cancellationToken = default)
        => NotifyAsync(MiServicePipeProtocol.EncodeLogoutRequest(_options.AppId), cancellationToken);

    private async Task<bool> NotifyAsync(byte[] frame, CancellationToken cancellationToken)
    {
        var stream = _stream;
        if (stream is null || !_connected)
        {
            return false;
        }

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            LastError = ex.Message;
            return false;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var connector = _connector ?? new NamedPipeConnector(_options.PipeName);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(_options.ConnectTimeout);

                var stream = await connector.ConnectAsync(timeout.Token).ConfigureAwait(false);
                await AttachAsync(stream, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException
                or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                LastError = ex.Message;
            }

            SetConnected(false);

            try
            {
                await Task.Delay(_options.ReconnectDelay, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        SetConnected(false);
    }

    private async Task AttachAsync(Stream stream, CancellationToken cancellationToken)
    {
        _stream = stream;
        SetConnected(true);

        try
        {
            await ReadLoopAsync(stream, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            LastError = ex.Message;
        }
        finally
        {
            _stream = null;
            stream.Dispose();
        }
    }

    private async Task ReadLoopAsync(Stream stream, CancellationToken cancellationToken)
    {
        var preamble = new byte[MiServicePipeProtocol.PreambleLength];

        while (!cancellationToken.IsCancellationRequested)
        {
            // 每条消息都以 4 字节 0 前缀开头，长度由 protobuf-lite 的 length-delimited 字段自描述
            if (!await ReadExactAsync(stream, preamble, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            var frame = new List<byte>(32);
            frame.AddRange(preamble);

            var tag = await ReadVarintAsync(stream, frame, cancellationToken).ConfigureAwait(false);
            if (tag is null)
            {
                return;
            }

            var wire = (int)(tag.Value & 0x07);
            if (wire != 2)
            {
                // 帧结构不认识：丢掉这条连接，让外层按 5 s 重连
                return;
            }

            var size = await ReadVarintAsync(stream, frame, cancellationToken).ConfigureAwait(false);
            if (size is null || size.Value > 64 * 1024)
            {
                return;
            }

            var body = new byte[(int)size.Value];
            if (body.Length > 0 && !await ReadExactAsync(stream, body, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            frame.AddRange(body);

            if (MiServicePipeProtocol.Decode(frame.ToArray()) is { } response)
            {
                ResponseReceived?.Invoke(response);
            }
        }
    }

    private static async Task<bool> ReadExactAsync(Stream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[offset..], cancellationToken).ConfigureAwait(false);
            if (read <= 0)
            {
                return false;
            }

            offset += read;
        }

        return true;
    }

    /// <summary>读一个 varint，同时把原始字节追加进 <paramref name="sink"/>（拼回完整帧用）。</summary>
    private static async Task<ulong?> ReadVarintAsync(Stream stream, List<byte> sink, CancellationToken cancellationToken)
    {
        var one = new byte[1];
        ulong value = 0;
        var shift = 0;

        while (shift < 64)
        {
            if (!await ReadExactAsync(stream, one, cancellationToken).ConfigureAwait(false))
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

    private void SetConnected(bool connected)
    {
        if (_connected == connected)
        {
            return;
        }

        _connected = connected;
        if (connected)
        {
            LastError = null;
        }

        ConnectionChanged?.Invoke(connected);
    }

    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        await _cts.CancelAsync().ConfigureAwait(false);

        var drained = true;
        var loop = _loop;
        if (loop is not null)
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or AggregateException)
            {
                // 读循环卡在 ReadAsync 上时不再等：流已由 AttachAsync 的 finally 回收
                drained = false;
            }
        }

        if (drained)
        {
            _cts.Dispose();
        }

        _writeGate.Dispose();
    }
}
