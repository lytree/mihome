using System.Globalization;
using System.Text;

namespace MiHome.Templating;

/// <summary>求值器：把 AST 在给定上下文里跑成值。</summary>
internal sealed class JinjaEvaluator
{
    private readonly Dictionary<string, object?> _scope;

    public JinjaEvaluator(IReadOnlyDictionary<string, object?>? context)
    {
        _scope = context is null
            ? new Dictionary<string, object?>(StringComparer.Ordinal)
            : new Dictionary<string, object?>(context, StringComparer.Ordinal);
    }

    public object? Evaluate(Expr expr) => expr switch
    {
        ConstExpr c => c.Value,
        NameExpr n => Lookup(n.Name),
        ListExpr l => l.Items.Select(Evaluate).ToList(),
        DictExpr d => EvaluateDict(d),
        UnaryExpr u => EvaluateUnary(u),
        BinaryExpr b => EvaluateBinary(b),
        CompareExpr c => EvaluateCompare(c),
        TernaryExpr t => JinjaOps.Truthy(Evaluate(t.Condition))
            ? Evaluate(t.Then)
            : t.Otherwise is null ? JinjaUndefined.Instance : Evaluate(t.Otherwise),
        FilterExpr f => EvaluateFilter(f),
        TestExpr t => EvaluateTest(t),
        CallExpr c => EvaluateCall(c),
        AttrExpr a => JinjaOps.GetAttribute(Evaluate(a.Target), a.Name),
        IndexExpr i => JinjaOps.GetItem(Evaluate(i.Target), Evaluate(i.Index)),
        SliceExpr s => JinjaOps.Slice(
            Evaluate(s.Target),
            s.Start is null ? null : JinjaOps.ToLong(Evaluate(s.Start)),
            s.Stop is null ? null : JinjaOps.ToLong(Evaluate(s.Stop)),
            s.Step is null ? null : JinjaOps.ToLong(Evaluate(s.Step))),
        _ => throw new JinjaSyntaxException($"无法求值的节点 {expr.GetType().Name}"),
    };

    public void Execute(TemplateNode node, StringBuilder output)
    {
        switch (node)
        {
            case TextNode text:
                output.Append(text.Text);
                break;
            case OutputNode outputNode:
                foreach (var expression in outputNode.Expressions)
                {
                    output.Append(JinjaOps.ToDisplayString(Evaluate(expression)));
                }

                break;
            case SetNode set:
                {
                    var value = Evaluate(set.Value);
                    if (set.Name.Length > 0)
                    {
                        _scope[set.Name] = value;
                    }

                    break;
                }

            default:
                throw new JinjaSyntaxException($"未知节点 {node.GetType().Name}");
        }
    }

    private object? Lookup(string name) =>
        _scope.TryGetValue(name, out var value) ? value : new JinjaUndefined(name);

    private JinjaDict EvaluateDict(DictExpr expr)
    {
        var dict = new JinjaDict();
        foreach (var pair in expr.Items)
        {
            dict.Set(Evaluate(pair.Key), Evaluate(pair.Value));
        }

        return dict;
    }

    private object? EvaluateUnary(UnaryExpr expr)
    {
        if (expr.Operator == "not")
        {
            return !JinjaOps.Truthy(Evaluate(expr.Operand));
        }

        var operand = Evaluate(expr.Operand);
        if (operand is JinjaUndefined undefined)
        {
            throw new JinjaUndefinedException($"'{undefined.Name}' is undefined");
        }

        return JinjaOps.Negate(operand);
    }

    private object? EvaluateBinary(BinaryExpr expr)
    {
        if (expr.Operator == "and")
        {
            var left = Evaluate(expr.Left);
            return JinjaOps.Truthy(left) ? Evaluate(expr.Right) : left;
        }

        if (expr.Operator == "or")
        {
            var left = Evaluate(expr.Left);
            return JinjaOps.Truthy(left) ? left : Evaluate(expr.Right);
        }

        var a = Evaluate(expr.Left);
        var b = Evaluate(expr.Right);
        return expr.Operator switch
        {
            "+" => JinjaOps.Add(Require(a), Require(b)),
            "-" => JinjaOps.Subtract(Require(a), Require(b)),
            "*" => JinjaOps.Multiply(Require(a), Require(b)),
            "/" => JinjaOps.Divide(Require(a), Require(b)),
            "//" => JinjaOps.FloorDivide(Require(a), Require(b)),
            "%" => JinjaOps.Modulo(Require(a), Require(b)),
            "~" => JinjaOps.Concat(a, b),
            "**" => Math.Pow(JinjaOps.ToDouble(Require(a)), JinjaOps.ToDouble(Require(b))),
            _ => throw new JinjaSyntaxException($"未知运算符 {expr.Operator}"),
        };
    }

