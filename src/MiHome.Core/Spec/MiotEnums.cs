namespace MiHome.Spec;

/// <summary>MIoT-Spec 数据类型。</summary>
public enum MiotFormat
{
    /// <summary>未知/不支持的类型。</summary>
    Unknown = 0,

    /// <summary>布尔。</summary>
    Bool,

    /// <summary>有符号整数（int8/int16/int32/int64）。</summary>
    Int,

    /// <summary>无符号整数（uint8/uint16/uint32/uint64）。</summary>
    UInt,

    /// <summary>浮点数。</summary>
    Float,

    /// <summary>字符串。</summary>
    String,
}

/// <summary>MIoT-Spec 访问权限。</summary>
[Flags]
public enum MiotAccess
{
    /// <summary>不可访问。</summary>
    None = 0,

    /// <summary>可读（read）。</summary>
    Read = 1,

    /// <summary>可写（write）。</summary>
    Write = 2,

    /// <summary>可订阅（notify）。</summary>
    Notify = 4,
}

internal static class MiotFormatParser
{
    public static MiotFormat Parse(string? format)
    {
        if (string.IsNullOrWhiteSpace(format))
        {
            return MiotFormat.Unknown;
        }

        var value = format.Trim().ToLowerInvariant();
        return value switch
        {
            "bool" => MiotFormat.Bool,
            "string" => MiotFormat.String,
            "float" or "double" => MiotFormat.Float,
            _ when value.StartsWith("uint", StringComparison.Ordinal) => MiotFormat.UInt,
            _ when value.StartsWith("int", StringComparison.Ordinal) => MiotFormat.Int,
            _ => MiotFormat.Unknown,
        };
    }

    public static MiotAccess ParseAccess(IEnumerable<string>? access)
    {
        var result = MiotAccess.None;
        if (access is null)
        {
            return result;
        }

        foreach (var item in access)
        {
            switch (item?.Trim().ToLowerInvariant())
            {
                case "read":
                    result |= MiotAccess.Read;
                    break;
                case "write":
                    result |= MiotAccess.Write;
                    break;
                case "notify":
                    result |= MiotAccess.Notify;
                    break;
            }
        }

        return result;
    }
}
