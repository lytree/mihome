using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.MiDrop;

namespace MiHome.Desktop.Services;

/// <summary>本机 MiDrop 发送票据：对端用 <see cref="User"/>/<see cref="TaskId"/> 拉取 <see cref="Url"/> 指向的任务。</summary>
public sealed record MiDropSendTicket(string User, string TaskId, string Url, int FileCount, long TotalSize);

/// <summary>
/// 桌面端的 MiDrop 数据面入口：把 <see cref="MiDropHttpServer"/>（本机作为发送端）与
/// <see cref="MiDropHttpClient"/>（本机作为接收端）包成可启停的服务，并承载剪贴板互通。
/// </summary>
/// <remarks>
/// 这是 HTTPS 数据面本身（TCP 10000，自签证书），不依赖 HyperConnect 的控制面；
/// 端地址、user、task 由界面显式给出 —— 设备发现仍只有官方 Lyra 通道，本层不做伪造发现。
/// 收发状态统一用 <see cref="TransferProgress"/>（与 HC 的事件同模型），界面与历史共用一套渲染。
/// </remarks>
public sealed class MiDropService : IAsyncDisposable
{
    private sealed class SendState
    {
        public SendState(long totalSize, int fileCount, string fileName)
        {
            TotalSize = totalSize;
            FileCount = fileCount;
            FileName = fileName;
        }

        public long TotalSize { get; }

        public int FileCount { get; }

        public string FileName { get; }
    }

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, SendState> _sends = new(StringComparer.Ordinal);
    private MiDropHttpServer? _server;

    /// <summary>
    /// 本机作为发送端的进度 / 状态变化（waiting / running / completed / failed / cancelled），
    /// 字段与 HC 的 <c>transferProgress</c> 一一对应，界面直接用同一套进度条与历史。
    /// </summary>
    public event Action<TransferProgress>? ProgressChanged;

    /// <summary>服务是否在监听。</summary>
    public bool IsRunning => _server is not null;

    /// <summary>实际监听端口（未启动时是默认端口）。</summary>
    public int Port => _server?.BoundPort ?? MiDropHttpProtocol.Port;

    /// <summary>最近一次启动失败原因。</summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// 启动本机 HTTPS 服务。<paramref name="port"/> 传 0 时由系统分配（测试用）。
    /// 端口被占用或没有权限时返回 <c>false</c>，原因写入 <see cref="LastError"/>。
    /// </summary>
    public async Task<bool> StartAsync(int port, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_server is not null)
            {
                return true;
            }

