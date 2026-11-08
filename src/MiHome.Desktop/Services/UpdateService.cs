using System.Globalization;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MiHome.Desktop.Services;

/// <summary>一次版本检查的结果。</summary>
public sealed class UpdateCheckResult
{
    /// <summary>当前程序版本。</summary>
    public required string CurrentVersion { get; init; }

    /// <summary>远端最新版本（去掉前缀 <c>v</c>）。</summary>
    public required string LatestVersion { get; init; }

    /// <summary>远端是否有更新的版本。</summary>
    public bool HasUpdate { get; init; }

    /// <summary>Release 页面地址。</summary>
    public string? ReleaseUrl { get; init; }

    /// <summary>Release 说明。</summary>
    public string? Notes { get; init; }

    /// <summary>检查失败时的原因；成功时为空。</summary>
    public string? Error { get; init; }
}

/// <summary>
/// GitHub Releases 版本检测：只读 <c>releases/latest</c> 的 JSON，不依赖任何第三方库。
/// </summary>
public static class UpdateService
{
    private const string LatestReleaseUrl = "https://api.github.com/repos/lytree/mihome/releases/latest";

    private static readonly HttpClient Client = CreateClient();

    /// <summary>当前程序集版本（例如 <c>0.3.0</c>）。</summary>
    public static string CurrentVersion
    {
        get
        {
            var assembly = Assembly.GetExecutingAssembly();
            var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(informational))
            {
                // SourceLink 会把版本写成 0.3.0+<commit>，只取版本段
                var plus = informational!.IndexOf('+');
                return plus >= 0 ? informational[..plus] : informational;
            }

            var version = assembly.GetName().Version;
            return version is null
                ? "0.0.0"
                : $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    /// <summary>检查是否有新版本。网络或 JSON 出错时返回带 <see cref="UpdateCheckResult.Error"/> 的结果，不抛异常。</summary>
    public static async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        var current = CurrentVersion;

        try
        {
            using var response = await Client.GetAsync(LatestReleaseUrl, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Failed(current, $"GitHub 返回 HTTP {(int)response.StatusCode}");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = document.RootElement;

            if (GetString(root, "draft") is "true")
            {
                return Failed(current, "最新 Release 仍是草稿");
            }

            var tag = GetString(root, "tag_name") ?? string.Empty;
            var latest = NormalizeVersion(tag);
            if (latest.Length == 0)
            {
                return Failed(current, "Release 里没有可识别的版本号");
            }

            return new UpdateCheckResult
            {
                CurrentVersion = current,
                LatestVersion = latest,
                HasUpdate = IsNewer(latest, current),
                ReleaseUrl = GetString(root, "html_url"),
                Notes = TrimNotes(GetString(root, "body")),
            };
        }
        catch (OperationCanceledException)
        {
            return Failed(current, "检查超时");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or InvalidOperationException)
        {
            return Failed(current, ex.Message);
        }
    }

    /// <summary>打开 Release 页面。</summary>
    public static bool OpenReleasePage(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url)
            {
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>把 <c>v1.2.3-rc.1</c> 这样的 tag 收敛成可比较的版本段。</summary>
    public static string NormalizeVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return string.Empty;
        }

        var match = Regex.Match(tag.Trim(), @"^[vV]?([0-9]+(\.[0-9]+){0,2})");
        return match.Success ? match.Groups[1].Value : string.Empty;
    }

    /// <summary>远端版本是否高于当前版本。</summary>
    public static bool IsNewer(string latest, string current)
    {
        return Parse(latest) > Parse(current);
    }

    private static Version Parse(string value)
    {
        if (Version.TryParse(value, out var version))
        {
            return version;
        }

        var first = value.Split('.')[0];
        return int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out var major)
            ? new Version(major, 0, 0)
            : new Version(0, 0, 0);
    }

    private static UpdateCheckResult Failed(string current, string error) => new()
    {
        CurrentVersion = current,
        LatestVersion = current,
        Error = error,
    };

    private static string? GetString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Null => null,
            _ => value.ToString(),
        };
    }

    private static string? TrimNotes(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
        {
            return null;
        }

        var text = notes!.Trim();
        return text.Length <= 400 ? text : text[..400] + "…";
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"MiHome.Desktop/{CurrentVersion}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
