using System.Globalization;
using System.Numerics;
using System.Text;

namespace MiHome.Templating;

internal enum TokenKind
{
    Text,
    OutputStart,
    OutputEnd,
    StatementStart,
    StatementEnd,
    Name,
    Int,
    Float,
    String,
    Operator,
}

internal readonly struct Token
{
    public Token(TokenKind kind, string text, int position, object? value = null)
    {
        Kind = kind;
        Text = text;
        Position = position;
        Value = value;
    }

    public TokenKind Kind { get; }

    public string Text { get; }

    public int Position { get; }

    public object? Value { get; }

    public override string ToString() => $"{Kind}({Text})";
}

/// <summary>
/// 把 Jinja 模板切成 HTML 文本 + 表达式 token 的扁平流。
/// 支持 <c>{{ }}</c>、<c>{% %}</c>、<c>{# #}</c> 以及 <c>{{-</c> / <c>-%}</c> 的去空白标记。
/// </summary>
internal static class JinjaLexer
{
    public static List<Token> Tokenize(string source)
    {
        var tokens = new List<Token>();
        var text = new StringBuilder();
        var textStart = 0;
        var i = 0;

        while (i < source.Length)
        {
            var ch = source[i];
            if (ch != '{' || i + 1 >= source.Length)
            {
                text.Append(ch);
                i++;
                continue;
            }

            var next = source[i + 1];
            if (next is not ('{' or '%' or '#'))
            {
                text.Append(ch);
                i++;
                continue;
            }

            var trimLeft = i + 2 < source.Length && source[i + 2] == '-';
            if (text.Length > 0)
            {
                var body = text.ToString();
                if (trimLeft)
                {
                    body = body.TrimEnd();
                }

                if (body.Length > 0)
                {
                    tokens.Add(new Token(TokenKind.Text, body, textStart));
                }

                text.Clear();
            }

            var contentStart = i + (trimLeft ? 3 : 2);
            var closeTag = next switch
            {
                '{' => "}}",
                '%' => "%}",
                _ => "#}",
            };
            var end = FindClose(source, contentStart, closeTag, out var trimRight);
            if (end < 0)
            {
                throw new JinjaSyntaxException(
                    $"未闭合的标签 '{source[i..Math.Min(source.Length, i + 2)]}'（位置 {i}）");
            }

            var content = source[contentStart..end];
            if (next == '#')
            {
                // 注释直接丢弃
                i = end + closeTag.Length;
                textStart = i;
                continue;
            }

            var isOutput = next == '{';
            tokens.Add(new Token(isOutput ? TokenKind.OutputStart : TokenKind.StatementStart,
                source[i..(contentStart)], i));

            var inner = TokenizeExpression(content, contentStart);
            tokens.AddRange(inner);

            tokens.Add(new Token(isOutput ? TokenKind.OutputEnd : TokenKind.StatementEnd,
                closeTag, end));
            i = end + closeTag.Length;
            if (trimRight)
            {
                while (i < source.Length && char.IsWhiteSpace(source[i]))
                {
                    i++;
                }
            }

            textStart = i;
        }

        if (text.Length > 0)
        {
            tokens.Add(new Token(TokenKind.Text, text.ToString(), textStart));
        }

        return tokens;
    }