    private static object? Require(object? value)
    {
        if (value is JinjaUndefined undefined)
        {
            throw new JinjaUndefinedException($"'{undefined.Name}' is undefined");
        }

        return value;
    }

    private bool EvaluateCompare(CompareExpr expr)
    {
        var left = Evaluate(expr.Left);
        foreach (var (op, rightExpr) in expr.Comparisons)
        {
            var right = Evaluate(rightExpr);
            var ok = op switch
            {
                "==" => JinjaOps.PyEquals(left, right),
                "!=" => !JinjaOps.PyEquals(left, right),
                "<" => JinjaOps.Compare(Require(left), Require(right)) < 0,
                ">" => JinjaOps.Compare(Require(left), Require(right)) > 0,
                "<=" => JinjaOps.Compare(Require(left), Require(right)) <= 0,
                ">=" => JinjaOps.Compare(Require(left), Require(right)) >= 0,
                "in" => JinjaOps.Contains(right, left),
                "not in" => !JinjaOps.Contains(right, left),
                _ => throw new JinjaSyntaxException($"未知比较运算符 {op}"),
            };

            if (!ok)
            {
                return false;
            }

            left = right;
        }

        return true;
    }

    private object? EvaluateFilter(FilterExpr expr)
    {
        var value = Evaluate(expr.Target);
        var args = expr.Args.Select(Evaluate).ToList();
        var kwargs = expr.Kwargs.ToDictionary(kv => kv.Key, kv => Evaluate(kv.Value), StringComparer.Ordinal);
        return JinjaFilters.Apply(expr.Name, value, args, kwargs);
    }

    private bool EvaluateTest(TestExpr expr)
    {
        var value = Evaluate(expr.Target);
        var args = expr.Args.Select(Evaluate).ToList();
        var result = expr.Name switch
        {
            "defined" => value is not JinjaUndefined,
            "undefined" => value is JinjaUndefined,
            "none" => value is null,
            "string" => value is string,
            "number" => JinjaOps.IsNumber(value),
            "integer" => value is long or int or bool,
            "float" => value is double,
            "mapping" => value is JinjaDict,
            "sequence" => value is string or System.Collections.IEnumerable,
            "iterable" => value is string or System.Collections.IEnumerable,
            "even" => JinjaOps.ToLong(value) % 2 == 0,
            "odd" => JinjaOps.ToLong(value) % 2 != 0,
            "divisibleby" => JinjaOps.ToLong(value) % JinjaOps.ToLong(args[0]) == 0,
            "eq" or "equalto" or "==" => JinjaOps.PyEquals(value, args[0]),
            "ne" or "!=" => !JinjaOps.PyEquals(value, args[0]),
            "lt" or "lessthan" => JinjaOps.Compare(value, args[0]) < 0,
            "le" => JinjaOps.Compare(value, args[0]) <= 0,
            "gt" or "greaterthan" => JinjaOps.Compare(value, args[0]) > 0,
            "ge" => JinjaOps.Compare(value, args[0]) >= 0,
            "in" => JinjaOps.Contains(args[0], value),
            "true" => value is true,
            "false" => value is false,
            _ => throw new JinjaSyntaxException($"No test named '{expr.Name}'"),
        };

        return expr.Negated ? !result : result;
    }

    private object? EvaluateCall(CallExpr expr)
    {
        var args = expr.Args.Select(Evaluate).ToList();
        var kwargs = expr.Kwargs.ToDictionary(kv => kv.Key, kv => Evaluate(kv.Value), StringComparer.Ordinal);

        if (expr.Callee is NameExpr name && !_scope.ContainsKey(name.Name))
        {
            return CallGlobal(name.Name, args, kwargs);
        }

        var callee = Evaluate(expr.Callee);
        if (callee is JinjaOps.JinjaMethod method)
        {
            return CallMethod(method.Target, method.Name, args, kwargs);
        }

        if (callee is JinjaUndefined undefined)
        {
            throw new JinjaUndefinedException($"'{undefined.Name}' is undefined");
        }

        throw new JinjaTypeException($"'{JinjaOps.TypeName(callee)}' object is not callable");
    }

    private static object? CallGlobal(string name, List<object?> args, Dictionary<string, object?> kwargs) => name switch
    {
        "range" => MakeRange(args),
        "dict" => MakeDict(args, kwargs),
        _ => throw new JinjaUndefinedException($"'{name}' is undefined"),
    };

    private static object MakeRange(List<object?> args)
    {
        long start = 0, stop, step = 1;
        switch (args.Count)
        {
            case 1:
                stop = JinjaOps.ToLong(args[0]);
                break;
            case 2:
                start = JinjaOps.ToLong(args[0]);
                stop = JinjaOps.ToLong(args[1]);
                break;
            case 3:
                start = JinjaOps.ToLong(args[0]);
                stop = JinjaOps.ToLong(args[1]);
                step = JinjaOps.ToLong(args[2]);
                break;
            default:
                throw new JinjaTypeException("range expects 1 to 3 arguments");
        }

