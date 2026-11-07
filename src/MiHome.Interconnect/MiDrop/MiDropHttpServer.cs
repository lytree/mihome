using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MiHome.Interconnect.MiDrop;

/// <summary>
/// MiDrop 数据面服务端：在 TCP 10000 上提供 HTTPS，按任务暴露
/// <c>fileinfo</c> / <c>file</c> / <c>fileverify</c> / <c>taskcomplete</c> / <c>report</c>，
/// 并按用户暴露 <c>clipdata</c> / <c>thumbnail</c>。
/// 电脑作为发送端时由本类直接把文件给对端拉取；不依赖电脑管家 Thrift 控制面。
/// </summary>
public sealed class MiDropHttpServer : IAsyncDisposable
{
    /// <summary>发送进度上报的最小步长：每 1 MB 触发一次，避免 64KB 一次把界面刷爆。</summary>
    private const long ProgressStep = 1024 * 1024;

    private readonly int _port;
    private readonly X509Certificate2 _certificate;
    private readonly ConcurrentDictionary<string, TaskEntry> _tasks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ThumbnailEntry> _thumbnails = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, MiDropClipData> _clips = new(StringComparer.Ordinal);
    private TcpListener? _listener;
    private CancellationTokenSource? _stop;
    private Task? _acceptLoop;

    public MiDropHttpServer(int port = MiDropHttpProtocol.Port, X509Certificate2? certificate = null)
    {
        _port = port;
        _certificate = certificate ?? MiDropHttpProtocol.CreateCertificate();
    }

    /// <summary>一次传输任务完成（收到 <c>taskcomplete</c>）。</summary>
    public event Action<MiDropTaskCompletedEventArgs>? TaskCompleted;

    /// <summary>
    /// 发送进度（对端每拉取约 1 MB 触发一次，含任务累计字节）。
    /// 与 HC 的 <c>transferProgress</c> 对齐，用来驱动同一个进度条。
    /// </summary>
    public event Action<MiDropFileProgressEventArgs>? FileProgressed;

    /// <summary>对端回执的 MD5 校验结果（<c>fileverify</c>）。</summary>
    public event Action<MiDropFileVerifiedEventArgs>? FileVerified;

    /// <summary>收到对端的进度上报（<c>report</c>）。</summary>
    public event Action<MiDropReportEventArgs>? Reported;

    /// <summary>
    /// 诊断日志：逐条记录收到的请求与处理异常。对端在"传到 100% 后失败"时，
    /// 靠这些日志才能确定失败在 <c>fileverify</c> / <c>taskcomplete</c> 还是连接本身。
    /// </summary>
    public event Action<string>? Traced;

    public int Port => _port;

    /// <summary>实际监听端口（构造时传 0 可用于测试，此时 <see cref="Port"/> 仍是 0）。</summary>
    public int BoundPort => _listener?.LocalEndpoint is IPEndPoint endpoint ? endpoint.Port : _port;

    public IReadOnlyCollection<string> RegisteredTasks => _tasks.Keys.ToArray();

    public void RegisterTask(string user, string taskId, IEnumerable<MiDropHttpFileSource> files)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(user);
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        var entries = files.Select(file =>
        {
            if (!File.Exists(file.Path))
            {
                throw new FileNotFoundException($"互传文件不存在：{file.Path}", file.Path);
            }

            return new FileEntry(
                file.Id,
                file.Name ?? Path.GetFileName(file.Path),
                new FileInfo(file.Path));
        }).ToArray();
        if (entries.Length == 0)
        {
            throw new ArgumentException("互传任务至少要有一个文件。", nameof(files));
        }

