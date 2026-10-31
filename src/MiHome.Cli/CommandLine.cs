namespace MiHome.Cli;

/// <summary>极简命令行参数解析（支持 <c>--key value</c>、<c>--key=value</c>、<c>-k value</c> 与布尔开关）。</summary>
internal sealed class CommandLine
{
    /// <summary>无取值的开关。</summary>
    private static readonly HashSet<string> Flags = new(StringComparer.OrdinalIgnoreCase)
    {
        "json", "help", "debug", "refresh", "no-cache", "mdns", "lan", "oauth", "status",
        "insecure", "central", "online", "no-central", "version",
    };

    private readonly Dictionary<string, string> _options = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _flags = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>位置参数（子命令与子命令参数）。</summary>
    public List<string> Positional { get; } = new();

    public static CommandLine Parse(string[] args)
    {
        var result = new CommandLine();

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            if (arg is "-h" or "--help")
            {
                result._flags.Add("help");
                continue;
            }

            if (!arg.StartsWith('-'))
            {
                result.Positional.Add(arg);
                continue;
            }

            var name = arg.TrimStart('-');
            string? value = null;
            var equals = name.IndexOf('=', StringComparison.Ordinal);
            if (equals >= 0)
            {
                value = name[(equals + 1)..];
                name = name[..equals];
            }

            if (Flags.Contains(name))
            {
                result._flags.Add(name);
                continue;
            }

            if (value is null)
            {
                if (i + 1 < args.Length && !args[i + 1].StartsWith('-'))
                {
                    value = args[++i];
                }
            }

            if (value is null)
            {
                result._flags.Add(name);
            }
            else
            {
                result._options[name] = value;
            }
        }

        return result;
    }

    public bool Has(string name) => _flags.Contains(name) || _options.ContainsKey(name);

    public string? Get(string name) => _options.TryGetValue(name, out var value) ? value : null;

    public string? Get(params string[] names)
    {
        foreach (var name in names)
        {
            if (_options.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    public string Require(params string[] names)
        => Get(names) ?? throw new ArgumentException($"缺少参数 --{names[0]}");

    public int? GetInt(string name)
        => _options.TryGetValue(name, out var value) && int.TryParse(value, out var result) ? result : null;
}
