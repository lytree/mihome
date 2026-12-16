// 文件式应用（.NET 10+）：不需要 csproj，直接
//   dotnet run samples/MiDropHttpDemo.cs -- serve <文件或目录> ...
//   dotnet run samples/MiDropHttpDemo.cs -- pull <host> <port> <user> <task> <接收目录>
//
// 方向与 MiDrop 一致：发送端在 TCP 10000 上开 HTTPS 服务，接收端按
// /api/1.0/fileinfo → file → fileverify → taskcomplete 顺序拉取。

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;

if (args.Length >= 2 && args[0] == "serve")
{
    await ServeAsync(args[1..]);
}
else if (args.Length == 6 && args[0] == "pull")
{
    await MiDropPuller.PullAsync(
        args[1],
        int.Parse(args[2], CultureInfo.InvariantCulture),
        args[3],
        args[4],
        args[5]);
}
else
{
    Console.WriteLine("用法：");
    Console.WriteLine("  dotnet run MiDropHttpDemo.cs -- serve <文件或目录> ...");
    Console.WriteLine("  dotnet run MiDropHttpDemo.cs -- pull <host> <port> <user> <task> <接收目录>");
}

static async Task ServeAsync(string[] paths)
{
    var expanded = new List<string>();
    foreach (var path in paths)
    {
        if (Directory.Exists(path))
        {
            expanded.AddRange(Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories));
        }
        else if (File.Exists(path))
        {
            expanded.Add(path);
        }
        else
        {
            Console.WriteLine($"找不到文件：{path}");
            return;
        }
    }

    if (expanded.Count == 0)
    {
        Console.WriteLine("没有可发送的文件。");
        return;
    }

    var items = expanded
        .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
        .Select((path, index) => new DropFile((index + 1).ToString(CultureInfo.InvariantCulture), path))
        .ToArray();

    await using var server = new MiDropServer();
    var user = "pc-" + Guid.NewGuid().ToString("N")[..12];
    var task = "t-" + Guid.NewGuid().ToString("N")[..12];
    server.RegisterTask(user, task, items);
    server.Start();

    var host = LocalIPv4() ?? "127.0.0.1";
    Console.WriteLine($"已提供 {items.Length} 个文件，等待对端拉取：");
    Console.WriteLine($"  host = {host}");
    Console.WriteLine($"  port = {server.Port}");
    Console.WriteLine($"  user = {user}");
    Console.WriteLine($"  task = {task}");
    Console.WriteLine();
    Console.WriteLine($"对端执行：dotnet run MiDropHttpDemo.cs -- pull {host} {server.Port} {user} {task} <接收目录>");
    Console.WriteLine("按 Ctrl+C 退出。");
    await Task.Delay(Timeout.Infinite);
}

