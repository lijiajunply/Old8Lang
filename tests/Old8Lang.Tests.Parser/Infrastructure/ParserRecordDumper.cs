using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Old8Lang.AST;
using Old8Lang.Error;
using Old8Lang.LangParser;
using LangParserClass = Old8Lang.LangParser.LangParser;

namespace Old8Lang.Tests.Parser.Infrastructure;

/// <summary>
/// 把一次完整的词法 + 语法解析结果写成可逐文件比较的确定性记录。
/// 记录覆盖 Token、文件头指令、文档注释、AST 结构/位置与诊断信息，用于原版与候选版差分。
/// 只依赖 Old8Lang.Core / Old8Lang.Syntax，不执行 AST。
/// </summary>
internal static class ParserRecordDumper
{
    public const string FormatHeader = "parser-record v2";

    public static string BuildRecord(string fileName, string source)
    {
        var sb = new StringBuilder(Math.Max(1024, source.Length * 6));
        sb.Append(FormatHeader).Append('\n');
        sb.Append("file: ").Append(fileName).Append('\n');
        sb.Append("sha256: ").Append(Sha256Hex(Encoding.UTF8.GetBytes(source))).Append('\n');

        List<LangToken> tokens;
        List<LangToken> headerDirectives;
        List<LangToken> docComments;
        try
        {
            (tokens, headerDirectives, docComments) = LangTokenizer.TokenizeWithDirectivesAndDocs(source);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            AppendError(sb, "tokenize", ex);
            return sb.ToString();
        }

        sb.Append("tokens: ").Append(tokens.Count).Append('\n');
        foreach (var token in tokens)
        {
            AppendTokenLine(sb, "token", token);
        }

        sb.Append("headers: ").Append(headerDirectives.Count).Append('\n');
        foreach (var token in headerDirectives)
        {
            AppendTokenLine(sb, "header", token);
        }

        sb.Append("docs: ").Append(docComments.Count).Append('\n');
        foreach (var token in docComments)
        {
            AppendTokenLine(sb, "doc", token);
        }

        try
        {
            var parser = new LangParserClass(tokens, headerDirectives, source, fileName: null);
            var ast = parser.ParseProgram();

            // token 列表必须保持解析前后一致；若未来解析器改写 token，这里立刻暴露。
            sb.Append("tokens-after: ").Append(tokens.Count).Append('\n');
            foreach (var token in tokens)
            {
                AppendTokenLine(sb, "token-after", token);
            }

            sb.Append("stage: parse\n");
            sb.Append("result: ok\n");
            sb.Append("ast:\n");
            AstCanonicalWriter.Write(ast, sb);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            AppendError(sb, "parse", ex);
        }

        return sb.ToString();
    }

