using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MiHome.Interconnect.MiDrop;

/// <summary>
/// MiDrop 数据面客户端：电脑作为接收端时，向对端的 HTTPS 服务（TCP 10000）拉取
/// <c>fileinfo</c> / <c>file</c>，并回传 <c>fileverify</c> / <c>taskcomplete</c> / <c>report</c>。
/// </summary>
public sealed class MiDropHttpClient : IDisposable
{
    private readonly HttpClient _http;

    public MiDropHttpClient(string host, int port = MiDropHttpProtocol.Port, HttpClient? httpClient = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        BaseUri = new Uri($"https://{host}:{port}/", UriKind.Absolute);
        _http = httpClient ?? CreateHttpClient();
    }

    public Uri BaseUri { get; }

    public async Task<IReadOnlyList<MiDropHttpFileInfo>> GetFileInfoAsync(
        string user,
        string taskId,
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        var uri = BuildUri(
            MiDropHttpProtocol.FileInfoPath,
            ("user", user),
            ("task", taskId),
            ("deviceId", deviceId));
        using var response = await _http.GetAsync(uri, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsureSuccess(response, body);
        return ParseFiles(body);
    }

    public async Task<MiDropDownloadResult> DownloadFileAsync(
        string user,
        string taskId,
        MiDropHttpFileInfo file,
        string destinationPath,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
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

                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    hash.AppendData(buffer, 0, read);
                    total += read;
                    progress?.Report(total);
                }
            }

            var md5 = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            var verified = string.IsNullOrEmpty(file.Md5) ||
                           string.Equals(md5, file.Md5, StringComparison.OrdinalIgnoreCase);
            if (!verified)
            {
                File.Delete(temporaryPath);
                throw new InvalidDataException($"MiDrop 文件校验失败：期望 {file.Md5}，实际 {md5}。");
            }

            File.Move(temporaryPath, destinationPath, overwrite: true);
            var size = new FileInfo(destinationPath).Length;
            return new MiDropDownloadResult(file.Id, destinationPath, size, md5, verified);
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

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            // MiDrop 使用内嵌自签名证书（C=CN/O=Mi），无法用系统信任链校验。
            ServerCertificateCustomValidationCallback = static (_, _, _, _) => true,
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(30) };
    }

    private static IReadOnlyList<MiDropHttpFileInfo> ParseFiles(string body)
    {
        var root = ParseObject(body);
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