static string? LocalIPv4()
{
    try
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(nic =>
                nic.OperationalStatus == OperationalStatus.Up &&
                nic.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .SelectMany(nic => nic.GetIPProperties().UnicastAddresses
                .Where(address => address.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(address => address.Address))
            .Where(address =>
                !IPAddress.IsLoopback(address) &&
                !address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
            .Select(address => address.ToString())
            .FirstOrDefault();
    }
    catch (NetworkInformationException)
    {
        return null;
    }
}

/// <summary>一个待发送的文件项。</summary>
public sealed record DropFile(string Id, string Path, string? Name = null);

/// <summary>
/// 发送端：在 TCP 10000 上开 HTTPS 服务，对端按 MiDrop 的 REST 契约来拉取。
/// </summary>
public sealed class MiDropServer : IAsyncDisposable
{
    private sealed record TaskEntry(IReadOnlyList<DropFile> Files);

    private sealed record Request(
        string Method,
        string Path,
        string Target,
        IReadOnlyDictionary<string, string> Headers,
        byte[] Body);

    private static class Status
    {
        public const string Ok = "200 OK";
        public const string BadRequest = "400 Bad Request";
        public const string NotFound = "404 Not Found";
    }

    private readonly ConcurrentDictionary<string, TaskEntry> _tasks = new(StringComparer.Ordinal);
    private readonly X509Certificate2 _certificate;
    private readonly int _port;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    public MiDropServer(int port = 10000)
    {
        _port = port;
        _certificate = CreateCertificate();
    }

    /// <summary>实际监听端口（构造时传 0 可由系统分配，测试用）。</summary>
    public int Port => _listener?.LocalEndpoint is IPEndPoint endpoint ? endpoint.Port : _port;

    /// <summary>注册一个发送任务：对端用 user + task 拉取。</summary>
    public void RegisterTask(string user, string taskId, IEnumerable<DropFile> files)
        => _tasks[Key(user, taskId)] = new TaskEntry(files.ToArray());

    public void Start()
    {
        _listener = new TcpListener(IPAddress.Any, _port);
        _listener.Start();
        _cts = new CancellationTokenSource();
        _ = AcceptLoopAsync(_listener, _cts.Token);
    }

    public Task StopAsync()
    {
        if (_listener is null)
        {
            return Task.CompletedTask;
        }

        _cts?.Cancel();
        _listener.Stop();
        _listener = null;
        _cts?.Dispose();
        _cts = null;
        return Task.CompletedTask;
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
            catch (Exception) when (cancellationToken.IsCancellationRequested)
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
            await using var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
            try
            {
                await ssl.AuthenticateAsServerAsync(
                    new SslServerAuthenticationOptions
                    {
                        ServerCertificate = _certificate,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        ClientCertificateRequired = false,
                    },
                    cancellationToken);

                // HTTP/1.1 长连接：对端会在同一连接上连发 fileinfo/file/fileverify/taskcomplete。
                while (!cancellationToken.IsCancellationRequested)
                {
                    var request = await ReadRequestAsync(ssl, cancellationToken);
                    if (request is null)
                    {
                        break;
                    }

                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {request.Method} {request.Target}");
                    await DispatchAsync(ssl, request, cancellationToken);

                    if (request.Headers.TryGetValue("Connection", out var connection) &&
                        connection.Contains("close", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or AuthenticationException or OperationCanceledException)
            {
                // 对端关闭 / TLS 失败 / 服务停止，均按连接结束处理。
            }
            catch (Exception exception)
            {
                Console.WriteLine($"请求处理异常：{exception.GetType().Name}: {exception.Message}");
            }
        }
    }

    private async Task DispatchAsync(Stream stream, Request request, CancellationToken cancellationToken)
    {
        var query = ParseQuery(request.Target);
        switch (request.Path)
        {
            case "/api/1.0/fileinfo" when request.Method == "GET":
                await HandleFileInfoAsync(stream, query, cancellationToken);
                break;
            case "/api/1.0/file" when request.Method == "GET":
                await HandleFileAsync(stream, query, cancellationToken);
                break;
            case "/api/1.0/fileverify" when request.Method == "POST":
                await HandleFileVerifyAsync(stream, query, request.Body, cancellationToken);
                break;
            case "/api/1.0/taskcomplete" when request.Method == "POST":
                await WriteJsonAsync(
                    stream,
                    Status.Ok,
                    """{"status":0,"data":{"code":0,"reason":""}}""",
                    cancellationToken);
                break;
            default:
                await WriteJsonAsync(stream, Status.NotFound, Error(404, "not found"), cancellationToken);
                break;
        }
    }

    private async Task HandleFileInfoAsync(
        Stream stream,
        IReadOnlyDictionary<string, string> query,
        CancellationToken cancellationToken)
    {
        var entry = ResolveTask(query, out var error, out var status);
        if (entry is null)
        {
            await WriteJsonAsync(stream, status, Error(StatusToCode(status), error!), cancellationToken);
            return;
        }

        var files = new JsonArray();
        foreach (var file in entry.Files)
        {
            var info = new FileInfo(file.Path);
            files.Add(new JsonObject
            {
                ["id"] = file.Id,
                ["srcname"] = file.Name ?? info.Name,
                ["size"] = info.Length,
                ["md5"] = await ComputeMd5HexAsync(file.Path, cancellationToken),
            });
        }

        var payload = new JsonObject
        {
            ["status"] = 0,
            ["data"] = new JsonObject
            {
                ["files"] = files,
                ["nexttaskid"] = 0,
                ["nexttaskfilecnt"] = 0,
            },
        };
        await WriteJsonAsync(stream, Status.Ok, payload.ToJsonString(), cancellationToken);
    }

    private async Task HandleFileAsync(
        Stream stream,
        IReadOnlyDictionary<string, string> query,
        CancellationToken cancellationToken)
    {
        var entry = ResolveTask(query, out var error, out var status);
        if (entry is null)
        {
            await WriteJsonAsync(stream, status, Error(StatusToCode(status), error!), cancellationToken);
            return;
        }

        if (!query.TryGetValue("id", out var id) || string.IsNullOrEmpty(id))
        {
            await WriteJsonAsync(
                stream,
                Status.BadRequest,
                Error(400, "file id or user or task is empty!"),
                cancellationToken);
            return;
        }

        var file = entry.Files.FirstOrDefault(candidate => candidate.Id == id);
        if (file is null)
        {
            await WriteJsonAsync(stream, Status.NotFound, Error(404, "file id not found!"), cancellationToken);
            return;
        }

        var info = new FileInfo(file.Path);
        var digest = await ComputeMd5BytesAsync(file.Path, cancellationToken);
        var headers = new Dictionary<string, string>
        {
            ["Content-Type"] = "application/octet-stream",
            ["Content-Length"] = info.Length.ToString(CultureInfo.InvariantCulture),
            // 注意：Content-MD5 用 Base64，fileinfo 里的 md5 用十六进制。
            ["Content-MD5"] = Convert.ToBase64String(digest),
            ["Accept-Ranges"] = "bytes",
        };
        await WriteHeadersAsync(stream, Status.Ok, headers, cancellationToken);

        await using var source = new FileStream(
            file.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
        await source.CopyToAsync(stream, 64 * 1024, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private async Task HandleFileVerifyAsync(
        Stream stream,
        IReadOnlyDictionary<string, string> query,
        byte[] body,
        CancellationToken cancellationToken)
    {
        var entry = ResolveTask(query, out var error, out var status);
        if (entry is null)
        {
            await WriteJsonAsync(stream, status, Error(StatusToCode(status), error!), cancellationToken);
            return;
        }

        JsonObject? parsed;
        try
        {
            parsed = JsonNode.Parse(Encoding.UTF8.GetString(body)) as JsonObject;
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException))
        {
            parsed = null;
        }

        var id = parsed?["id"]?.ToString();
        var provided = parsed?["md5"]?.ToString();
        var file = entry.Files.FirstOrDefault(candidate => candidate.Id == id);
        if (file is null || string.IsNullOrEmpty(provided))
        {
            await WriteJsonAsync(stream, Status.BadRequest, Error(400, "invalid verify payload"), cancellationToken);
            return;
        }

        var expectedBytes = await ComputeMd5BytesAsync(file.Path, cancellationToken);
        var expectedHex = Convert.ToHexString(expectedBytes).ToLowerInvariant();
        var verified = MiDropUtil.DigestMatches(provided, expectedBytes, expectedHex);
        var payload = new JsonObject
        {
            ["status"] = verified ? 0 : 1,
            ["data"] = new JsonObject
            {
                ["code"] = verified ? 0 : 4,
                ["reason"] = verified ? string.Empty : "md5 verfiy failed",
            },
        };
        await WriteJsonAsync(stream, Status.Ok, payload.ToJsonString(), cancellationToken);
    }

    private TaskEntry? ResolveTask(
        IReadOnlyDictionary<string, string> query,
        out string? error,
        out string status)
    {
        error = null;
        status = Status.Ok;
        if (!query.TryGetValue("user", out var user) || !query.TryGetValue("task", out var task) ||
            string.IsNullOrEmpty(user) || string.IsNullOrEmpty(task))
        {
            error = "user or task is empty!";
            status = Status.BadRequest;
            return null;
        }

        if (_tasks.TryGetValue(Key(user, task), out var entry))
        {
            return entry;
        }

        error = "file information not found by this user id!";
        status = Status.NotFound;
        return null;
    }

    private static int StatusToCode(string status)
        => status.StartsWith("400", StringComparison.Ordinal) ? 400 : 404;

    private static string Error(int code, string reason)
        => new JsonObject { ["status"] = code, ["reason"] = reason }.ToJsonString();

    private static async Task WriteJsonAsync(
        Stream stream,
        string status,
        string json,
        CancellationToken cancellationToken)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var headers = new Dictionary<string, string>
        {
            ["Content-Type"] = "application/json; charset=utf-8",
            ["Content-Length"] = body.Length.ToString(CultureInfo.InvariantCulture),
        };
        await WriteHeadersAsync(stream, status, headers, cancellationToken);
        await stream.WriteAsync(body, cancellationToken);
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
        foreach (var pair in headers)
        {
            builder.Append(pair.Key).Append(": ").Append(pair.Value).Append("\r\n");
        }

        builder.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(builder.ToString()), cancellationToken);
    }

    private static async Task<Request?> ReadRequestAsync(Stream stream, CancellationToken cancellationToken)
    {
        var headerBlock = await ReadHeaderBlockAsync(stream, cancellationToken);
        if (headerBlock is null)
        {
            return null;
        }

        var lines = headerBlock.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
        {
            return null;
        }

        var parts = lines[0].Split(' ', 3);
        if (parts.Length < 2)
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

        var target = parts[1];
        var question = target.IndexOf('?');
        var path = question < 0 ? target : target[..question];
        var body = await ReadBodyAsync(stream, headers, cancellationToken);
        return new Request(parts[0].ToUpperInvariant(), path, target, headers, body);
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
        // 有些 HTTP 客户端 POST 前会等 100-continue，不回就会一直挂到超时。
        if (headers.TryGetValue("Expect", out var expect) &&
            expect.Contains("100-continue", StringComparison.OrdinalIgnoreCase))
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"), cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }

        if (!headers.TryGetValue("Content-Length", out var rawLength) ||
            !int.TryParse(rawLength, NumberStyles.Integer, CultureInfo.InvariantCulture, out var length) ||
            length <= 0)
        {
            return [];
        }

        var body = new byte[length];
        var offset = 0;
        while (offset < length)
        {
            var read = await stream.ReadAsync(body.AsMemory(offset, length - offset), cancellationToken);
            if (read == 0)
            {
                break;
            }

            offset += read;
        }

        return offset == length ? body : body[..offset];
    }

    private static Dictionary<string, string> ParseQuery(string target)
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

    private static string Key(string user, string taskId) => $"{user}\u001f{taskId}";

    private static async Task<byte[]> ComputeMd5BytesAsync(string path, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            hash.AppendData(buffer, 0, read);
        }

        return hash.GetHashAndReset();
    }

    private static async Task<string> ComputeMd5HexAsync(string path, CancellationToken cancellationToken)
        => Convert.ToHexString(await ComputeMd5BytesAsync(path, cancellationToken)).ToLowerInvariant();

    private static X509Certificate2 CreateCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=MiDrop", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, critical: false));
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, critical: false));
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pkcs12), password: null);
    }
}

