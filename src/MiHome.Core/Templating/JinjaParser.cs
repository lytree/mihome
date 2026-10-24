namespace MiHome.Templating;

internal abstract class Expr
{
}

internal sealed class ConstExpr : Expr
{
    public ConstExpr(object? value) => Value = value;

    public object? Value { get; }
}

internal sealed class NameExpr : Expr
{
    public NameExpr(string name) => Name = name;

    public string Name { get; }
}

internal sealed class ListExpr : Expr
{
    public ListExpr(List<Expr> items) => Items = items;

    public List<Expr> Items { get; }
}

internal sealed class DictExpr : Expr
{
    public DictExpr(List<KeyValuePair<Expr, Expr>> items) => Items = items;

    public List<KeyValuePair<Expr, Expr>> Items { get; }
}

internal sealed class UnaryExpr : Expr
{
    public UnaryExpr(string op, Expr operand)
    {
        Operator = op;
        Operand = operand;
    }

    public string Operator { get; }

    public Expr Operand { get; }
}

internal sealed class BinaryExpr : Expr
{
    public BinaryExpr(string op, Expr left, Expr right)
    {
        Operator = op;
        Left = left;
        Right = right;
    }

    public string Operator { get; }

    public Expr Left { get; }

    public Expr Right { get; }
}

internal sealed class CompareExpr : Expr
{
    public CompareExpr(Expr left, List<KeyValuePair<string, Expr>> comparisons)
    {
        Left = left;
        Comparisons = comparisons;
    }

    public Expr Left { get; }

    public List<KeyValuePair<string, Expr>> Comparisons { get; }
}

internal sealed class TernaryExpr : Expr
{
    public TernaryExpr(Expr then, Expr condition, Expr? otherwise)
    {
        Then = then;
        Condition = condition;
        Otherwise = otherwise;
    }

    public Expr Then { get; }

    public Expr Condition { get; }

    public Expr? Otherwise { get; }
}

internal sealed class FilterExpr : Expr
{
    public FilterExpr(Expr target, string name, List<Expr> args, Dictionary<string, Expr> kwargs)
    {
        Target = target;
        Name = name;
        Args = args;
        Kwargs = kwargs;
    }

    public Expr Target { get; }

    public string Name { get; }

    public List<Expr> Args { get; }

    public Dictionary<string, Expr> Kwargs { get; }
}

internal sealed class TestExpr : Expr
{
    public TestExpr(Expr target, string name, List<Expr> args, bool negated)
    {
        Target = target;
        Name = name;
        Args = args;
        Negated = negated;
    }

    public Expr Target { get; }

    public string Name { get; }

    public List<Expr> Args { get; }

    public bool Negated { get; }
}

internal sealed class CallExpr : Expr
{
    public CallExpr(Expr callee, List<Expr> args, Dictionary<string, Expr> kwargs)
    {
        Callee = callee;
        Args = args;
        Kwargs = kwargs;
    }

    public Expr Callee { get; }

    public List<Expr> Args { get; }

    public Dictionary<string, Expr> Kwargs { get; }
}

internal sealed class AttrExpr : Expr
{
    public AttrExpr(Expr target, string name)
    {
        Target = target;
        Name = name;
    }

    public Expr Target { get; }

    public string Name { get; }
}

internal sealed class IndexExpr : Expr
{
    public IndexExpr(Expr target, Expr index)
    {
        Target = target;
        Index = index;
    }

    public Expr Target { get; }

    public Expr Index { get; }
}

internal sealed class SliceExpr : Expr
{
    public SliceExpr(Expr target, Expr? start, Expr? stop, Expr? step)
    {
        Target = target;
        Start = start;
        Stop = stop;
        Step = step;
    }

    public Expr Target { get; }

    public Expr? Start { get; }

    public Expr? Stop { get; }

    public Expr? Step { get; }
}

internal abstract class TemplateNode
{
}

internal sealed class TextNode : TemplateNode
{
    public TextNode(string text) => Text = text;

    public string Text { get; }
}

internal sealed class OutputNode : TemplateNode
{
    public OutputNode(List<Expr> expressions) => Expressions = expressions;

    public List<Expr> Expressions { get; }
}

internal sealed class SetNode : TemplateNode
{
    public SetNode(string name, Expr value)
    {
        Name = name;
        Value = value;
    }

    public string Name { get; }

    public Expr Value { get; }
}

/// <summary>Jinja 模板语法的递归下降 / Pratt 解析器（覆盖 miio2miot 用到的子集）。</summary>
internal sealed class JinjaParser
{
    private readonly List<Token> _tokens;
    private int _index;

