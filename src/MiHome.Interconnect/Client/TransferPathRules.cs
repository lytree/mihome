namespace MiHome.Interconnect.Client;

/// <summary>
/// 发送路径的共享校验规则（客户端协议层与界面拖拽策略共用，避免两套判定漂移）。
/// </summary>
public static class TransferPathRules
{
    private static readonly char[] InvalidNameChars = ['"', '*', '/', ':', '<', '>', '?', '\\', '|'];

    /// <summary>返回可读问题描述；null 表示该路径可以发送。</summary>
    public static string? DescribeProblem(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
        {
            return "路径无效（需要绝对路径）";
        }

        var name = Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..")
        {
            return "路径无效";
        }

        // 文件名先于存在性检查：`bad:name.txt` 即使不存在也应报"文件名非法"而不是"文件不存在"。
        if (name.IndexOfAny(InvalidNameChars) >= 0 || name.Any(char.IsControl))
        {
            return "文件名包含非法字符";
        }

        if (Directory.Exists(path))
        {
            return "文件夹不支持";
        }

        if (!File.Exists(path))
        {
            return "文件不存在或不可读";
        }

        return null;
    }
}
