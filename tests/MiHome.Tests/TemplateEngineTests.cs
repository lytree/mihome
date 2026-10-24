using System.Text;
using System.Text.Json;
using MiHome.Templating;
using Xunit;

namespace MiHome.Tests;

/// <summary>
/// 模板引擎的黄金向量测试：向量由参考实现渲染全部内置模板得到，
/// 逐条比对字符串输出与原生值。
/// </summary>
public class TemplateEngineTests
{
    private static readonly Lazy<JsonDocument> Vectors = new(() =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "template_vectors.json");
        return JsonDocument.Parse(File.ReadAllText(path));
    });

    [Fact]
    public void AllTemplates_MatchJinja2GoldenVectors()
    {
        var cases = Vectors.Value.RootElement.GetProperty("cases");
        var failures = new List<string>();
        var checkedCount = 0;

        foreach (var testCase in cases.EnumerateArray())
        {
            if (testCase.TryGetProperty("compile_error", out _))
            {
                continue;
            }

            var source = testCase.GetProperty("template").GetString()!;
            var path = testCase.GetProperty("path").GetString();
            JinjaTemplate template;
            try
            {
                template = JinjaTemplate.Parse(source);
            }
            catch (JinjaException ex)
            {
                failures.Add($"[编译失败] {path}: {ex.Message}\n  模板: {Truncate(source)}");
                continue;
            }

            foreach (var expected in testCase.GetProperty("results").EnumerateArray())
            {
                checkedCount++;
                var scenario = expected.GetProperty("scenario").GetString()!;
                var context = BuildContext(scenario);
                var expectedOk = expected.GetProperty("ok").GetBoolean();

                string? rendered = null;
                JinjaException? error = null;
                try
                {
                    rendered = template.Render(context);
                }
                catch (JinjaException ex)
                {
                    error = ex;
                }

                if (expectedOk)
                {
                    if (error is not null)
                    {
                        failures.Add($"[异常] {path} / {scenario}: 期望渲染成功，实际 {error.Kind}: {error.Message}\n  模板: {Truncate(source)}");
                        continue;
                    }

                    var want = expected.GetProperty("value").GetProperty("v").GetString();
                    if (!string.Equals(want, rendered, StringComparison.Ordinal))
                    {
                        failures.Add($"[文本] {path} / {scenario}: 期望 <{want}> 实际 <{rendered}>\n  模板: {Truncate(source)}");
                    }

                    if (expected.TryGetProperty("native", out var native))
                    {
                        try
                        {
                            var actualNative = Canonical(template.RenderNative(context));
                            var wantNative = Canonical(native);
                            if (!string.Equals(wantNative, actualNative, StringComparison.Ordinal))
                            {
                                failures.Add($"[原生] {path} / {scenario}: 期望 {wantNative} 实际 {actualNative}\n  模板: {Truncate(source)}");
                            }
                        }
                        catch (JinjaException ex)
                        {
                            failures.Add($"[原生异常] {path} / {scenario}: {ex.Kind}: {ex.Message}\n  模板: {Truncate(source)}");
                        }
                    }
                }
                else
                {
                    if (error is null)
                    {
                        failures.Add($"[应为异常] {path} / {scenario}: 期望抛错，实际得到 <{rendered}>\n  模板: {Truncate(source)}");
                        continue;
                    }

                    var wanted = expected.GetProperty("error").GetString()!;
                    var wantedKind = wanted.Split(':')[0] switch
                    {
                        "UndefinedError" => JinjaErrorKind.Undefined,
                        "TypeError" => JinjaErrorKind.Type,
                        "TemplateSyntaxError" => JinjaErrorKind.Syntax,
                        _ => JinjaErrorKind.Runtime,
                    };
                    if (error.Kind != wantedKind)
                    {
                        failures.Add($"[错误类型] {path} / {scenario}: 期望 {wantedKind}（{wanted}），实际 {error.Kind}: {error.Message}\n  模板: {Truncate(source)}");
                    }
                }
            }
        }

        Assert.True(failures.Count == 0,
            $"{checkedCount} 个用例中 {failures.Count} 个不符合 Jinja2 行为：\n" +
            string.Join("\n", failures.Take(20)));
    }

    [Fact]
    public void NamedTemplates_AreResolvable()
    {
        Assert.NotEmpty(JinjaTemplates.NamedTemplates);
        var template = JinjaTemplates.Resolve("yeelink_bhf_light_v5_fan_levels");
        Assert.NotEqual("yeelink_bhf_light_v5_fan_levels", template.Source);
    }

    [Fact]
    public void RenderNative_ReturnsDictForSingleExpression()
    {
        var template = JinjaTemplate.Parse("{{ {\"method\": \"set_on\" if value else \"set_off\"} }}");
        Assert.True(template.IsSingleExpression);
        var result = template.RenderNative(new Dictionary<string, object?> { ["value"] = 1L });
        var dict = Assert.IsType<JinjaDict>(result);
        Assert.Equal("set_on", dict.GetString("method"));
    }

    [Fact]
    public void RenderNative_ReturnsStringWhenSetIsPresent()
    {
        var template = JinjaTemplate.Parse("{% set n = value|int %}{{ n + 1 }}");
        Assert.False(template.IsSingleExpression);
        var result = template.RenderNative(new Dictionary<string, object?> { ["value"] = "41" });
        Assert.Equal("42", Assert.IsType<string>(result));
    }

    private static string Truncate(string text) =>
        text.Length <= 160 ? text.Replace("\n", "\\n") : text[..160].Replace("\n", "\\n") + "…";

    /// <summary>构造向量里用到的上下文场景，命名与 <c>template_vectors.json</c> 里的 scenario 字段一致。</summary>
    private static Dictionary<string, object?> BuildContext(string scenario)
    {
        var context = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["value"] = 1L,
            ["params"] = new List<object?> { 1L },
            ["results"] = new List<object?>(),
            ["props"] = new JinjaDict(),
            ["dict"] = new JinjaDict(),
            ["min"] = 0L,
            ["max"] = 100L,
            ["step"] = 1L,
            ["description"] = "auto",
        };

        var fanProps = new JinjaDict();
        fanProps.Set("bright", 80L);
        fanProps.Set("nl_br", 60L);
        fanProps.Set("f3_usedtime", 400L);
        fanProps.Set("filter1_life", 50L);
        fanProps.Set("mode", "auto");
        fanProps.Set("power", "on");

        switch (scenario)
        {
            case "int_1":
                break;
            case "int_0":
                context["value"] = 0L;
                break;
            case "int_100":
                context["value"] = 100L;
                break;
            case "str_on":
                context["value"] = "on";
                break;
            case "str_off":
                context["value"] = "off";
                break;
            case "str_mode":
                context["value"] = "nightlight";
                break;
            case "float":
                context["value"] = 87.5;
                break;
            case "bool_true":
                context["value"] = true;
                break;
            case "list":
                context["value"] = new List<object?> { 1L, 2L, 3L };
                break;
            case "dict_val":
                {
                    var dict = new JinjaDict();
                    dict.Set("a", 1L);
                    context["value"] = dict;
                    break;
                }

            case "props":
                context["props"] = fanProps;
                context["value"] = 50L;
                break;
            case "results":
                {
                    var results = new List<object?>();
                    var item = new JinjaDict();
                    item.Set("code", 0L);
                    item.Set("value", 42L);
                    results.Add(item);
                    context["results"] = results;
                    context["params"] = new List<object?> { 1L, "x" };
                    break;
                }

            case "str_num":
                context["value"] = "42";
                break;
            case "neg":
                context["value"] = -3L;
                break;
            default:
                throw new InvalidOperationException("未知场景 " + scenario);
        }

        return context;
    }

    private static string Canonical(object? value) => value switch
    {
        null => "null",
        JinjaUndefined => "other(Undefined)",
        bool b => "bool(" + (b ? "True" : "False") + ")",
        long l => "int(" + l + ")",
        System.Numerics.BigInteger big => "int(" + big + ")",
        int i => "int(" + i + ")",
        double d => "float(" + JinjaOps.Repr(d) + ")",
        string s => "str(" + s + ")",
        JinjaDict dict => "dict[" + string.Join(";",
            dict.Items.Select(i => Canonical(i.Key) + "=" + Canonical(i.Value))) + "]",
        System.Collections.IEnumerable seq => "list[" +
            string.Join(";", seq.Cast<object?>().Select(Canonical)) + "]",
        _ => "other(" + value + ")",
    };

    private static string Canonical(JsonElement encoded)
    {
        var type = encoded.GetProperty("t").GetString();
        switch (type)
        {
            case "null":
                return "null";
            case "bool":
                return "bool(" + (encoded.GetProperty("v").GetBoolean() ? "True" : "False") + ")";
            case "int":
                return "int(" + encoded.GetProperty("v").GetString() + ")";
            case "float":
                return "float(" + encoded.GetProperty("v").GetString() + ")";
            case "str":
                return "str(" + encoded.GetProperty("v").GetString() + ")";
            case "list":
                return "list[" + string.Join(";",
                    encoded.GetProperty("v").EnumerateArray().Select(Canonical)) + "]";
            case "dict":
                var pairs = encoded.GetProperty("v").EnumerateArray()
                    .Select(pair => Canonical(pair[0]) + "=" + Canonical(pair[1]));
                return "dict[" + string.Join(";", pairs) + "]";
            default:
                return "other(" + encoded.GetProperty("v") + ")";
        }
    }
}
