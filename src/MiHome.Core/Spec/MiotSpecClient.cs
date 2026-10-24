using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Cloud.Models;
using MiHome.Json;

namespace MiHome.Spec;

/// <summary>
/// MIoT-Spec 规格获取器：从 <c>miot-spec.org</c> 拉取并做本地缓存。
/// </summary>
public sealed class MiotSpecClient
{
    /// <summary>官方规格实例接口。</summary>
    public const string DefaultInstanceUrl = "https://miot-spec.org/miot-spec-v2/instance";

    private const string CacheFormat = "mihome-net/miot-spec";
    private const int CacheVersion = 2;

    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(30) };

    private readonly HttpClient _http;

    /// <summary>创建规格客户端。</summary>
    /// <param name="cacheDirectory">缓存目录；为 <c>null</c> 时使用默认目录。</param>
    /// <param name="httpClient">外部 HttpClient，可为 <c>null</c>。</param>
    /// <param name="instanceUrl">规格接口地址，一般无需修改。</param>
    public MiotSpecClient(string? cacheDirectory = null, HttpClient? httpClient = null, string? instanceUrl = null)
    {
        CacheDirectory = string.IsNullOrWhiteSpace(cacheDirectory) ? DefaultCacheDirectory : cacheDirectory!;
        InstanceUrl = string.IsNullOrWhiteSpace(instanceUrl) ? DefaultInstanceUrl : instanceUrl!;
        _http = httpClient ?? SharedHttp;
    }

    /// <summary>默认缓存目录。</summary>
    public static string DefaultCacheDirectory => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "mihome", "miot-spec-cache")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "mihome", "miot-spec-cache");

    /// <summary>缓存目录。</summary>
    public string CacheDirectory { get; }

    /// <summary>规格接口地址。</summary>
    public string InstanceUrl { get; }

    /// <summary>按设备信息取规格。</summary>
    public Task<MiotSpec> GetAsync(DeviceInfo device, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        var specType = device.EffectiveSpecType;
        if (string.IsNullOrWhiteSpace(specType))
        {
            throw new MiotSpecException(string.Empty, $"设备 {device.Name}（{device.Did}）未返回 spec_type，无法加载 MIoT-Spec");
        }

        return GetAsync(specType!, cancellationToken);
    }

    /// <summary>按规格 URN 取规格（优先读缓存）。</summary>
    public async Task<MiotSpec> GetAsync(string specType, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(specType))
        {
            throw new MiotSpecException(specType ?? string.Empty, "spec_type 不能为空");
        }

        var cacheFile = Path.Combine(CacheDirectory, SafeFileName(specType) + ".json");

        if (await TryLoadCacheAsync(cacheFile, cancellationToken).ConfigureAwait(false) is { } cached)
        {
            return cached;
        }

        var url = $"{InstanceUrl}?type={Uri.EscapeDataString(specType)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", "MiHome.NET/0.1");

        string text;
        using (var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false))
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new MiotSpecException(specType, $"HTTP {(int)response.StatusCode}");
            }

            text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            throw new MiotSpecException(specType, "响应不是合法 JSON");
        }

        if (node is not JsonObject instance || instance["services"] is not JsonArray)
        {
            throw new MiotSpecException(specType, "响应缺少 services 字段");
        }

        var spec = MiotSpec.Parse(instance);
        await SaveCacheAsync(cacheFile, specType, instance, cancellationToken).ConfigureAwait(false);
        return spec;
    }

    /// <summary>清空缓存目录中的规格文件。</summary>
    public void ClearCache()
    {
        if (!Directory.Exists(CacheDirectory))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(CacheDirectory, "*.json"))
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // 忽略被占用的文件
            }
        }
    }

    private static async Task<MiotSpec?> TryLoadCacheAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            if (JsonNode.Parse(text) is not JsonObject envelope)
            {
                return null;
            }

            if (envelope["format"]?.GetValue<string>() != CacheFormat
                || (envelope["version"]?.GetValue<int>() ?? 0) < CacheVersion
                || envelope["instance"] is not JsonObject instance)
            {
                return null;
            }

            return MiotSpec.Parse(instance);
        }
        catch (Exception ex) when (ex is JsonException or IOException or MiotSpecException)
        {
            return null;
        }
    }

    private static async Task SaveCacheAsync(string path, string specType, JsonObject instance, CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var envelope = new JsonObject
            {
                ["format"] = CacheFormat,
                ["version"] = CacheVersion,
                ["spec_type"] = specType,
                ["fetched_at"] = DateTimeOffset.UtcNow.ToString("O"),
                ["instance"] = instance.DeepClone(),
            };

            await File.WriteAllTextAsync(path, envelope.ToJsonString(JsonDefaults.Pretty), cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // 缓存写入失败不影响主流程
        }
    }

    private static string SafeFileName(string specType)
        => specType.Replace(':', '_').Replace('/', '_').Replace('\\', '_');
}