    private static int FindClose(string source, int from, string closeTag, out bool trimRight)
    {
        trimRight = false;
        var quote = '\0';
        for (var i = from; i < source.Length - 1; i++)
        {
            var ch = source[i];
            if (quote != '\0')
            {
                if (ch == '\\')
                {
                    i++;
                }
                else if (ch == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (ch is '\'' or '"')
            {
                quote = ch;
                continue;
            }

            if (ch == '-' && source[i + 1] == closeTag[0] && source[i + 2] == closeTag[1])
            {
                trimRight = true;
                return i;
            }

            if (ch == closeTag[0] && source[i + 1] == closeTag[1])
            {
                return i;
            }
        }

        // 末尾可能是 "x}}" 形式
        var tail = source.Length - closeTag.Length;
        if (tail >= from && source.AsSpan(tail).SequenceEqual(closeTag))
        {
            return tail;
        }

        return -1;
    }

    private static IEnumerable<Token> TokenizeExpression(string content, int offset)
    {
        var i = 0;
        while (i < content.Length)
        {
            var ch = content[i];
            if (char.IsWhiteSpace(ch))
            {
                i++;
                continue;
            }

            var start = i;
            if (char.IsDigit(ch))
            {
                var isFloat = false;
                while (i < content.Length && (char.IsDigit(content[i]) || content[i] == '_'))
                {
                    i++;
                }

                if (i < content.Length && content[i] == '.' && i + 1 < content.Length
                    && char.IsDigit(content[i + 1]))
                {
                    isFloat = true;
                    i++;
                    while (i < content.Length && char.IsDigit(content[i]))
                    {
                        i++;
                    }
                }

                if (i < content.Length && (content[i] == 'e' || content[i] == 'E'))
                {
                    var save = i;
                    i++;
                    if (i < content.Length && (content[i] == '+' || content[i] == '-'))
                    {
                        i++;
                    }

                    if (i < content.Length && char.IsDigit(content[i]))
                    {
                        isFloat = true;
                        while (i < content.Length && char.IsDigit(content[i]))
                        {
                            i++;
                        }
                    }
                    else
                    {
                        i = save;
                    }
                }

                var raw = content[start..i].Replace("_", string.Empty);
                // 注意：三元表达式会把两个分支提升为 double，必须显式装箱
                object value = isFloat
                    ? (object)double.Parse(raw, CultureInfo.InvariantCulture)
                    : long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var asLong)
                        ? asLong
                        : JinjaOps.NormalizeInteger(BigInteger.Parse(raw, CultureInfo.InvariantCulture));
                yield return new Token(isFloat ? TokenKind.Float : TokenKind.Int, raw, offset + start, value);
                continue;
            }

            if (ch is '\'' or '"')
            {
                var quote = ch;
                i++;
                var sb = new StringBuilder();
                var closed = false;
                while (i < content.Length)
                {
                    var c = content[i];
                    if (c == '\\' && i + 1 < content.Length)
                    {
                        var esc = content[i + 1];
                        sb.Append(esc switch
                        {
                            'n' => '\n',
                            't' => '\t',
                            'r' => '\r',
                            '\\' => '\\',
                            '\'' => '\'',
                            '"' => '"',
                            _ => esc,
                        });
                        i += 2;
                        continue;
                    }

                    if (c == quote)
                    {
                        closed = true;
                        i++;
                        break;
                    }

                    sb.Append(c);
                    i++;
                }

                if (!closed)
                {
                    throw new JinjaSyntaxException("字符串字面量未闭合");
                }

                yield return new Token(TokenKind.String, sb.ToString(), offset + start, sb.ToString());
                continue;
            }

            if (char.IsLetter(ch) || ch == '_')
            {
                while (i < content.Length && (char.IsLetterOrDigit(content[i]) || content[i] == '_'))
                {
                    i++;
                }

                var name = content[start..i];
                yield return new Token(TokenKind.Name, name, offset + start, name);
                continue;
            }

            // 运算符：先尝试双字符
            var two = i + 1 < content.Length ? content.Substring(i, 2) : string.Empty;
            if (two is "**" or "//" or "==" or "!=" or "<=" or ">=")
            {
                yield return new Token(TokenKind.Operator, two, offset + i);
                i += 2;
                continue;
            }

            if ("+-*/%~<>=()[]{},:.|".IndexOf(ch) >= 0)
            {
                yield return new Token(TokenKind.Operator, ch.ToString(), offset + i);
                i++;
                continue;
            }

            throw new JinjaSyntaxException($"无法识别的字符 '{ch}'（位置 {offset + i}）");
        }
    }
}
