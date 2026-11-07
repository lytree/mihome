using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MiHome.Interconnect.MiDrop;

/// <summary>
/// MiDrop 数据面客户端：电脑作为接收端时，向对端的 HTTPS 服务（TCP 10000）拉取
/// <c>fileinfo</c> / <c>file</c>，回传 <c>fileverify</c> / <c>taskcomplete</c> / <c>report</c>，
/// 并读取 <c>clipdata</c> / <c>thumbnail</c>。支持整任务下载与任务级取消。
/// </summary>
public sealed class MiDropHttpClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<string, byte> _cancelled = new(StringComparer.Ordinal);

    public MiDropHttpClient(string host, int port = MiDropHttpProtocol.Port, HttpClient? httpClient = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        BaseUri = new Uri($"https://{host}:{port}/", UriKind.Absolute);
        _http = httpClient ?? CreateHttpClient();
    }

    public Uri BaseUri { get; }

    /// <summary>取消该用户下正在进行的任务（对齐原生 <c>cancel_client_task</c>）。</summary>
    public void CancelTask(string user, string taskId) => _cancelled[Key(user, taskId)] = 0;

    /// <summary>清除取消标记，允许同一任务重试。</summary>
    public void ClearCancellation(string user, string taskId) => _cancelled.TryRemove(Key(user, taskId), out _);

    /// <summary>
    /// 完整接收一个任务：列文件 → 逐个下载 → 回传校验 → 标记完成。
    /// 文件名按 Windows 规则净化，并支持目录内相对路径。
    /// </summary>
    public async Task<IReadOnlyList<MiDropDownloadResult>> DownloadAllAsync(
        string user,
        string taskId,
        string deviceId,
        string destinationDirectory,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        ClearCancellation(user, taskId);
        Directory.CreateDirectory(destinationDirectory);

        var files = await GetFileInfoAsync(user, taskId, deviceId, cancellationToken);
        var results = new List<MiDropDownloadResult>(files.Count);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfCancelled(user, taskId);

            var destination = Path.Combine(destinationDirectory, SanitizeRelativePath(file.Name));
            var result = await DownloadFileAsync(user, taskId, file, destination, progress, cancellationToken);
            // 回传对端在 fileinfo 里给出的原始摘要（可能是十六进制，也可能是 Base64），
            // 避免自己换算成小写十六进制后与对端的校验规则不一致。
            var verifyDigest = string.IsNullOrEmpty(file.Md5) ? result.Md5 : file.Md5;
            var verified = await VerifyAsync(user, taskId, file.Id, verifyDigest, cancellationToken);
            if (!verified.Verified)
            {
                throw new InvalidDataException($"MiDrop 服务端校验失败：{file.Name}（{verified.Reason}）");
            }

            results.Add(result);
        }

        await CompleteAsync(user, taskId, cancellationToken: cancellationToken);
        return results;
    }

    /// <summary>读取缩略图（<c>GET /api/1.0/thumbnail?user=&amp;id=</c>）。</summary>
    public async Task<byte[]> GetThumbnailAsync(
        string user,
        string id,
        CancellationToken cancellationToken = default)
    {
        var uri = BuildUri(MiDropHttpProtocol.ThumbnailPath, ("user", user), ("id", id));
        using var response = await _http.GetAsync(uri, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException($"MiDrop 缩略图获取失败：{response.StatusCode} {error}");
        }

        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    /// <summary>读取剪贴板内容（<c>GET /api/1.0/clipdata?user=&amp;format=json</c>）。</summary>
    public async Task<MiDropClipData> GetClipDataAsync(
        string user,
        string format = "json",
        CancellationToken cancellationToken = default)
    {
        var uri = BuildUri(MiDropHttpProtocol.ClipDataPath, ("user", user), ("format", format));
        using var response = await _http.GetAsync(uri, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsureSuccess(response, body);
        return MiDropHttpProtocol.ParseClipData(body)
               ?? throw new InvalidDataException("MiDrop clipdata 响应格式无效。");
    }

    public async Task<IReadOnlyList<MiDropHttpFileInfo>> GetFileInfoAsync(
        string user,
        string taskId,
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        ThrowIfCancelled(user, taskId);
        var uri = BuildUri(
            MiDropHttpProtocol.FileInfoPath,
            ("user", user),
            ("task", taskId),
            ("deviceId", deviceId));
        using var response = await _http.GetAsync(uri, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsureSuccess(response, body);
        var root = ParseObject(body);
        if ((ReadInt(root, "status") ?? 0) == 8)
        {
            throw new OperationCanceledException($"MiDrop 服务端已取消任务：{user}/{taskId}");
        }

        return ParseFiles(root);
    }

    public async Task<MiDropDownloadResult> DownloadFileAsync(
        string user,
        string taskId,
        MiDropHttpFileInfo file,
        string destinationPath,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfCancelled(user, taskId);
        var uri = BuildUri(
            MiDropHttpProtocol.FilePath,
            ("id", file.Id),
            ("user", user),
            ("task", taskId));
        var temporaryPath = destinationPath + ".part";
        using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.PartialContent))
        {
            var error = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException($"MiDrop 文件下载失败：{response.StatusCode} {error}");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath) ?? ".");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        try
        {
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var target = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            {
                var buffer = new byte[64 * 1024];
                long total = 0;
                while (true)
                {
                    var read = await source.ReadAsync(buffer, cancellationToken);
                    if (read == 0)
                    {
                        break;
                    }

                    ThrowIfCancelled(user, taskId);
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    hash.AppendData(buffer, 0, read);
                    total += read;
                    progress?.Report(total);
                }
            }

            var digest = hash.GetHashAndReset();
            var md5 = Convert.ToHexString(digest).ToLowerInvariant();
            var verified = string.IsNullOrEmpty(file.Md5) || IsDigestMatch(md5, digest, file.Md5);
            if (!verified)
            {
                File.Delete(temporaryPath);
                throw new InvalidDataException($"MiDrop 文件校验失败：期望 {file.Md5}，实际 {md5}。");
            }

            File.Move(temporaryPath, destinationPath, overwrite: true);
            var size = new FileInfo(destinationPath).Length;
            return new MiDropDownloadResult(file.Id, destinationPath, size, md5, verified);
        }
        catch (IOException exception) when (exception.HResult == unchecked((int)0x80070070))
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }

            throw new IOException($"磁盘空间不足，无法写入 {destinationPath}。", exception);
        }
        catch
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }

            throw;
        }
    }

    public async Task<MiDropVerifyResult> VerifyAsync(
        string user,
        string taskId,
        string fileId,
        string md5,
        CancellationToken cancellationToken = default)
    {
        ThrowIfCancelled(user, taskId);
        var uri = BuildUri(MiDropHttpProtocol.FileVerifyPath, ("user", user), ("task", taskId));
        var payload = new JsonObject { ["id"] = fileId, ["md5"] = md5 };
        using var response = await _http.PostAsync(uri, JsonContent(payload), cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsureSuccess(response, body);
        var root = ParseObject(body);
        var status = ReadInt(root, "status") ?? -1;
        var code = ReadInt(root, "code") ?? status;
        var reason = ReadString(root, "reason") ?? string.Empty;
        return new MiDropVerifyResult(status == 0 && code == 0, code, reason);
    }

    public async Task CompleteAsync(
        string user,
        string taskId,
        int nextTaskId = 0,
        int nextTaskFileCount = 0,
        CancellationToken cancellationToken = default)
    {
        ThrowIfCancelled(user, taskId);
        var uri = BuildUri(MiDropHttpProtocol.TaskCompletePath, ("user", user), ("task", taskId));
        var payload = new JsonObject
        {
            ["nexttaskid"] = nextTaskId,
            ["nexttaskfilecnt"] = nextTaskFileCount,
        };
        using var response = await _http.PostAsync(uri, JsonContent(payload), cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsureSuccess(response, body);
    }

    public async Task ReportAsync(
        string user,
        string taskId,
        string fileId,
        long total,
        long current,
        string action,
        CancellationToken cancellationToken = default)
    {
        ThrowIfCancelled(user, taskId);
        var uri = BuildUri(MiDropHttpProtocol.ReportPath, ("user", user), ("task", taskId));
        var payload = new JsonObject
        {
            ["id"] = fileId,
            ["total"] = total,
            ["cur"] = current,
            ["action"] = action,
        };
        using var response = await _http.PostAsync(uri, JsonContent(payload), cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsureSuccess(response, body);
    }

    public void Dispose() => _http.Dispose();

    /// <summary>
    /// 接收端文件名净化：替换 Windows 非法字符与控制字符、去掉结尾点、限制长度、
    /// 规避 <c>CON</c>/<c>NUL</c>/<c>COM1</c> 等保留名。空名回退为 <c>file</c>。
    /// </summary>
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

        return IsReservedName(cleaned) ? "_" + cleaned : cleaned;
    }

    /// <summary>净化相对路径：按 <c>/</c> 或 <c>\</c> 分段，丢弃 <c>.</c> / <c>..</c>。</summary>
    public static string SanitizeRelativePath(string name)
    {
        var parts = name
            .Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)
            .Where(part => part is not ("." or ".."))
            .Select(SanitizeFileName)
            .ToArray();
        return parts.Length == 0 ? "file" : Path.Combine(parts);
    }

    private static bool IsReservedName(string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name).ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" ||
               (stem.Length == 4 &&
                (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                stem[3] is >= '1' and <= '9');
    }

    private static string Key(string user, string taskId) => $"{user}\u001f{taskId}";

    private void ThrowIfCancelled(string user, string taskId)
    {
        if (_cancelled.ContainsKey(Key(user, taskId)))
        {
            throw new OperationCanceledException($"MiDrop 任务已取消：{user}/{taskId}");
        }
    }

    private Uri BuildUri(string path, params (string Key, string Value)[] query)
    {
        var builder = new UriBuilder(BaseUri);
        builder.Path = path.TrimStart('/');
        builder.Query = string.Join(
            "&",
            query.Select(pair =>
                $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
        return builder.Uri;
    }

    private static HttpContent JsonContent(JsonNode payload) =>
        new StringContent(payload.ToJsonString(), System.Text.Encoding.UTF8, "application/json");

    /// <summary>对端给的摘要可能是十六进制，也可能是 <c>Content-MD5</c> 风格的 Base64，两种都认。</summary>
    private static bool IsDigestMatch(string hex, byte[] digest, string provided)
    {
        var value = provided.Trim();
        if (string.Equals(value, hex, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            var decoded = Convert.FromBase64String(value);
            return decoded.Length == digest.Length && CryptographicOperations.FixedTimeEquals(decoded, digest);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            // MiDrop 使用内嵌自签名证书（C=CN/O=Mi），无法用系统信任链校验。
            ServerCertificateCustomValidationCallback = static (_, _, _, _) => true,
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(30) };
    }

    private static IReadOnlyList<MiDropHttpFileInfo> ParseFiles(JsonObject? root)
    {
        var data = root?["data"];
        JsonArray? files = data as JsonArray;
        files ??= data?["files"] as JsonArray;
        files ??= root?["files"] as JsonArray;

        var result = new List<MiDropHttpFileInfo>();
        if (files is not null)
        {
            foreach (var item in files)
            {
                if (item is JsonObject file)
                {
                    result.Add(ParseFile(file));
                }
            }

            return result;
        }

        if (data is JsonObject single && single["id"] is not null)
        {
            result.Add(ParseFile(single));
        }

        return result;
    }

    private static MiDropHttpFileInfo ParseFile(JsonObject file)
    {
        var id = NodeToString(file["id"]) ?? throw new InvalidDataException("fileinfo 缺少 id。");
        var name = NodeToString(file["srcname"]) ?? NodeToString(file["name"]) ?? id;
        var size = ReadLong(file, "size") ?? 0;
        var md5 = NodeToString(file["md5"]) ?? string.Empty;
        return new MiDropHttpFileInfo(id, name, size, md5);
    }

    private static JsonObject? ParseObject(string body)
    {
        try
        {
            return JsonNode.Parse(body) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? NodeToString(JsonNode? node) => node switch
    {
        null => null,
        JsonValue value => value.ToString(),
        _ => node.ToJsonString(),
    };

    private static int? ReadInt(JsonNode? node, string name)
    {
        var value = node?[name] ?? node?["data"]?[name];
        return value is null
            ? null
            : int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }

    private static long? ReadLong(JsonNode? node, string name)
    {
        var value = node?[name] ?? node?["data"]?[name];
        return value is null
            ? null
            : long.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }

    private static string? ReadString(JsonNode? node, string name) =>
        NodeToString(node?[name] ?? node?["data"]?[name]);

    private static void EnsureSuccess(HttpResponseMessage response, string body)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        throw new HttpRequestException($"MiDrop 请求失败：{response.StatusCode} {body}");
    }
}