        var list = new List<object?>();
        if (step > 0)
        {
            for (var i = start; i < stop; i += step)
            {
                list.Add(i);
            }
        }
        else if (step < 0)
        {
            for (var i = start; i > stop; i += step)
            {
                list.Add(i);
            }
        }

        return list;
    }

    private static object MakeDict(List<object?> args, Dictionary<string, object?> kwargs)
    {
        var dict = new JinjaDict();
        foreach (var arg in args)
        {
            foreach (var item in JinjaOps.ToSequence(arg))
            {
                var pair = JinjaOps.ToSequence(item);
                if (pair.Count != 2)
                {
                    throw new JinjaTypeException("dict() 需要二元组序列");
                }

                dict.Set(pair[0], pair[1]);
            }
        }

        foreach (var (k, v) in kwargs)
        {
            dict.Set(k, v);
        }

        return dict;
    }

    private static object? CallMethod(
        object? target,
        string name,
        List<object?> args,
        Dictionary<string, object?> kwargs)
    {
        string Text(object? value) => JinjaOps.ToDisplayString(value);

        switch (name)
        {
            case "split" when target is string s:
                {
                    if (args.Count == 0 || args[0] is null)
                    {
                        return s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                            .Select(x => (object?)x).ToList();
                    }

                    var separator = Text(args[0]);
                    var parts = separator.Length == 0
                        ? new List<string> { s }
                        : s.Split(separator, StringSplitOptions.None).ToList();
                    if (args.Count > 1)
                    {
                        var maxSplit = (int)JinjaOps.ToLong(args[1]);
                        if (maxSplit > 0 && parts.Count > maxSplit)
                        {
                            var head = parts.Take(maxSplit).ToList();
                            head.Add(string.Join(separator, parts.Skip(maxSplit)));
                            parts = head;
                        }
                    }

                    return parts.Select(x => (object?)x).ToList();
                }

            case "rsplit" when target is string s2:
                return s2.Split(Text(args[0]), StringSplitOptions.None)
                    .Reverse().Select(x => (object?)x).ToList();

            case "replace" when target is string s3:
                return s3.Replace(Text(args[0]), Text(args[1]), StringComparison.Ordinal);

            case "lower" when target is string s4:
                return s4.ToLowerInvariant();

            case "upper" when target is string s5:
                return s5.ToUpperInvariant();

            case "strip" when target is string s6:
                return args.Count > 0 ? s6.Trim(Text(args[0]).ToCharArray()) : s6.Trim();

            case "lstrip" when target is string s7:
                return args.Count > 0 ? s7.TrimStart(Text(args[0]).ToCharArray()) : s7.TrimStart();

            case "rstrip" when target is string s8:
                return args.Count > 0 ? s8.TrimEnd(Text(args[0]).ToCharArray()) : s8.TrimEnd();

            case "startswith" when target is string s9:
                return s9.StartsWith(Text(args[0]), StringComparison.Ordinal);

            case "endswith" when target is string s10:
                return s10.EndsWith(Text(args[0]), StringComparison.Ordinal);

            case "join" when target is string s11:
                return string.Join(s11, JinjaOps.ToSequence(args[0]).Select(JinjaOps.ToDisplayString));

            case "format" when target is string s12:
                return string.Format(CultureInfo.InvariantCulture, s12, args.ToArray());

            case "find" when target is string s13:
                return (long)s13.IndexOf(Text(args[0]), StringComparison.Ordinal);

            case "count" when target is string s14:
                return (long)CountOccurrences(s14, Text(args[0]));

            case "get" when target is JinjaDict d:
                return d.TryGet(args[0], out var found)
                    ? found
                    : args.Count > 1 ? args[1] : null;

            case "keys" when target is JinjaDict d2:
                return d2.Items.Select(i => i.Key).ToList();

            case "values" when target is JinjaDict d3:
                return d3.Items.Select(i => i.Value).ToList();

            case "items" when target is JinjaDict d4:
                return d4.Items.Select(i => (object?)new List<object?> { i.Key, i.Value }).ToList();

            case "copy" when target is JinjaDict d5:
                return new JinjaDict(d5.Items);

            case "index" when target is System.Collections.IList list:
                {
                    var index = 0;
                    foreach (var item in list)
                    {
                        if (JinjaOps.PyEquals(item, args[0]))
                        {
                            return (long)index;
                        }

                        index++;
                    }

                    throw new JinjaRuntimeException(
                        $"{JinjaOps.Repr(args[0])} is not in list");
                }

            default:
                throw new JinjaUndefinedException(
                    $"'{JinjaOps.TypeName(target)}' object has no attribute '{name}'");
        }
    }

    private static int CountOccurrences(string text, string needle)
    {
        if (needle.Length == 0)
        {
            return 0;
        }

        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }
}