/// <summary>接收端：按 MiDrop 契约从发送端拉取整个任务。</summary>
public static class MiDropPuller
{
    public static async Task PullAsync(
        string host,
        int port,
        string user,
        string taskId,
        string destinationDirectory)
    {
        Directory.CreateDirectory(destinationDirectory);

        using var handler = new HttpClientHandler
        {
            // MiDrop 是内嵌自签证书，接收端不做系统信任链校验。
            ServerCertificateCustomValidationCallback =
                HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(30) };

        var baseUri = new Uri($"https://{host}:{port}/");
        var query = $"user={Uri.EscapeDataString(user)}&task={Uri.EscapeDataString(taskId)}";

        var info = JsonNode.Parse(await http.GetStringAsync(new Uri(baseUri, $"api/1.0/fileinfo?{query}")))
                   ?? throw new InvalidDataException("fileinfo 无响应内容");
        var files = info["data"]?["files"]?.AsArray()
                    ?? throw new InvalidDataException("fileinfo 缺少 data.files");

        foreach (var node in files)
        {
            var id = node?["id"]?.ToString() ?? throw new InvalidDataException("fileinfo 缺少 id");
            var name = node!["srcname"]?.ToString() ?? id;
            var expectedSize = node["size"]?.GetValue<long>() ?? 0;
            var expectedMd5 = node["md5"]?.ToString() ?? string.Empty;
            var destination = Path.Combine(destinationDirectory, MiDropUtil.SanitizeFileName(name));

            using var response = await http.GetAsync(
                new Uri(baseUri, $"api/1.0/file?id={Uri.EscapeDataString(id)}&{query}"),
                HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            await using (var source = await response.Content.ReadAsStreamAsync())
            await using (var target = new FileStream(
                destination, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            {
                var buffer = new byte[64 * 1024];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(buffer)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read));
                    hash.AppendData(buffer, 0, read);
                    total += read;
                    Console.WriteLine($"  接收中 {name}：{total}/{expectedSize} 字节");
                }
            }

            var digest = hash.GetHashAndReset();
            var actualHex = Convert.ToHexString(digest).ToLowerInvariant();
            var actualSize = new FileInfo(destination).Length;
            if (expectedSize > 0 && actualSize != expectedSize)
            {
                throw new InvalidDataException($"{name} 大小不符：期望 {expectedSize}，实际 {actualSize}");
            }

            if (!string.IsNullOrEmpty(expectedMd5) && !MiDropUtil.DigestMatches(expectedMd5, digest, actualHex))
            {
                throw new InvalidDataException($"{name} MD5 不符：期望 {expectedMd5}，实际 {actualHex}");
            }

            var verifyBody = new JsonObject
            {
                ["id"] = id,
                ["md5"] = string.IsNullOrEmpty(expectedMd5) ? actualHex : expectedMd5,
            };
            using var verify = await http.PostAsync(
                new Uri(baseUri, $"api/1.0/fileverify?{query}"),
                new StringContent(verifyBody.ToJsonString(), Encoding.UTF8, "application/json"));
            verify.EnsureSuccessStatusCode();
            Console.WriteLine($"  已校验 {name}");
        }

        using var complete = await http.PostAsync(
            new Uri(baseUri, $"api/1.0/taskcomplete?{query}"),
            new StringContent("""{"nexttaskid":0,"nexttaskfilecnt":0}""", Encoding.UTF8, "application/json"));
        complete.EnsureSuccessStatusCode();
        Console.WriteLine($"任务 {taskId} 完成");
    }
}

