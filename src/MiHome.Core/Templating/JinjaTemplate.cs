using System.Collections.Concurrent;
using System.Text;

namespace MiHome.Templating;

/// <summary>
/// Jinja 模板（miio2miot 需要的那部分语义）。用 <see cref="Parse"/> 编译后缓存复用。
/// </summary>
public sealed class JinjaTemplate
{
    private static readonly ConcurrentDictionary<string, JinjaTemplate> Cache = new(StringComparer.Ordinal);
    private readonly List<TemplateNode> _nodes;

    private JinjaTemplate(string source, List<TemplateNode> nodes)
    {
        Source = source;
        _nodes = nodes;
    }

    public string Source { get; }

    /// <summary>是否只有一个 <c>{{ }}</c> 表达式（HA 这种情况下返回原生对象而不是字符串）。</summary>
    public bool IsSingleExpression =>
        _nodes.Count == 1 && _nodes[0] is OutputNode { Expressions.Count: 1 };

    /// <summary>是否纯文本（不含任何表达式或语句）。</summary>
    public bool IsStaticText => _nodes.All(n => n is TextNode);

    /// <summary>编译并缓存模板。</summary>
    public static JinjaTemplate Parse(string source)
    {
        if (Cache.TryGetValue(source, out var cached))
        {
            return cached;
        }

        var template = new JinjaTemplate(source, JinjaParser.Parse(source));
        Cache[source] = template;
        return template;
    }

    /// <summary>按 Jinja 规则渲染成字符串。</summary>
    public string Render(IReadOnlyDictionary<string, object?>? context = null)
    {
        var evaluator = new JinjaEvaluator(context);
        var output = new StringBuilder();
        foreach (var node in _nodes)
        {
            evaluator.Execute(node, output);
        }

        return output.ToString();
    }

    /// <summary>
    /// 整个模板只有单个表达式时返回原生对象，否则返回字符串。
    /// miio2miot 依赖这一点判断模板是否返回了 <c>{"method": ...}</c>。
    /// </summary>
    public object? RenderNative(IReadOnlyDictionary<string, object?>? context = null)
    {
        if (IsSingleExpression)
        {
            var evaluator = new JinjaEvaluator(context);
            return evaluator.Evaluate(((OutputNode)_nodes[0]).Expressions[0]);
        }

        return Render(context);
    }

    /// <summary>渲染成字典（用于 <c>{"method": ..., "params": [...]}</c> 这类模板）。</summary>
    public JinjaDict? RenderDict(IReadOnlyDictionary<string, object?>? context = null) =>
        RenderNative(context) as JinjaDict;
}

/// <summary>内置的命名模板表（<c>template('名字')</c> 会先查这张表）。</summary>
public static class JinjaTemplates
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Named = new(LoadNamed);

    public static IReadOnlyDictionary<string, string> NamedTemplates => Named.Value;

    /// <summary>把命名模板或字面模板统一解析成模板对象。</summary>
    public static JinjaTemplate Resolve(string sourceOrName)
    {
        var source = Named.Value.TryGetValue(sourceOrName, out var named) ? named : sourceOrName;
        return JinjaTemplate.Parse(source);
    }

    private static IReadOnlyDictionary<string, string> LoadNamed()
    {
        using var stream = MiHomeData.Open("custom_templates.json");
        using var document = System.Text.Json.JsonDocument.Parse(stream);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                result[property.Name] = property.Value.GetString()!;
            }
        }

        return result;
    }
}
