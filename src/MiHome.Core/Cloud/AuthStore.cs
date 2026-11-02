using System.Text.Json;
using MiHome.Json;

namespace MiHome.Cloud;

/// <summary>
/// 登录凭据的本地持久化。
/// </summary>
public sealed class AuthStore
{
    /// <summary>默认凭据路径：Windows 为 <c>%APPDATA%\mihome\auth.json</c>，其他平台为 <c>~/.config/mihome/auth.json</c>。</summary>
    public static string DefaultPath => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "mihome", "auth.json")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "mihome", "auth.json");

    /// <summary>
    /// 创建凭据存储。传入目录时自动使用其中的 <c>auth.json</c>。
    /// </summary>
    public AuthStore(string? path = null)
    {
        var target = string.IsNullOrWhiteSpace(path) ? DefaultPath : path!;
        if (System.IO.Directory.Exists(target))
        {
            target = Path.Combine(target, "auth.json");
        }

        FilePath = Path.GetFullPath(target);
    }

    /// <summary>凭据文件绝对路径。</summary>
    public string FilePath { get; }

    /// <summary>凭据所在目录。</summary>
    public string DirectoryPath => Path.GetDirectoryName(FilePath) ?? ".";

    /// <summary>凭据文件是否存在。</summary>
    public bool Exists => File.Exists(FilePath);

    /// <summary>读取凭据；文件不存在或内容损坏时返回 <c>null</c>。</summary>
    public MiAuthData? Load()
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        try
        {
            var text = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<MiAuthData>(text, JsonDefaults.Model);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>写入凭据（缩进格式、保留中文）。</summary>
    public void Save(MiAuthData auth)
    {
        ArgumentNullException.ThrowIfNull(auth);

        Directory.CreateDirectory(DirectoryPath);
        auth.SaveTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // 扩展字典里若残留与强类型字段同名的键，序列化会写出重复键，读回来就串了
        auth.NormalizeExtras();

        var text = JsonSerializer.Serialize(auth, JsonDefaults.Pretty);
        File.WriteAllText(FilePath, text);
    }

    /// <summary>删除凭据文件。</summary>
    public void Delete()
    {
        if (File.Exists(FilePath))
        {
            File.Delete(FilePath);
        }
    }
}