    public static string Sha256Hex(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static void AppendTokenLine(StringBuilder sb, string prefix, LangToken token)
    {
        sb.Append(prefix).Append(": ");
        sb.Append(token.Type.ToString()).Append(' ');
        sb.Append(token.Line.ToString(CultureInfo.InvariantCulture)).Append(' ');
        sb.Append(token.Column.ToString(CultureInfo.InvariantCulture)).Append(' ');
        sb.Append(Escape(token.Value)).Append('\n');
    }

    private static void AppendError(StringBuilder sb, string stage, Exception ex)
    {
        sb.Append("stage: ").Append(stage).Append('\n');
        sb.Append("result: error\n");
        sb.Append("error-type: ").Append(ex.GetType().FullName).Append('\n');

        if (ex is Old8Exception old8)
        {
            sb.Append("error-code: ").Append(old8.ErrorCode).Append('\n');
            sb.Append("error-line: ").Append(old8.Position.Line.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("error-column: ").Append(old8.Position.Column.ToString(CultureInfo.InvariantCulture))
                .Append('\n');
            sb.Append("error-token: ").Append(Escape(old8.Position.TokenValue)).Append('\n');
            sb.Append("error-message: ").Append(Escape(old8.OriginalMessage)).Append('\n');
            sb.Append("error-context-start: ").Append(old8.SourceContextStartLine.ToString(CultureInfo.InvariantCulture))
                .Append('\n');
            var context = old8.SourceContext ?? [];
            sb.Append("error-context: ").Append(context.Length.ToString(CultureInfo.InvariantCulture)).Append('\n');
            foreach (var line in context)
            {
                sb.Append("error-context-line: ").Append(Escape(line)).Append('\n');
            }
        }
        else
        {
            sb.Append("error-message: ").Append(Escape(ex.Message)).Append('\n');
        }
    }

    /// <summary>转义为单行可比较文本；保留非 ASCII 字符，控制字符转 \uXXXX。</summary>
    public static string Escape(string? value)
    {
        if (value is null)
        {
            return "null";
        }

        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                default:
                    if (char.IsControl(c))
                    {
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        sb.Append('"');
        return sb.ToString();
    }
}

/// <summary>
/// 反射式 AST 规范化输出：节点类型、公共字段/属性、子树顺序与位置全部记录。
/// 输出顺序只依赖成员名的序数排序，不依赖反射返回顺序；字典按 key 排序，列表保持顺序。
/// </summary>
internal static class AstCanonicalWriter
{
    private const int MaxDepth = 2000;

    private static readonly HashSet<Assembly> WalkedAssemblies =
    [
        typeof(IOldLangTree).Assembly, // Old8Lang.Syntax
        typeof(SourcePosition).Assembly // Old8Lang.Core
    ];

    public static void Write(object? root, StringBuilder sb)
    {
        DumpValue(root, sb, 0, new HashSet<object>(ReferenceEqualityComparer.Instance));
        sb.Append('\n');
    }

    private static void DumpValue(object? value, StringBuilder sb, int depth, HashSet<object> path)
    {
        if (value is null)
        {
            sb.Append("null");
            return;
        }

        switch (value)
        {
            case string text:
                sb.Append(ParserRecordDumper.Escape(text));
                return;
            case bool flag:
                sb.Append(flag ? "true" : "false");
                return;
            case char chr:
                sb.Append(ParserRecordDumper.Escape(chr.ToString()));
                return;
            case Enum enumValue:
                sb.Append(enumValue.GetType().Name).Append('.').Append(enumValue);
                return;
            case SourcePosition position:
                sb.Append("@").Append(position.Line.ToString(CultureInfo.InvariantCulture)).Append(':')
                    .Append(position.Column.ToString(CultureInfo.InvariantCulture));
                if (position.TokenValue is not null)
                {
                    sb.Append(" token=").Append(ParserRecordDumper.Escape(position.TokenValue));
                }

                if (position.FileName is not null)
                {
                    sb.Append(" file=").Append(ParserRecordDumper.Escape(position.FileName));
                }

                return;
            case LangToken token:
                sb.Append("LangToken(").Append(token.Type.ToString()).Append(',')
                    .Append(token.Line.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(token.Column.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(ParserRecordDumper.Escape(token.Value)).Append(')');
                return;
            case Type or MemberInfo or Delegate:
                sb.Append('<').Append(value.GetType().Name).Append('>');
                return;
            case sbyte or byte or short or ushort or int or uint or long or ulong
                or float or double or decimal:
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
        }

        if (depth >= MaxDepth)
        {
            sb.Append("<depth-limit>");
            return;
        }

        if (!value.GetType().IsValueType && !path.Add(value))
        {
            sb.Append("<cycle:").Append(value.GetType().Name).Append('>');
            return;
        }

        try
        {
            var type = value.GetType();
            if (value is ITuple tuple)
            {
                DumpTuple(tuple, sb, depth, path);
                return;
            }

            if (TryReadKeyValuePair(type, value, out var key, out var pairValue))
            {
                sb.Append("KeyValuePair(Key=");
                DumpValue(key, sb, depth + 1, path);
                sb.Append(", Value=");
                DumpValue(pairValue, sb, depth + 1, path);
                sb.Append(')');
                return;
            }

            switch (value)
            {
                case IDictionary dictionary:
                    DumpDictionary(dictionary, sb, depth, path);
                    return;
                case IEnumerable enumerable:
                    DumpEnumerable(enumerable, sb, depth, path);
                    return;
            }

            if (WalkedAssemblies.Contains(type.Assembly))
            {
                DumpMembers(type, value, sb, depth, path);
                return;
            }

            sb.Append('<').Append(StableTypeName(type)).Append('>');
        }
        finally
        {
            if (!value.GetType().IsValueType)
            {
                path.Remove(value);
            }
        }
    }

    private static void DumpTuple(ITuple tuple, StringBuilder sb, int depth, HashSet<object> path)
    {
        sb.Append(SimpleTypeName(tuple.GetType())).Append('(');
        for (var i = 0; i < tuple.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            DumpValue(tuple[i], sb, depth + 1, path);
        }

        sb.Append(')');
    }

    private static bool TryReadKeyValuePair(Type type, object value, out object? key, out object? pairValue)
    {
        key = null;
        pairValue = null;
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(KeyValuePair<,>))
        {
            return false;
        }

        key = type.GetProperty("Key")!.GetValue(value);
        pairValue = type.GetProperty("Value")!.GetValue(value);
        return true;
    }

    /// <summary>
    /// 生成不含程序集版本的类型名；泛型实参递归展开，避免记录随运行时版本漂移。
    /// </summary>
    private static string StableTypeName(Type type)
    {
        if (!type.IsGenericType)
        {
            return type.FullName ?? type.Name;
        }

        var name = SimpleTypeName(type);
        var prefix = type.Namespace is { Length: > 0 } ns ? ns + "." : "";
        var args = type.GetGenericArguments().Select(StableTypeName);
        return prefix + name + "<" + string.Join(", ", args) + ">";
    }

    private static string SimpleTypeName(Type type)
    {
        var name = type.Name;
        var tick = name.IndexOf('`');
        return tick >= 0 ? name[..tick] : name;
    }

    private static void DumpEnumerable(IEnumerable enumerable, StringBuilder sb, int depth, HashSet<object> path)
    {
        sb.Append('[');
        var first = true;
        foreach (var item in enumerable)
        {
            if (!first)
            {
                sb.Append(", ");
            }

            first = false;
            DumpValue(item, sb, depth + 1, path);
        }

        sb.Append(']');
    }

    private static void DumpDictionary(IDictionary dictionary, StringBuilder sb, int depth, HashSet<object> path)
    {
        var entries = new List<(string Key, object? Value)>(dictionary.Count);
        foreach (DictionaryEntry entry in dictionary)
        {
            var keyText = new StringBuilder();
            DumpValue(entry.Key, keyText, depth + 1, path);
            entries.Add((keyText.ToString(), entry.Value));
        }

        entries.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));

        sb.Append('{');
        var first = true;
        foreach (var (key, entryValue) in entries)
        {
            if (!first)
            {
                sb.Append(", ");
            }

            first = false;
            sb.Append(key).Append(": ");
            DumpValue(entryValue, sb, depth + 1, path);
        }

        sb.Append('}');
    }

    private static void DumpMembers(Type type, object value, StringBuilder sb, int depth, HashSet<object> path)
    {
        var members = new List<(string Name, Func<object?> Read, string Kind)>();
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;

        foreach (var field in type.GetFields(flags))
        {
            if (field.Name.Contains('<') || field.IsStatic || field.FieldType.IsPointer)
            {
                continue;
            }

            members.Add((field.Name, () => field.GetValue(value), "field"));
        }

        foreach (var property in type.GetProperties(flags))
        {
            if (property.GetIndexParameters().Length > 0 || property.GetGetMethod() is null || property.GetMethod!.IsStatic)
            {
                continue;
            }

            // public 字段与同名属性只记录一次（当前 AST 中不存在，防御未来重复）。
            if (members.Exists(m => m.Name == property.Name))
            {
                continue;
            }

            members.Add((property.Name, () => property.GetValue(value), "property"));
        }

        members.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

        sb.Append(type.Name).Append('{');
        var first = true;
        foreach (var (name, read, _) in members)
        {
            object? memberValue;
            try
            {
                memberValue = read();
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                if (!first)
                {
                    sb.Append(' ');
                }

                first = false;
                sb.Append(name).Append("=<throws:").Append(ex.GetType().Name).Append('>');
                continue;
            }

            // 新增的语法节点属性在未使用时不进入规范化记录，保持旧语料 AST 基线不漂移。
            if (name == "Initializers" && memberValue is null)
            {
                continue;
            }
            if (name == "IsRecord" && memberValue is false)
            {
                continue;
            }
            if (name == "RecordType" && memberValue is null)
            {
                continue;
            }
            if (name == "RecordFields" && memberValue is ICollection { Count: 0 })
            {
                continue;
            }
            if (name == "NamedArgs" && memberValue is null or ICollection { Count: 0 })
            {
                continue;
            }
            if (name == "IsUnion" && memberValue is false)
            {
                continue;
            }
            if (name == "UnionTags" && memberValue is ICollection { Count: 0 })
            {
                continue;
            }
            if (name == "UnionPattern" && memberValue is null)
            {
                continue;
            }

            if (!first)
            {
                sb.Append(' ');
            }

            first = false;
            sb.Append(name).Append('=');
            DumpValue(memberValue, sb, depth + 1, path);
        }

        sb.Append('}');
    }
}

/// <summary>比较两条记录并定位首个差异位置。</summary>
internal static class ParserRecordDiff
{
    public static string Describe(string expected, string actual)
    {
        var expectedLines = expected.Split('\n');
        var actualLines = actual.Split('\n');
        var max = Math.Max(expectedLines.Length, actualLines.Length);
        for (var i = 0; i < max; i++)
        {
            var expectedLine = i < expectedLines.Length ? expectedLines[i] : "<missing>";
            var actualLine = i < actualLines.Length ? actualLines[i] : "<missing>";
            if (string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                continue;
            }

            var sb = new StringBuilder();
            sb.Append("首个差异在第 ").Append(i + 1).Append(" 行：\n");
            sb.Append("  期望: ").Append(Truncate(expectedLine)).Append('\n');
            sb.Append("  实际: ").Append(Truncate(actualLine)).Append('\n');
            if (expectedLine.Length != actualLine.Length)
            {
                sb.Append("  长度: 期望 ").Append(expectedLine.Length).Append(" / 实际 ")
                    .Append(actualLine.Length).Append('\n');
            }

            var limit = Math.Min(expectedLine.Length, actualLine.Length);
            for (var c = 0; c < limit; c++)
            {
                if (expectedLine[c] == actualLine[c])
                {
                    continue;
                }

                sb.Append("  首次字符差异: 列 ").Append(c).Append(" 期望 '")
                    .Append(DescribeChar(expectedLine[c])).Append("' 实际 '")
                    .Append(DescribeChar(actualLine[c])).Append("'\n");
                sb.Append("  期望片段: ").Append(Truncate(expectedLine, Math.Max(0, c - 30), 90)).Append('\n');
                sb.Append("  实际片段: ").Append(Truncate(actualLine, Math.Max(0, c - 30), 90)).Append('\n');
                break;
            }

            return sb.ToString();
        }

        return "记录内容相同。";
    }

    private static string DescribeChar(char c) =>
        char.IsControl(c) ? "\\u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture) : c.ToString();

    private static string Truncate(string line, int start = 0, int length = 240)
    {
        if (start >= line.Length)
        {
            return "<空>";
        }

        var take = Math.Min(length, line.Length - start);
        var text = line.Substring(start, take);
        return start > 0 || take < line.Length - start ? "…" + text + "…" : text;
    }
}