    private JinjaParser(List<Token> tokens) => _tokens = tokens;

    public static List<TemplateNode> Parse(string source)
    {
        var parser = new JinjaParser(JinjaLexer.Tokenize(source));
        var nodes = new List<TemplateNode>();

        while (!parser.AtEnd)
        {
            var token = parser.Peek();
            switch (token.Kind)
            {
                case TokenKind.Text:
                    nodes.Add(new TextNode(token.Text));
                    parser.Next();
                    break;

                case TokenKind.OutputStart:
                    parser.Next();
                    var expressions = new List<Expr> { parser.ParseExpression() };
                    while (parser.MatchOperator(","))
                    {
                        if (parser.Peek().Kind == TokenKind.OutputEnd)
                        {
                            break;
                        }

                        expressions.Add(parser.ParseExpression());
                    }

                    parser.Expect(TokenKind.OutputEnd);
                    nodes.Add(new OutputNode(expressions));
                    break;

                case TokenKind.StatementStart:
                    parser.Next();
                    nodes.Add(parser.ParseStatement());
                    parser.Expect(TokenKind.StatementEnd);
                    break;

                default:
                    throw new JinjaSyntaxException($"意外的 token {token}");
            }
        }

        return nodes;
    }

    private bool AtEnd => _index >= _tokens.Count;

    private Token Peek(int ahead = 0) =>
        _index + ahead < _tokens.Count
            ? _tokens[_index + ahead]
            : new Token(TokenKind.StatementEnd, "<eof>", -1);

    private Token Next() => _tokens[_index++];

    private bool MatchOperator(string op)
    {
        if (!AtEnd && Peek().Kind == TokenKind.Operator && Peek().Text == op)
        {
            _index++;
            return true;
        }

        return false;
    }

    private bool MatchName(string name)
    {
        if (!AtEnd && Peek().Kind == TokenKind.Name && Peek().Text == name)
        {
            _index++;
            return true;
        }

        return false;
    }

    private void Expect(TokenKind kind)
    {
        if (AtEnd || Peek().Kind != kind)
        {
            throw new JinjaSyntaxException($"期望 {kind}，实际是 {Peek()}");
        }

        _index++;
    }

    private TemplateNode ParseStatement()
    {
        var token = Peek();
        if (token.Kind == TokenKind.Name && token.Text == "set")
        {
            Next();
            var name = Peek();
            if (name.Kind != TokenKind.Name)
            {
                throw new JinjaSyntaxException("{% set %} 缺少变量名");
            }

            Next();
            if (!MatchOperator("="))
            {
                throw new JinjaSyntaxException("{% set %} 缺少 '='");
            }

            var value = ParseExpression();
            return new SetNode(name.Text, value);
        }

        if (token.Kind == TokenKind.Name && token.Text == "do")
        {
            Next();
            return new SetNode(string.Empty, ParseExpression());
        }

        throw new JinjaSyntaxException($"不支持的语句 {{% {token.Text} %}}");
    }

    private Expr ParseExpression() => ParseTernary();

    private Expr ParseTernary()
    {
        var expr = ParseOr();
        if (MatchName("if"))
        {
            var condition = ParseOr();
            Expr? otherwise = null;
            if (MatchName("else"))
            {
                otherwise = ParseTernary();
            }

            return new TernaryExpr(expr, condition, otherwise);
        }

        return expr;
    }

    private Expr ParseOr()
    {
        var left = ParseAnd();
        while (MatchName("or"))
        {
            left = new BinaryExpr("or", left, ParseAnd());
        }

        return left;
    }

    private Expr ParseAnd()
    {
        var left = ParseNot();
        while (MatchName("and"))
        {
            left = new BinaryExpr("and", left, ParseNot());
        }

        return left;
    }

    private Expr ParseNot()
    {
        if (MatchName("not"))
        {
            return new UnaryExpr("not", ParseNot());
        }

        return ParseCompare();
    }

    private Expr ParseCompare()
    {
        var left = ParseConcat();
        var comparisons = new List<KeyValuePair<string, Expr>>();

        while (true)
        {
            var token = Peek();
            string? op = null;
            if (token.Kind == TokenKind.Operator && token.Text is "==" or "!=" or "<" or ">" or "<=" or ">=")
            {
                op = token.Text;
                Next();
            }
            else if (token.Kind == TokenKind.Name && token.Text == "in")
            {
                op = "in";
                Next();
            }
            else if (token.Kind == TokenKind.Name && token.Text == "not" && Peek(1).Text == "in")
            {
                op = "not in";
                Next();
                Next();
            }

            if (op is null)
            {
                break;
            }

            comparisons.Add(new KeyValuePair<string, Expr>(op, ParseConcat()));
        }

        return comparisons.Count == 0 ? left : new CompareExpr(left, comparisons);
    }

