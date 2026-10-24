namespace MiHome.Templating;

/// <summary>模板相关异常的种类，用于把 Jinja 的 TypeError / UndefinedError 映射过来。</summary>
public enum JinjaErrorKind
{
    /// <summary>语法错误。</summary>
    Syntax,

    /// <summary>类型错误。</summary>
    Type,

    /// <summary>使用了未定义变量（对应 Jinja2 的 UndefinedError）。</summary>
    Undefined,

    /// <summary>运行期其它错误。</summary>
    Runtime,
}

/// <summary>模板引擎异常基类。</summary>
public class JinjaException : Exception
{
    public JinjaException(JinjaErrorKind kind, string message) : base(message) => Kind = kind;

    public JinjaErrorKind Kind { get; }
}

/// <summary>模板语法错误。</summary>
public sealed class JinjaSyntaxException : JinjaException
{
    public JinjaSyntaxException(string message) : base(JinjaErrorKind.Syntax, message)
    {
    }
}

/// <summary>类型错误：对不兼容的值做了运算、取值或过滤。</summary>
public sealed class JinjaTypeException : JinjaException
{
    public JinjaTypeException(string message) : base(JinjaErrorKind.Type, message)
    {
    }
}

/// <summary>未定义变量错误，对应 Jinja2 的 <c>UndefinedError</c>。</summary>
public sealed class JinjaUndefinedException : JinjaException
{
    public JinjaUndefinedException(string message) : base(JinjaErrorKind.Undefined, message)
    {
    }
}

/// <summary>运行期错误：值本身合法但无法完成当前操作。</summary>
public sealed class JinjaRuntimeException : JinjaException
{
    public JinjaRuntimeException(string message) : base(JinjaErrorKind.Runtime, message)
    {
    }
}
