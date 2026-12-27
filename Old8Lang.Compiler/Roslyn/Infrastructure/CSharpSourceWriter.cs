using System.Text;
using Microsoft.CodeAnalysis.CSharp;

namespace Old8Lang.Compiler.Roslyn.Infrastructure;

/// <summary>
/// 把 Old8Lang 标识符安全转义为合法的 C# 标识符。
/// </summary>
public static class CSharpIdentifierEscaper
{
    private static readonly HashSet<string> Keywords =
    [
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
        "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
        "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
        "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
        "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true",
        "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual",
        "void", "volatile", "while", "add", "alias", "and", "ascending", "async", "await", "by",
        "descending", "dynamic", "equals", "file", "from", "get", "global", "group", "init",
        "into", "join", "let", "managed", "nameof", "nint", "not", "notnull", "nuint", "on",
        "or", "orderby", "partial", "record", "remove", "required", "scoped", "select", "set",
        "unmanaged", "value", "var", "when", "where", "with", "yield"
    ];

    public static string Escape(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "__o8_empty";
        }

        var builder = new StringBuilder(name.Length + 4);
        foreach (var ch in name)
        {
            if (char.IsLetterOrDigit(ch) || ch == '_')
            {
                builder.Append(ch);
            }
            else
            {
                builder.Append("_u").Append(((int)ch).ToString("X4")).Append('_');
            }
        }

        var result = builder.ToString();
        if (char.IsDigit(result[0]))
        {
            result = "__o8_" + result;
        }

        return Keywords.Contains(result) ? "@" + result : result;
    }
}

/// <summary>
/// 结构化 C# 源码写出器：缩进管理、<c>#line</c> 指令、字面量安全编码。
/// </summary>
public sealed class CSharpSourceWriter
{
    private readonly StringBuilder _builder = new(4096);
    private int _indent;
    private bool _atLineStart = true;

    public int IndentLevel => _indent;

    public void Indent() => _indent++;

    public void Dedent()
    {
        if (_indent > 0)
        {
            _indent--;
        }
    }

    public void Write(string text)
    {
        if (text.Length == 0)
        {
            return;
        }

        WriteIndentIfNeeded();
        _builder.Append(text);
    }

    public void WriteLine(string? text = null)
    {
        if (text is null)
        {
            _builder.Append('\n');
            _atLineStart = true;
            return;
        }

        WriteIndentIfNeeded();
        _builder.Append(text).Append('\n');
        _atLineStart = true;
    }

    /// <summary>写出 <c>#line</c> 指令；没有源码路径时写出空文件名，省略文件名会沿用上一条指令的路径。</summary>
    public void WriteLineDirective(int line, string? filePath)
    {
        _builder.Append("#line ").Append(Math.Max(1, line)).Append(' ')
            .Append(CSharpLiteralEncoder.LineDirectivePath(filePath ?? string.Empty)).Append('\n');
        _atLineStart = true;
    }

    public void WriteRaw(string text)
    {
        _builder.Append(text);
        _atLineStart = text.EndsWith('\n');
    }

    /// <summary>可回插位置：记录行首偏移与当时缩进。</summary>
    public readonly record struct Position(int Offset, int Indent);

    /// <summary>记录当前行首，供稍后用 <see cref="InsertLine"/> 回插。</summary>
    public Position Checkpoint() => new(_builder.Length, _indent);

    /// <summary>在先前记录的行首插入一行；只影响该位置之后的内容。</summary>
    public void InsertLine(Position position, string text) =>
        _builder.Insert(position.Offset, new string(' ', position.Indent * 4) + text + "\n");

    public string ToSource() => _builder.ToString();

    private void WriteIndentIfNeeded()
    {
        if (!_atLineStart)
        {
            return;
        }

        if (_indent > 0)
        {
            _builder.Append(' ', _indent * 4);
        }

        _atLineStart = false;
    }
}

/// <summary>C# 字面量编码器。</summary>
public static class CSharpLiteralEncoder
{
    public static string String(string? value) =>
        value is null ? "null" : SymbolDisplay.FormatLiteral(value, quote: true);

    /// <summary>
    /// <c>#line</c> 的文件名按原文读取，不处理转义；写成 <c>C:\\dir</c> 会使调试信息里的路径多出反斜杠。
    /// 无法在指令中表示的引号与换行替换为下划线。
    /// </summary>
    public static string LineDirectivePath(string path) =>
        '"' + string.Concat(path.Select(static ch =>
            ch is '"' or '\r' or '\n' or '\u0085' or '\u2028' or '\u2029' ? '_' : ch)) + '"';

    public static string Char(char value) => SymbolDisplay.FormatLiteral(value, quote: true);

    public static string Double(double value)
    {
        if (double.IsNaN(value))
        {
            return "double.NaN";
        }

        if (double.IsPositiveInfinity(value))
        {
            return "double.PositiveInfinity";
        }

        if (double.IsNegativeInfinity(value))
        {
            return "double.NegativeInfinity";
        }

        return value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "d";
    }

    public static string Float(float value)
    {
        if (float.IsNaN(value))
        {
            return "float.NaN";
        }

        if (float.IsPositiveInfinity(value))
        {
            return "float.PositiveInfinity";
        }

        if (float.IsNegativeInfinity(value))
        {
            return "float.NegativeInfinity";
        }

        return value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "f";
    }
}