    private Expr ParseConcat()
    {
        var left = ParseAdditive();
        while (MatchOperator("~"))
        {
            left = new BinaryExpr("~", left, ParseAdditive());
        }

        return left;
    }

    private Expr ParseAdditive()
    {
        var left = ParseMultiplicative();
        while (true)
        {
            if (MatchOperator("+"))
            {
                left = new BinaryExpr("+", left, ParseMultiplicative());
            }
            else if (MatchOperator("-"))
            {
                left = new BinaryExpr("-", left, ParseMultiplicative());
            }
            else
            {
                return left;
            }
        }
    }

    private Expr ParseMultiplicative()
    {
        var left = ParseUnary();
        while (true)
        {
            if (MatchOperator("*"))
            {
                left = new BinaryExpr("*", left, ParseUnary());
            }
            else if (MatchOperator("/"))
            {
                left = new BinaryExpr("/", left, ParseUnary());
            }
            else if (MatchOperator("//"))
            {
                left = new BinaryExpr("//", left, ParseUnary());
            }
            else if (MatchOperator("%"))
            {
                left = new BinaryExpr("%", left, ParseUnary());
            }
            else
            {
                return left;
            }
        }
    }

    private Expr ParseUnary()
    {
        if (MatchOperator("-"))
        {
            return new UnaryExpr("-", ParseUnary());
        }

        if (MatchOperator("+"))
        {
            return ParseUnary();
        }

        return ParsePower();
    }

    private Expr ParsePower()
    {
        var left = ParsePostfix();
        if (MatchOperator("**"))
        {
            return new BinaryExpr("**", left, ParseUnary());
        }

        return left;
    }

    private Expr ParsePostfix()
    {
        var expr = ParsePrimary();

        while (!AtEnd)
        {
            if (MatchOperator("."))
            {
                var name = Peek();
                if (name.Kind is not (TokenKind.Name or TokenKind.Int))
                {
                    throw new JinjaSyntaxException("'.' 后缺少名称");
                }

                Next();
                // results.0 —— Jinja 允许数字属性，等价于下标
                expr = name.Kind == TokenKind.Int
                    ? new IndexExpr(expr, new ConstExpr(name.Value))
                    : new AttrExpr(expr, name.Text);
            }
            else if (MatchOperator("["))
            {
                expr = ParseSubscript(expr);
            }
            else if (Peek().Kind == TokenKind.Operator && Peek().Text == "(")
            {
                expr = ParseCall(expr);
            }
            else if (MatchOperator("|"))
            {
                expr = ParseFilter(expr);
            }
            else if (Peek().Kind == TokenKind.Name && Peek().Text == "is")
            {
                Next();
                var negated = MatchName("not");
                var name = Peek();
                if (name.Kind != TokenKind.Name)
                {
                    throw new JinjaSyntaxException("'is' 后缺少测试名");
                }

                Next();
                var args = new List<Expr>();
                if (Peek().Kind == TokenKind.Operator && Peek().Text == "(")
                {
                    (args, _) = ParseArguments();
                }
                else if (Peek().Kind is TokenKind.String or TokenKind.Int or TokenKind.Float
                    || (Peek().Kind == TokenKind.Name && Peek().Text is not ("and" or "or" or "else" or "if")))
                {
                    // is divisibleby 3 / is eq "x"
                    args.Add(ParseUnary());
                }

                expr = new TestExpr(expr, name.Text, args, negated);
            }
            else
            {
                break;
            }
        }

        return expr;
    }

    private Expr ParseSubscript(Expr target)
    {
        Expr? start = null;
        Expr? stop = null;
        Expr? step = null;

        if (!MatchOperator(":"))
        {
            start = ParseExpression();
            if (MatchOperator(":"))
            {
                // 切片
                if (!AtEnd && Peek().Text != "]" && Peek().Text != ":")
                {
                    stop = ParseExpression();
                }

                if (MatchOperator(":"))
                {
                    if (!AtEnd && Peek().Text != "]")
                    {
                        step = ParseExpression();
                    }
                }

                ExpectOperator("]");
                return new SliceExpr(target, start, stop, step);
            }

            ExpectOperator("]");
            return new IndexExpr(target, start);
        }

        // "[:x]" / "[:]"
        if (!AtEnd && Peek().Text != "]")
        {
            stop = ParseExpression();
        }

        if (MatchOperator(":"))
        {
            if (!AtEnd && Peek().Text != "]")
            {
                step = ParseExpression();
            }
        }

        ExpectOperator("]");
        return new SliceExpr(target, null, stop, step);
    }