            var server = new MiDropHttpServer(port);
            try
            {
                await server.StartAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is SocketException or IOException or InvalidOperationException)
            {
                LastError = ex is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse }
                    ? $"端口 {port} 已被占用，请换一个端口或关闭占用程序"
                    : $"启动 MiDrop 服务失败：{ex.Message}";
                await server.DisposeAsync().ConfigureAwait(false);
                return false;
            }

            _server = server;
            server.Traced += message => AppLog.Write($"MiDrop: {message}");
            server.FileProgressed += args => Emit(new TransferProgress
            {
                OperationId = args.TaskId,
                DeviceId = args.User,
                Direction = "send",
                Status = args.Status,
                Progress = args.TotalSize > 0 ? (double)args.CurrentSize / args.TotalSize : null,
                CurrentSize = args.CurrentSize,
                TotalSize = args.TotalSize,
                FileCount = args.FileCount,
                FileName = args.FileName,
            });
            server.FileVerified += args =>
            {
                if (args.Verified)
                {
                    return;
                }

                var state = GetState(args.User, args.TaskId);
                Emit(new TransferProgress
                {
                    OperationId = args.TaskId,
                    DeviceId = args.User,
                    Direction = "send",
                    Status = "failed",
                    Error = "对端 MD5 校验失败",
                    FileName = state?.FileName,
                    FileCount = state?.FileCount,
                    TotalSize = state?.TotalSize,
                });
            };
            server.TaskCompleted += args =>
            {
                AppLog.Write($"MiDrop 任务完成：user={args.User} task={args.TaskId}");
                var state = GetState(args.User, args.TaskId);
                Emit(new TransferProgress
                {
                    OperationId = args.TaskId,
                    DeviceId = args.User,
                    Direction = "send",
                    Status = "completed",
                    Progress = 1.0,
                    CurrentSize = state?.TotalSize,
                    TotalSize = state?.TotalSize,
                    FileCount = state?.FileCount,
                    FileName = state?.FileName,
                });
            };
            server.Reported += args =>
            {
                if (!args.Action.Equals("progress", StringComparison.OrdinalIgnoreCase))
                {
                    AppLog.Write($"MiDrop 对端上报：action={args.Action} id={args.FileId} {args.Current}/{args.Total}");
                }
            };
            LastError = null;
            AppLog.Write($"MiDrop 数据面已监听 TCP {server.BoundPort}（HTTPS，自签证书）");
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>停止监听（已注册的任务与剪贴板内容一并失效）。</summary>
    public async Task StopAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_server is null)
            {
                return;
            }

            var server = _server;
            _server = null;
            _sends.Clear();
            await server.DisposeAsync().ConfigureAwait(false);
            AppLog.Write("MiDrop 数据面已停止");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 把本机文件 / 目录注册成一个发送任务，返回对端可拉取的地址。
    /// 任务在服务停止前一直有效；同一文件可重复注册到不同任务。
    /// </summary>
    public MiDropSendTicket RegisterSend(IEnumerable<string> paths)
    {
        var server = _server ?? throw new InvalidOperationException("MiDrop 服务尚未启动，无法生成发送任务");
        var files = MiDropHttpProtocol.FromPaths(paths);
        if (files.Count == 0)
        {
            throw new InvalidOperationException("没有可发送的文件");
        }

        var user = "pc-" + Guid.NewGuid().ToString("N")[..12];
        var task = "t-" + Guid.NewGuid().ToString("N")[..12];
        server.RegisterTask(user, task, files);

        var totalSize = files.Sum(file => new FileInfo(file.Path).Length);
        _sends[Key(user, task)] = new SendState(totalSize, files.Count, Path.GetFileName(files[0].Path));

        var url =
            $"https://{LocalIPv4() ?? "127.0.0.1"}:{Port}{MiDropHttpProtocol.FileInfoPath}" +
            $"?user={Uri.EscapeDataString(user)}&task={Uri.EscapeDataString(task)}";
        AppLog.Write($"MiDrop 已注册发送任务：文件 {files.Count} 个（{totalSize} 字节），任务 {task}");
        Emit(new TransferProgress
        {
            OperationId = task,
            DeviceId = user,
            Direction = "send",
            Status = "waiting",
            Progress = 0,
            CurrentSize = 0,
            TotalSize = totalSize,
            FileCount = files.Count,
            FileName = Path.GetFileName(files[0].Path),
        });
        return new MiDropSendTicket(user, task, url, files.Count, totalSize);
    }

    /// <summary>取消一个尚未完成的本机发送任务：对端后续的 <c>file</c> 请求会返回 403。</summary>
    public bool CancelSend(string user, string taskId)
    {
        var server = _server;
        if (server is null || !server.CancelTask(user, taskId))
        {
            return false;
        }

        var state = GetState(user, taskId);
        Emit(new TransferProgress
        {
            OperationId = taskId,
            DeviceId = user,
            Direction = "send",
            Status = "cancelled",
            Progress = 0,
            CurrentSize = 0,
            TotalSize = state?.TotalSize,
            FileCount = state?.FileCount,
            FileName = state?.FileName,
        });
        AppLog.Write($"MiDrop 发送任务已取消：user={user} task={taskId}");
        return true;
    }

    /// <summary>列出对端任务里的文件（用于接收前展示数量与总大小）。</summary>
    public async Task<IReadOnlyList<MiDropHttpFileInfo>> ListFilesAsync(
        string host,
        int port,
        string user,
        string taskId,
        string? deviceId = null,
        CancellationToken cancellationToken = default)
    {
        using var client = new MiDropHttpClient(host, port is >= 1 and <= 65535 ? port : MiDropHttpProtocol.Port);
        return await client.GetFileInfoAsync(user, taskId, deviceId ?? string.Empty, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>从对端拉取一个任务的全部文件（落到设置里的接收目录），带 MD5 校验与完成回执。</summary>
    public async Task<IReadOnlyList<MiDropDownloadResult>> ReceiveAsync(
        string host,
        int port,
        string user,
        string taskId,
        string? deviceId = null,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        using var client = new MiDropHttpClient(host, port is >= 1 and <= 65535 ? port : MiDropHttpProtocol.Port);
        var destination = AppServices.Settings.EffectiveTransferSaveDirectory;
        AppLog.Write($"MiDrop 开始接收：{host}:{port} user={user} task={taskId} → {destination}");
        return await client
            .DownloadAllAsync(user, taskId, deviceId ?? string.Empty, destination, progress, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>把一段内容挂到本机服务的剪贴板端点（对端 <c>GET /clipdata?user=</c> 可读）。</summary>
    public void PublishClipboard(string user, MiDropClipData clip)
    {
        var server = _server ?? throw new InvalidOperationException("MiDrop 服务尚未启动，无法提供剪贴板内容");
        server.SetClipData(user, clip);
        AppLog.Write($"MiDrop 已发布剪贴板：user={user}，subtype={clip.Subtype}，{clip.Bytes.Length} 字节");
    }

    /// <summary>从对端拉取剪贴板内容。</summary>
    public async Task<MiDropClipData> FetchClipboardAsync(
        string host,
        int port,
        string user,
        CancellationToken cancellationToken = default)
    {
        using var client = new MiDropHttpClient(host, port is >= 1 and <= 65535 ? port : MiDropHttpProtocol.Port);
        return await client.GetClipDataAsync(user, "json", cancellationToken).ConfigureAwait(false);
    }

    private SendState? GetState(string user, string taskId)
        => _sends.TryGetValue(Key(user, taskId), out var state) ? state : null;

    private static string Key(string user, string taskId) => $"{user}|{taskId}";

    private void Emit(TransferProgress progress) => ProgressChanged?.Invoke(progress);

    /// <summary>本机首个非环回 IPv4（对端要用这个地址访问本机服务）；没有时回退 127.0.0.1。</summary>
    public static string? LocalIPv4()
    {
        try
        {
            var candidates = NetworkInterface.GetAllNetworkInterfaces()
                .Where(nic =>
                    nic.OperationalStatus == OperationalStatus.Up &&
                    nic.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .SelectMany(nic => nic.GetIPProperties().UnicastAddresses
                    .Where(address => address.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(address => address.Address))
                .Where(address => !IPAddress.IsLoopback(address) && !address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                .ToArray();

            return candidates.FirstOrDefault()?.ToString();
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}