        _tasks[Key(user, taskId)] = new TaskEntry(user, taskId, entries);
    }

    /// <summary>注册目录：递归展开全部文件，文件名保留目录内相对路径。</summary>
    public void RegisterTask(string user, string taskId, string directory)
        => RegisterTask(user, taskId, MiDropHttpProtocol.FromDirectory(directory));

    /// <summary>注册文件 / 目录混合列表，自动分配文件 id。</summary>
    public void RegisterTask(string user, string taskId, IEnumerable<string> paths)
        => RegisterTask(user, taskId, MiDropHttpProtocol.FromPaths(paths));

    /// <summary>注册缩略图（<c>GET /api/1.0/thumbnail?user=&amp;id=</c>）。</summary>
    public void RegisterThumbnail(string user, string id, string path, string? contentType = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(user);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"缩略图不存在：{path}", path);
        }

        _thumbnails[Key(user, id)] = new ThumbnailEntry(path, contentType);
    }

    /// <summary>设置用户当前剪贴板内容（<c>GET /api/1.0/clipdata?user=&amp;format=</c>）。</summary>
    public void SetClipData(string user, MiDropClipData clip)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(user);
        _clips[user] = clip;
    }

    /// <summary>取消任务（对齐原生 <c>cancel_task(user, task)</c>）：后续 <c>fileinfo</c> 返回 status 8，<c>file</c> 返回 403。</summary>
    public bool CancelTask(string user, string taskId)
        => _tasks.TryGetValue(Key(user, taskId), out var entry) && entry.MarkCancelled();

    public bool RemoveTask(string user, string taskId) => _tasks.TryRemove(Key(user, taskId), out _);

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_listener is not null)
        {
            return;
        }

        var listener = new TcpListener(IPAddress.Any, _port);
        listener.Start();
        _listener = listener;
        _stop = new CancellationTokenSource();
        var token = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, cancellationToken).Token;
        _acceptLoop = AcceptLoopAsync(listener, token);
        await Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        if (_listener is null)
        {
            return;
        }

        _stop?.Cancel();
        _listener.Stop();
        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop;
            }
            catch (OperationCanceledException)
            {
            }
        }

        _listener = null;
        _acceptLoop = null;
        _stop?.Dispose();
        _stop = null;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _certificate.Dispose();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }

            _ = HandleClientAsync(client, cancellationToken);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        {
            client.NoDelay = true;
            SslStream? ssl = null;
            try
            {
                ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
                await ssl.AuthenticateAsServerAsync(
                    new SslServerAuthenticationOptions
                    {
                        ServerCertificate = _certificate,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        ClientCertificateRequired = false,
                    },
                    cancellationToken);

                // HTTP/1.1 默认长连接：对端可能在同一连接上连续发 fileinfo / file / fileverify /
                // taskcomplete。之前每个连接只处理一个请求就关闭，对端复用连接时最后一步会直接断掉。
                while (!cancellationToken.IsCancellationRequested)
                {
                    Request? request;
                    using (var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                    {
                        idle.CancelAfter(TimeSpan.FromSeconds(30));
                        try
                        {
                            request = await ReadRequestAsync(ssl, idle.Token);
                        }
                        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                        {
                            break; // 空闲超时，正常关闭
                        }
                    }

                    if (request is null)
                    {
                        break; // 对端关闭连接
                    }

                    Trace($"{request.Method} {request.Target}");
                    await DispatchAsync(ssl, request, cancellationToken);
                    if (WantsClose(request))
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
            catch (AuthenticationException)
            {
            }
            catch (Exception exception)
            {
                // 之前这里只吞掉三种异常，其它异常会让连接被无响应地断开，
                // 对端只能看到"传输到最后失败"而拿不到原因。
                Trace($"MiDrop 请求处理异常：{exception.GetType().Name}: {exception.Message}");
                try
                {
                    if (ssl is not null)
                    {
                        await WriteJsonAsync(ssl, HttpStatus.InternalError, ErrorJson(500, "internal error"), cancellationToken);
                    }
                }
                catch (Exception)
                {
                    // 连接已不可写，忽略
                }
            }
            finally
            {
                ssl?.Dispose();
            }
        }
    }

    private void Trace(string message)
    {
        var handler = Traced;
        if (handler is null)
        {
            return;
        }

        try
        {
            handler(message);
        }
        catch (Exception)
        {
            // 日志失败不能影响数据面
        }
    }

    private static bool WantsClose(Request request) =>
        request.Headers.TryGetValue("Connection", out var value) &&
        value.Contains("close", StringComparison.OrdinalIgnoreCase);

    private async Task DispatchAsync(Stream stream, Request request, CancellationToken cancellationToken)
    {
        var query = ParseQuery(request.Target);
        switch (request.Path)
        {
            case MiDropHttpProtocol.FileInfoPath when request.Method == "GET":
                await HandleFileInfoAsync(stream, query, cancellationToken);
                break;
            case MiDropHttpProtocol.FilePath when request.Method == "GET":
                await HandleFileAsync(stream, query, request.Headers, cancellationToken);
                break;
            case MiDropHttpProtocol.FileVerifyPath when request.Method == "POST":
                await HandleFileVerifyAsync(stream, query, request.Body, cancellationToken);
                break;
            case MiDropHttpProtocol.TaskCompletePath when request.Method == "POST":
                await HandleTaskCompleteAsync(stream, query, request.Body, cancellationToken);
                break;
            case MiDropHttpProtocol.ReportPath when request.Method == "POST":
                await HandleReportAsync(stream, query, request.Body, cancellationToken);
                break;
            case MiDropHttpProtocol.ClipDataPath when request.Method == "GET":
                await HandleClipDataAsync(stream, query, cancellationToken);
                break;
            case MiDropHttpProtocol.ThumbnailPath when request.Method == "GET":
                await HandleThumbnailAsync(stream, query, cancellationToken);
                break;
            case var _ when request.Path.StartsWith("/api/1.0/", StringComparison.Ordinal):
                await WriteJsonAsync(stream, HttpStatus.MethodNotAllowed, ErrorJson(405, "method not allowed"), cancellationToken);
                break;
            default:
                await WriteJsonAsync(stream, HttpStatus.NotFound, ErrorJson(404, "not found"), cancellationToken);
                break;
        }
    }

    private async Task HandleFileInfoAsync(Stream stream, IReadOnlyDictionary<string, string> query, CancellationToken cancellationToken)
    {
        var entry = ResolveTask(query, out var error);
        if (entry is null)
        {
            await WriteTaskErrorAsync(stream, error!, cancellationToken);
            return;
        }

        if (entry.Cancelled)
        {
            await WriteJsonAsync(stream, HttpStatus.Ok, ErrorJson(8, "cancel"), cancellationToken);
            return;
        }

        var files = new JsonArray();
        foreach (var file in entry.Files)
        {
            var metadata = await file.ReadMetadataAsync(cancellationToken);
            files.Add(new JsonObject
            {
                ["id"] = file.Id,
                ["srcname"] = file.Name,
                ["size"] = metadata.Size,
                ["md5"] = metadata.Md5,
            });
        }

        var data = new JsonObject
        {
            ["files"] = files,
            ["nexttaskid"] = 0,
            ["nexttaskfilecnt"] = 0,
        };
        var payload = new JsonObject { ["status"] = 0, ["data"] = data };
        await WriteJsonAsync(stream, HttpStatus.Ok, payload.ToJsonString(), cancellationToken);
    }

    private async Task HandleFileAsync(
        Stream stream,
        IReadOnlyDictionary<string, string> query,
        IReadOnlyDictionary<string, string> headers,
        CancellationToken cancellationToken)
    {
        var entry = ResolveTask(query, out var error);
        if (entry is null)
        {
            await WriteTaskErrorAsync(stream, error!, cancellationToken);
            return;
        }

        if (!query.TryGetValue("id", out var id) || string.IsNullOrEmpty(id))
        {
            await WriteJsonAsync(stream, HttpStatus.BadRequest, ErrorJson(400, "file id or user or task is empty!"), cancellationToken);
            return;
        }

        if (entry.Cancelled)
        {
            await WriteJsonAsync(stream, HttpStatus.Forbidden, ErrorJson(403, "you have no authority to download this file"), cancellationToken);
            return;
        }

        var file = entry.Files.FirstOrDefault(candidate => candidate.Id == id);
        if (file is null)
        {
            await WriteJsonAsync(stream, HttpStatus.NotFound, ErrorJson(404, "file id not found!"), cancellationToken);
            return;
        }

        var metadata = await file.ReadMetadataAsync(cancellationToken);
        var range = ParseRange(headers, metadata.Size);
        if (range.Invalid)
        {
            await WriteHeadersAsync(
                stream,
                HttpStatus.RangeNotSatisfiable,
                new Dictionary<string, string>
                {
                    ["Content-Range"] = $"bytes */{metadata.Size}",
                    ["Content-Length"] = "0",
                },
                cancellationToken);
            return;
        }

        var start = range.Start;
        var length = range.Length;
        var status = range.Partial ? HttpStatus.PartialContent : HttpStatus.Ok;
        var responseHeaders = new Dictionary<string, string>
        {
            ["Content-Type"] = GuessContentType(file.Name),
            ["Content-Length"] = length.ToString(CultureInfo.InvariantCulture),
            ["Content-MD5"] = Convert.ToBase64String(metadata.Md5Bytes),
            ["Accept-Ranges"] = "bytes",
        };
        if (range.Partial)
        {
            responseHeaders["Content-Range"] = $"bytes {start}-{start + length - 1}/{metadata.Size}";
        }

        await WriteHeadersAsync(stream, status, responseHeaders, cancellationToken);
        await using var source = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
        source.Position = start;
        var totalSize = entry.TotalSize;
        var reported = 0L;
        await CopyExactAsync(source, stream, length, cancellationToken, copied =>
        {
            var sent = entry.AddSent(copied);
            if (sent - reported >= ProgressStep || sent >= totalSize)
            {
                reported = sent;
                FileProgressed?.Invoke(new MiDropFileProgressEventArgs(
                    entry.User, entry.TaskId, file.Id, file.Name, sent, totalSize, entry.Files.Count, "running"));
            }
        });
        await stream.FlushAsync(cancellationToken);
        var finalSent = entry.SentBytes;
        FileProgressed?.Invoke(new MiDropFileProgressEventArgs(
            entry.User, entry.TaskId, file.Id, file.Name, finalSent, totalSize, entry.Files.Count, "running"));
        Trace($"file id={file.Id} name={file.Name} range={start}+{length}/{metadata.Size} 已发送（任务累计 {finalSent}/{totalSize}）");
    }

    private async Task HandleFileVerifyAsync(
        Stream stream,
        IReadOnlyDictionary<string, string> query,
        byte[] body,
        CancellationToken cancellationToken)
    {
        var entry = ResolveTask(query, out var error);
        if (entry is null)
        {
            await WriteTaskErrorAsync(stream, error!, cancellationToken);
            return;
        }

        var parsed = ParseJsonBody(body);
        var id = ReadString(parsed, "id");
        var md5 = ReadString(parsed, "md5");
        var file = id is null ? null : entry.Files.FirstOrDefault(candidate => candidate.Id == id);
        if (file is null || md5 is null)
        {
            await WriteJsonAsync(stream, HttpStatus.BadRequest, ErrorJson(400, "invalid verify payload"), cancellationToken);
            return;
        }

        var metadata = await file.ReadMetadataAsync(cancellationToken);
        var verified = IsDigestMatch(metadata.Md5, metadata.Md5Bytes, md5);
        Trace($"fileverify user={entry.User} task={entry.TaskId} id={id} md5={md5} 结果={verified}");
        FileVerified?.Invoke(new MiDropFileVerifiedEventArgs(entry.User, entry.TaskId, id ?? string.Empty, verified));
        var result = new JsonObject
        {
            ["status"] = verified ? 0 : 1,
            ["data"] = new JsonObject
            {
                ["code"] = verified ? 0 : 4,
                ["reason"] = verified ? string.Empty : "md5 verfiy failed",
            },
        };
        await WriteJsonAsync(stream, HttpStatus.Ok, result.ToJsonString(), cancellationToken);
    }

    /// <summary>
    /// 对端回传的摘要可能来自 <c>fileinfo</c> 的十六进制 md5，也可能来自 <c>Content-MD5</c> 的
    /// Base64；两种都认，避免"文件传完了但校验回执被判失败"。
    /// </summary>
    private static bool IsDigestMatch(string expectedHex, byte[] expectedBytes, string provided)
    {
        var value = provided.Trim();
        if (string.Equals(value, expectedHex, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            var decoded = Convert.FromBase64String(value);
            return decoded.Length == expectedBytes.Length &&
                   CryptographicOperations.FixedTimeEquals(decoded, expectedBytes);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private async Task HandleTaskCompleteAsync(
        Stream stream,
        IReadOnlyDictionary<string, string> query,
        byte[] body,
        CancellationToken cancellationToken)
    {
        var entry = ResolveTask(query, out var error);
        if (entry is null)
        {
            await WriteTaskErrorAsync(stream, error!, cancellationToken);
            return;
        }

        if (entry.Cancelled)
        {
            await WriteJsonAsync(stream, HttpStatus.Forbidden, ErrorJson(8, "cancel"), cancellationToken);
            return;
        }

        var parsed = ParseJsonBody(body);
        var nextTaskId = ReadInt(parsed, "nexttaskid") ?? 0;
        var nextTaskFileCount = ReadInt(parsed, "nexttaskfilecnt") ?? 0;
        entry.MarkCompleted();
        Trace($"taskcomplete user={entry.User} task={entry.TaskId} nexttaskid={nextTaskId}");
        TaskCompleted?.Invoke(new MiDropTaskCompletedEventArgs(entry.User, entry.TaskId, nextTaskId, nextTaskFileCount));
        await WriteJsonAsync(stream, HttpStatus.Ok, """{"status":0,"data":{"code":0,"reason":""}}""", cancellationToken);
    }

    private async Task HandleReportAsync(
        Stream stream,
        IReadOnlyDictionary<string, string> query,
        byte[] body,
        CancellationToken cancellationToken)
    {
        var entry = ResolveTask(query, out var error);
        if (entry is null)
        {
            await WriteTaskErrorAsync(stream, error!, cancellationToken);
            return;
        }

        var parsed = ParseJsonBody(body);
        var fileId = ReadString(parsed, "id") ?? string.Empty;
        var total = ReadLong(parsed, "total") ?? 0;
        var current = ReadLong(parsed, "cur") ?? 0;
        var action = ReadString(parsed, "action") ?? string.Empty;
        Reported?.Invoke(new MiDropReportEventArgs(entry.User, entry.TaskId, fileId, total, current, action));
        await WriteJsonAsync(stream, HttpStatus.Ok, """{"status":0,"data":{"code":0,"reason":""}}""", cancellationToken);
    }

    private async Task HandleClipDataAsync(
        Stream stream,
        IReadOnlyDictionary<string, string> query,
        CancellationToken cancellationToken)
    {
        if (!query.TryGetValue("user", out var user) || string.IsNullOrWhiteSpace(user))
        {
            await WriteJsonAsync(stream, HttpStatus.BadRequest, ErrorJson(400, "user or task is empty!"), cancellationToken);
            return;
        }

        if (!query.TryGetValue("format", out var format) || string.IsNullOrWhiteSpace(format))
        {
            await WriteJsonAsync(stream, HttpStatus.BadRequest, ErrorJson(400, "clipdata format is empty!"), cancellationToken);
            return;
        }

        if (!_clips.TryGetValue(user, out var clip))
        {
            await WriteJsonAsync(stream, HttpStatus.NotFound, ErrorJson(404, "clip data not found!"), cancellationToken);
            return;
        }

        if (format.Equals("json", StringComparison.OrdinalIgnoreCase))
        {
            await WriteJsonAsync(stream, HttpStatus.Ok, MiDropHttpProtocol.SerializeClipData(clip), cancellationToken);
            return;
        }

        var bytes = clip.Bytes;
        await WriteHeadersAsync(
            stream,
            HttpStatus.Ok,
            new Dictionary<string, string>
            {
                ["Content-Type"] = string.IsNullOrEmpty(clip.Subtype) ? "application/octet-stream" : clip.Subtype,
                ["Content-Length"] = bytes.Length.ToString(CultureInfo.InvariantCulture),
            },
            cancellationToken);
        await stream.WriteAsync(bytes, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private async Task HandleThumbnailAsync(
        Stream stream,
        IReadOnlyDictionary<string, string> query,
        CancellationToken cancellationToken)
    {
        if (!query.TryGetValue("user", out var user) || string.IsNullOrWhiteSpace(user) ||
            !query.TryGetValue("id", out var id) || string.IsNullOrWhiteSpace(id))
        {
            await WriteJsonAsync(stream, HttpStatus.BadRequest, ErrorJson(400, "user or id is empty!"), cancellationToken);
            return;
        }

        if (!_thumbnails.TryGetValue(Key(user, id), out var entry))
        {
            await WriteJsonAsync(stream, HttpStatus.NotFound, ErrorJson(404, "thumbnail not found by this user id!"), cancellationToken);
            return;
        }

        var size = new FileInfo(entry.Path).Length;
        await WriteHeadersAsync(
            stream,
            HttpStatus.Ok,
            new Dictionary<string, string>
            {
                ["Content-Type"] = entry.ContentType ?? GuessContentType(entry.Path),
                ["Content-Length"] = size.ToString(CultureInfo.InvariantCulture),
            },
            cancellationToken);
        await using var source = new FileStream(entry.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
        await source.CopyToAsync(stream, cancellationToken);
    }

    private TaskEntry? ResolveTask(IReadOnlyDictionary<string, string> query, out string? error)
    {
        error = null;
        if (!query.TryGetValue("user", out var user) || !query.TryGetValue("task", out var task) ||
            string.IsNullOrEmpty(user) || string.IsNullOrEmpty(task))
        {
            error = "user or task is empty!";
            return null;
        }

        if (_tasks.TryGetValue(Key(user, task), out var entry))
        {
            return entry;
        }

        error = "file information not found by this user id!";
        return null;
    }

    private static Task WriteTaskErrorAsync(Stream stream, string error, CancellationToken cancellationToken)
    {
        var empty = string.Equals(error, "user or task is empty!", StringComparison.Ordinal);
        return WriteJsonAsync(
            stream,
            empty ? HttpStatus.BadRequest : HttpStatus.NotFound,
            ErrorJson(empty ? 400 : 404, error),
            cancellationToken);
    }

    private static string Key(string user, string taskId) => $"{user}\u001f{taskId}";

    private static string GuessContentType(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".mp4" => "video/mp4",
        ".mp3" => "audio/mpeg",
        ".txt" => "text/plain; charset=utf-8",
        ".pdf" => "application/pdf",
        ".zip" => "application/zip",
        _ => "application/octet-stream",
    };

    private static RangeSpec ParseRange(IReadOnlyDictionary<string, string> headers, long size)
    {
        var value = headers.FirstOrDefault(pair => pair.Key.Equals("Range", StringComparison.OrdinalIgnoreCase)).Value;
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            return new RangeSpec(0, size, Partial: false, Invalid: false);
        }

        var spec = value["bytes=".Length..];
        if (spec.Contains(','))
        {
            return new RangeSpec(0, 0, Partial: false, Invalid: true);
        }

        var parts = spec.Split('-', 2);
        long start;
        long end;
        if (parts[0].Length == 0)
        {
            var suffix = long.Parse(parts[1], CultureInfo.InvariantCulture);
            start = Math.Max(0, size - suffix);
            end = size - 1;
        }
        else
        {
            start = long.Parse(parts[0], CultureInfo.InvariantCulture);
            end = parts[1].Length == 0 ? size - 1 : long.Parse(parts[1], CultureInfo.InvariantCulture);
        }

        if (start < 0 || start >= size || end < start)
        {
            return new RangeSpec(0, 0, Partial: false, Invalid: true);
        }

        end = Math.Min(end, size - 1);
        return new RangeSpec(start, end - start + 1, Partial: true, Invalid: false);
    }

    private static async Task<Request?> ReadRequestAsync(Stream stream, CancellationToken cancellationToken)
    {
        var headerBlock = await ReadHeaderBlockAsync(stream, cancellationToken);
        if (headerBlock is null)
        {
            return null;
        }

        var lines = headerBlock.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var requestLine = lines[0].Split(' ', 3);
        if (requestLine.Length < 2)
        {
            return null;
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var separator = line.IndexOf(':');
            if (separator <= 0)
            {
                continue;
            }

            headers[line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }

        var target = requestLine[1];
        var question = target.IndexOf('?');
        var path = question < 0 ? target : target[..question];
        var body = await ReadBodyAsync(stream, headers, cancellationToken);
        return new Request(requestLine[0].ToUpperInvariant(), path, target, headers, body);
    }

    private static async Task<string?> ReadHeaderBlockAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length, 1), cancellationToken);
            if (read == 0)
            {
                return null;
            }

            length++;
            if (length >= 4 &&
                buffer[length - 4] == '\r' && buffer[length - 3] == '\n' &&
                buffer[length - 2] == '\r' && buffer[length - 1] == '\n')
            {
                return Encoding.ASCII.GetString(buffer, 0, length - 4);
            }
        }

        return null;
    }

    private static async Task<byte[]> ReadBodyAsync(
        Stream stream,
        IReadOnlyDictionary<string, string> headers,
        CancellationToken cancellationToken)
    {
        // 部分 HTTP 客户端对 POST 会先发 Expect: 100-continue 并等临时响应，
        // 不回 100 就会一直等到超时 —— 表现正好是"任务传到 100% 后失败"。
        if (headers.TryGetValue("Expect", out var expect) &&
            expect.Contains("100-continue", StringComparison.OrdinalIgnoreCase))
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"), cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }

        if (headers.TryGetValue("Transfer-Encoding", out var encoding) &&
            encoding.Contains("chunked", StringComparison.OrdinalIgnoreCase))
        {
            return await ReadChunkedBodyAsync(stream, cancellationToken);
        }

        if (!headers.TryGetValue("Content-Length", out var rawLength))
        {
            return Array.Empty<byte>();
        }

        var length = int.Parse(rawLength, CultureInfo.InvariantCulture);
        var body = new byte[length];
        await ReadExactAsync(stream, body, cancellationToken);
        return body;
    }

    private static async Task<byte[]> ReadChunkedBodyAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        while (true)
        {
            var line = await ReadAsciiLineAsync(stream, cancellationToken);
            if (line is null)
            {
                break;
            }

            var size = int.Parse(line.Split(';')[0].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (size == 0)
            {
                _ = await ReadAsciiLineAsync(stream, cancellationToken);
                break;
            }

            var chunk = new byte[size];
            await ReadExactAsync(stream, chunk, cancellationToken);
            output.Write(chunk);
            _ = await ReadAsciiLineAsync(stream, cancellationToken);
        }

        return output.ToArray();
    }

    private static async Task<string?> ReadAsciiLineAsync(Stream stream, CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        var single = new byte[1];
        while (true)
        {
            var read = await stream.ReadAsync(single.AsMemory(0, 1), cancellationToken);
            if (read == 0)
            {
                return builder.Length == 0 ? null : builder.ToString();
            }

            var value = single[0];
            if (value == '\n')
            {
                return builder.ToString().TrimEnd('\r');
            }

            builder.Append((char)value);
            if (builder.Length > 4096)
            {
                throw new IOException("HTTP 行过长。");
            }
        }
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset), cancellationToken);
            if (read == 0)
            {
                throw new IOException("HTTP 请求体不完整。");
            }

            offset += read;
        }
    }

    private static async Task CopyExactAsync(
        Stream source,
        Stream destination,
        long length,
        CancellationToken cancellationToken,
        Action<long>? copied = null)
    {
        var buffer = new byte[64 * 1024];
        var remaining = length;
        while (remaining > 0)
        {
            var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken);
            if (read == 0)
            {
                break;
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            remaining -= read;
            copied?.Invoke(read);
        }
    }

    private static async Task WriteJsonAsync(Stream stream, string status, string json, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        await WriteHeadersAsync(
            stream,
            status,
            new Dictionary<string, string>
            {
                ["Content-Type"] = "application/json; charset=utf-8",
                ["Content-Length"] = bytes.Length.ToString(CultureInfo.InvariantCulture),
            },
            cancellationToken);
        await stream.WriteAsync(bytes, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private static async Task WriteHeadersAsync(
        Stream stream,
        string status,
        IReadOnlyDictionary<string, string> headers,
        CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        builder.Append("HTTP/1.1 ").Append(status).Append("\r\n");
        foreach (var header in headers)
        {
            builder.Append(header.Key).Append(": ").Append(header.Value).Append("\r\n");
        }

        builder.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(builder.ToString()), cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private static string ErrorJson(int code, string reason) =>
        new JsonObject
        {
            ["status"] = code,
            ["data"] = new JsonObject
            {
                ["code"] = code,
                ["reason"] = reason,
            },
        }.ToJsonString();

    private static JsonNode? ParseJsonBody(byte[] body)
    {
        if (body.Length == 0)
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ReadString(JsonNode? node, string name)
    {
        // 真实对端的 id 是数字（<c>{"id":1,...}</c>），直接 GetValue&lt;string&gt; 会抛
        // InvalidOperationException，连接被无响应地断开。这里按文本统一取值。
        var value = node?[name] ?? node?["data"]?[name];
        return value switch
        {
            null => null,
            JsonValue jsonValue => jsonValue.TryGetValue<string>(out var text) ? text : jsonValue.ToString(),
            _ => value.ToJsonString(),
        };
    }

    private static int? ReadInt(JsonNode? node, string name)
    {
        var value = node?[name] ?? node?["data"]?[name];
        return value is null ? null : int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }

    private static long? ReadLong(JsonNode? node, string name)
    {
        var value = node?[name] ?? node?["data"]?[name];
        return value is null ? null : long.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }

    internal static IReadOnlyDictionary<string, string> ParseQuery(string target)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var question = target.IndexOf('?');
        if (question < 0)
        {
            return result;
        }

        foreach (var pair in target[(question + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var key = separator < 0 ? pair : pair[..separator];
            var value = separator < 0 ? string.Empty : pair[(separator + 1)..];
            result[Uri.UnescapeDataString(key)] = Uri.UnescapeDataString(value);
        }

        return result;
    }

    private sealed record RangeSpec(long Start, long Length, bool Partial, bool Invalid);

    private sealed record Request(
        string Method,
        string Path,
        string Target,
        IReadOnlyDictionary<string, string> Headers,
        byte[] Body);

    private sealed class TaskEntry
    {
        private int _completed;
        private int _cancelled;
        private long _sentBytes;

        public TaskEntry(string user, string taskId, IReadOnlyList<FileEntry> files)
        {
            User = user;
            TaskId = taskId;
            Files = files;
            TotalSize = files.Sum(file => file.Size);
        }

        public string User { get; }

        public string TaskId { get; }

        public IReadOnlyList<FileEntry> Files { get; }

        /// <summary>任务里所有文件的总字节数（HC 的 <c>totalSize</c>）。</summary>
        public long TotalSize { get; }

        /// <summary>已写给对端的累计字节数（HC 的 <c>currentSize</c>）。</summary>
        public long SentBytes => Volatile.Read(ref _sentBytes);

        public long AddSent(long bytes) => Interlocked.Add(ref _sentBytes, bytes);

        public bool Completed => Volatile.Read(ref _completed) != 0;

        public bool Cancelled => Volatile.Read(ref _cancelled) != 0;

        public void MarkCompleted() => Interlocked.Exchange(ref _completed, 1);

        public bool MarkCancelled() => Interlocked.Exchange(ref _cancelled, 1) == 0;
    }

    private sealed record ThumbnailEntry(string Path, string? ContentType);

    private sealed class FileEntry
    {
        private readonly object _gate = new();
        private FileMetadata? _metadata;

        public FileEntry(string id, string name, FileInfo file)
        {
            Id = id;
            Name = name;
            Path = file.FullName;
            Size = file.Length;
        }

        public string Id { get; }

        public string Name { get; }

        public string Path { get; }

        public long Size { get; }

        public async ValueTask<FileMetadata> ReadMetadataAsync(CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (_metadata is not null)
                {
                    return _metadata;
                }
            }

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            await using var stream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
            var buffer = new byte[64 * 1024];
            while (true)
            {
                var read = await stream.ReadAsync(buffer, cancellationToken);
                if (read == 0)
                {
                    break;
                }

                hash.AppendData(buffer, 0, read);
            }

            var digest = hash.GetHashAndReset();
            var metadata = new FileMetadata(Size, Convert.ToHexString(digest).ToLowerInvariant(), digest);
            lock (_gate)
            {
                _metadata = metadata;
            }

            return metadata;
        }
    }

    private sealed record FileMetadata(long Size, string Md5, byte[] Md5Bytes);
}

public sealed record MiDropTaskCompletedEventArgs(string User, string TaskId, int NextTaskId, int NextTaskFileCount);

/// <summary>本机发送任务的当前进度（对齐 HC 的 <c>transferProgress</c> 字段）。</summary>
public sealed record MiDropFileProgressEventArgs(
    string User,
    string TaskId,
    string FileId,
    string FileName,
    long CurrentSize,
    long TotalSize,
    int FileCount,
    string Status);

/// <summary>对端回执的 MD5 校验结果。</summary>
public sealed record MiDropFileVerifiedEventArgs(string User, string TaskId, string FileId, bool Verified);

public sealed record MiDropReportEventArgs(string User, string TaskId, string FileId, long Total, long Current, string Action);

internal static class HttpStatus
{
    public const string Ok = "200 OK";
    public const string PartialContent = "206 Partial Content";
    public const string BadRequest = "400 Bad Request";
    public const string Forbidden = "403 Forbidden";
    public const string NotFound = "404 Not Found";
    public const string MethodNotAllowed = "405 Method Not Allowed";
    public const string RangeNotSatisfiable = "416 Range Not Satisfiable";
    public const string InternalError = "500 Internal Server Error";
}