    private void ExpectOperator(string op)
    {
        if (AtEnd || Peek().Kind != TokenKind.Operator || Peek().Text != op)
        {
            throw new JinjaSyntaxException($"期望 '{op}'，实际是 {Peek()}");
        }

        _index++;
    }

    private Expr ParseCall(Expr callee)
    {
        var (args, kwargs) = ParseArguments();
        return new CallExpr(callee, args, kwargs);
    }

    private (List<Expr> Args, Dictionary<string, Expr> Kwargs) ParseArguments()
    {
        if (!MatchOperator("("))
        {
            throw new JinjaSyntaxException("期望 '('");
        }

        var args = new List<Expr>();
        var kwargs = new Dictionary<string, Expr>(StringComparer.Ordinal);

        while (true)
        {
            if (!AtEnd && Peek().Kind == TokenKind.Operator && Peek().Text == ")")
            {
                Next();
                break;
            }

            // 关键字参数 name=expr
            if (Peek().Kind == TokenKind.Name && Peek(1).Kind == TokenKind.Operator && Peek(1).Text == "=")
            {
                var key = Next().Text;
                Next();
                kwargs[key] = ParseExpression();
            }
            else
            {
                args.Add(ParseExpression());
            }

            if (MatchOperator(","))
            {
                continue;
            }

            if (!AtEnd && Peek().Kind == TokenKind.Operator && Peek().Text == ")")
            {
                Next();
                break;
            }

            throw new JinjaSyntaxException($"参数列表后缺少 ',' 或 ')'，实际是 {Peek()}");
        }

        return (args, kwargs);
    }

    private Expr ParseFilter(Expr target)
    {
        var name = Peek();
        if (name.Kind != TokenKind.Name)
        {
            throw new JinjaSyntaxException("'|' 后缺少过滤器名");
        }

        Next();
        var args = new List<Expr>();
        var kwargs = new Dictionary<string, Expr>(StringComparer.Ordinal);
        if (Peek().Kind == TokenKind.Operator && Peek().Text == "(")
        {
            (args, kwargs) = ParseArguments();
        }

        return new FilterExpr(target, name.Text, args, kwargs);
    }

    private Expr ParsePrimary()
    {
        var token = Peek();
        switch (token.Kind)
        {
            case TokenKind.Int:
            case TokenKind.Float:
            case TokenKind.String:
                Next();
                return new ConstExpr(token.Value);

            case TokenKind.Name:
                Next();
                return token.Text switch
                {
                    "true" or "True" => new ConstExpr(true),
                    "false" or "False" => new ConstExpr(false),
                    "none" or "None" or "null" => new ConstExpr(null),
                    _ => new NameExpr(token.Text),
                };

            case TokenKind.Operator when token.Text == "(":
                Next();
                if (MatchOperator(")"))
                {
                    return new ListExpr(new List<Expr>());
                }

                var first = ParseExpression();
                if (MatchOperator(","))
                {
                    // 元组
                    var items = new List<Expr> { first };
                    while (!AtEnd && Peek().Text != ")")
                    {
                        items.Add(ParseExpression());
                        if (!MatchOperator(","))
                        {
                            break;
                        }
                    }

                    ExpectOperator(")");
                    return new ListExpr(items);
                }

                ExpectOperator(")");
                return first;

            case TokenKind.Operator when token.Text == "[":
                Next();
                var list = new List<Expr>();
                while (!AtEnd && Peek().Text != "]")
                {
                    list.Add(ParseExpression());
                    if (!MatchOperator(","))
                    {
                        break;
                    }
                }

                ExpectOperator("]");
                return new ListExpr(list);

            case TokenKind.Operator when token.Text == "{":
                Next();
                var pairs = new List<KeyValuePair<Expr, Expr>>();
                while (!AtEnd && Peek().Text != "}")
                {
                    var key = ParseExpression();
                    if (!MatchOperator(":"))
                    {
                        throw new JinjaSyntaxException("字典字面量缺少 ':'");
                    }

                    var value = ParseExpression();
                    pairs.Add(new KeyValuePair<Expr, Expr>(key, value));
                    if (!MatchOperator(","))
                    {
                        break;
                    }
                }

                ExpectOperator("}");
                return new DictExpr(pairs);

            default:
                throw new JinjaSyntaxException($"无法解析的表达式起始 token {token}");
        }
    }
}
