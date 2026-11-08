using System.Collections.Concurrent;
using System.Text.Json;
using MiHome.Cloud;

namespace MiHome.Desktop.Services;

/// <summary>
/// 设备图标缓存：<c>model → 图标 CDN 地址</c>（磁盘 JSON）→ <c>icons/&lt;model&gt;.png</c>（磁盘图片）。
/// </summary>
/// <remarks>
/// <para>地址来自米家 <c>/v2/productconfig/get_icon</c> 的 302 <c>Location</c>，CDN 上的 Expires 到 9999 年，
/// 所以拿到一次就长期有效，只对缓存里没有的型号增量拉取。</para>
/// <para>任何失败都只影响图标本身：返回 <c>null</c> 让卡片回退到占位图形，绝不打断设备列表加载。</para>
/// </remarks>
public sealed class DeviceIconService
{
    private const int CacheVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly MijiaApiClient _api;
    private readonly ConcurrentDictionary<string, string> _urls = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task<string?>> _inflight = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failed = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <summary>创建图标服务并载入磁盘上的地址缓存。</summary>
    public DeviceIconService(MijiaApiClient api)
    {
        _api = api;
        UrlCachePath = Path.Combine(SettingsStore.DataDirectory, "device-icons.json");
        IconDirectory = Path.Combine(SettingsStore.DataDirectory, "icons");
        LoadUrls();
    }

    /// <summary>地址缓存文件路径（<c>%LOCALAPPDATA%\MiHome.NET\device-icons.json</c>）。</summary>
    public string UrlCachePath { get; }

    /// <summary>图标图片目录（<c>%LOCALAPPDATA%\MiHome.NET\icons</c>）。</summary>
    public string IconDirectory { get; }

    /// <summary>
    /// 取某个型号的本地图标路径：已缓存直接返回，否则先换 CDN 地址再下载。
    /// 失败返回 <c>null</c>，本次会话内该型号不再重试（避免每轮刷新都打接口）。
    /// </summary>
    public async Task<string?> EnsureAsync(string? model, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            return null;
        }

        var cached = FindCached(model);
        if (cached is not null)
        {
            return cached;
        }

        lock (_gate)
        {
            if (_failed.Contains(model))
            {
                return null;
            }
        }

        // 同一型号并发请求只跑一次
        var task = _inflight.GetOrAdd(model, key => FetchAsync(key, cancellationToken));
        try
        {
            return await task.ConfigureAwait(false);
        }
        finally
        {
            _inflight.TryRemove(model, out _);
        }
    }

    private async Task<string?> FetchAsync(string model, CancellationToken cancellationToken)
    {
        try
        {
            if (!_urls.TryGetValue(model, out var url) || string.IsNullOrWhiteSpace(url))
            {
                url = await _api.GetDeviceIconUrlAsync(model, cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(url))
                {
                    MarkFailed(model);
                    return null;
                }

                _urls[model] = url;
                SaveUrls();
            }

            var path = await _api
                .DownloadDeviceIconAsync(model, url, IconDirectory, cancellationToken)
                .ConfigureAwait(false);

            if (path is null)
            {
                // 地址可能过期：丢掉这条映射，下次启动重新换一次
                _urls.TryRemove(model, out _);
                SaveUrls();
                MarkFailed(model);
            }

            return path;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException
                                       or InvalidOperationException or MiHome.MiHomeException)
        {
            MarkFailed(model);
            AppLog.Warn($"设备图标获取失败（{model}）：{ex.Message}");
            return null;
        }
    }

    private string? FindCached(string model)
    {
        if (!Directory.Exists(IconDirectory))
        {
            return null;
        }

        try
        {
            var prefix = SafeName(model);
            return Directory.EnumerateFiles(IconDirectory, prefix + ".*")
                .FirstOrDefault(path => new FileInfo(path).Length > 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void MarkFailed(string model)
    {
        lock (_gate)
        {
            _failed.Add(model);
        }
    }

    private void LoadUrls()
    {
        try
        {
            if (!File.Exists(UrlCachePath))
            {
                return;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(UrlCachePath));
            if (!document.RootElement.TryGetProperty("version", out var version)
                || version.GetInt32() != CacheVersion
                || !document.RootElement.TryGetProperty("icons", out var icons)
                || icons.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (var entry in icons.EnumerateObject())
            {
                if (entry.Value.GetString() is { Length: > 0 } url)
                {
                    _urls[entry.Name] = url;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            // 缓存坏了就当没有，下一次成功拉取会覆盖
        }
    }

    private void SaveUrls()
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(SettingsStore.DataDirectory);
                var payload = new
                {
                    version = CacheVersion,
                    icons = new SortedDictionary<string, string>(_urls, StringComparer.Ordinal),
                };

                var json = JsonSerializer.Serialize(payload, JsonOptions);
                var temp = UrlCachePath + ".tmp";
                File.WriteAllText(temp, json);
                File.Move(temp, UrlCachePath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 写不进缓存不影响本次会话使用
            }
        }
    }

    /// <summary>型号 → 安全文件名（型号里可能有 <c>/</c>、<c>:</c> 这类字符）。</summary>
    private static string SafeName(string model)
        => new(model.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_').ToArray());
}