internal static class MiDropUtil
{
    /// <summary>对端回传的摘要可能是十六进制，也可能是 Base64（Content-MD5 风格），两种都认。</summary>
    public static bool DigestMatches(string provided, byte[] expectedBytes, string actualHex)
    {
        var value = provided.Trim();
        if (string.Equals(value, actualHex, StringComparison.OrdinalIgnoreCase))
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

    /// <summary>接收端文件名净化：替换 Windows 非法字符、去掉结尾点、限制长度、规避保留名。</summary>
    public static string SanitizeFileName(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            builder.Append(ch < 32 || "<>:\"/\\|?*".Contains(ch) ? '_' : ch);
        }

        var cleaned = builder.ToString().Trim().TrimEnd('.');
        if (cleaned.Length == 0)
        {
            return "file";
        }

        const int maxLength = 200;
        if (cleaned.Length > maxLength)
        {
            var extension = Path.GetExtension(cleaned);
            var keep = Math.Max(1, maxLength - extension.Length);
            cleaned = cleaned[..keep] + extension;
        }

        var stem = Path.GetFileNameWithoutExtension(cleaned).ToUpperInvariant();
        var reserved = stem is "CON" or "PRN" or "AUX" or "NUL" ||
                       (stem.Length == 4 &&
                        (stem.StartsWith("COM", StringComparison.Ordinal) ||
                         stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                        stem[3] is >= '1' and <= '9');
        return reserved ? "_" + cleaned : cleaned;
    }
}
