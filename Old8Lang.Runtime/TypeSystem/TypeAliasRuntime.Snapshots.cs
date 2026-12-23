using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.TypeSystem;

public static partial class TypeAliasRuntime
{
    /// <summary>导出当前别名表（供字节码/编译产物快照跨进程恢复）。</summary>
    public static IReadOnlyList<AliasInfo> ExportAliases() => [.. Aliases.Values];

    /// <summary>以产物快照替换当前别名表；同一声明身份重复导入幂等，不同声明同名冲突时报错。</summary>
    public static void ImportAliases(IEnumerable<AliasInfo> aliases)
    {
        var next = new Dictionary<string, AliasInfo>(StringComparer.Ordinal);
        foreach (var info in aliases)
        {
            var key = string.IsNullOrEmpty(info.Key) ? info.Name : info.Key;
            if (next.TryGetValue(key, out var existing) &&
                string.Equals(existing.Identity, info.Identity, StringComparison.Ordinal))
                continue;
            AddAliasWithConflictCheck(next, key, info with { Key = key });
        }

        PublishAliases(next);
    }

    /// <summary>把精化谓词 AST 规范化为语言源码文本（用于产物内嵌别名快照恢复）。</summary>
    public static string FormatRefinement(LangExpression expression)
    {
        switch (expression)
        {
            case ScalarLiteralExpression literal:
                return literal.Kind switch
                {
                    Old8Lang.Syntax.LiteralKind.Bool => (bool)literal.LiteralValue! ? "true" : "false",
                    Old8Lang.Syntax.LiteralKind.Int =>
                        Convert.ToInt32(literal.LiteralValue).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Old8Lang.Syntax.LiteralKind.Double =>
                        Convert.ToDouble(literal.LiteralValue).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    _ => literal.ToString() ?? string.Empty
                };
            case LangId id:
                return id.IdName;
            case ChainedComparisonExpression chain:
            {
                var text = new StringBuilder("(");
                for (var index = 0; index < chain.Operands.Count; index++)
                {
                    if (index > 0) text.Append(' ').Append(OperatorText(chain.Operators[index - 1])).Append(' ');
                    text.Append(FormatRefinement(chain.Operands[index]));
                }
                return text.Append(')').ToString();
            }
            case Operation operation:
                if (operation.Left is null)
                {
                    var unary = operation.Opera switch
                    {
                        LangTokenType.Minus => "-",
                        LangTokenType.Exclamation or LangTokenType.Not => "not ",
                        _ => string.Empty
                    };
                    return $"{unary}({FormatRefinement(operation.Right!)})";
                }
                return $"({FormatRefinement(operation.Left)} {OperatorText(operation.Opera)} {FormatRefinement(operation.Right!)})";
            default:
                return expression.ToString() ?? string.Empty;
        }
    }

    private static string OperatorText(LangTokenType token) => token switch
    {
        LangTokenType.Plus => "+",
        LangTokenType.Minus => "-",
        LangTokenType.Star => "*",
        LangTokenType.Equals => "==",
        LangTokenType.NotEquals => "!=",
        LangTokenType.LessThan => "<",
        LangTokenType.LessThanEquals => "<=",
        LangTokenType.GreaterThan => ">",
        LangTokenType.GreaterThanEquals => ">=",
        LangTokenType.And => "and",
        LangTokenType.Or => "or",
        _ => token.ToString()
    };

    /// <summary>把精化谓词文本重新解析为表达式（用于产物别名表恢复）。</summary>
    internal static LangExpression ParseRefinement(string text, SourcePosition position)
    {
        var tokens = LangTokenizer.Tokenize(text);
        var parser = new LangParser.LangParser(tokens, text, position.FileName);
        return parser.ParseExpressionEntry();
    }
}

public static partial class TypeAliasRuntime
{
    /// <summary>可序列化的别名描述（供生成目标语言产物内嵌登记）。</summary>
    public sealed record AliasDescriptor(
        string Key,
        string Name,
        string[] TypeParameters,
        string TargetType,
        LiteralDescriptor[] Literals,
        string[] BroadTypes,
        string? RefinementText,
        bool IsDistinct,
        string? BaseType,
        string Identity,
        int Line,
        int Column,
        string? FileName);

    public sealed record LiteralDescriptor(
        int Kind,
        string? ValueText,
        int Line,
        int Column,
        string? FileName);

    public static void ImportAliasDescriptors(IReadOnlyList<AliasDescriptor> descriptors)
    {
        var aliases = new List<AliasInfo>(descriptors.Count);
        foreach (var descriptor in descriptors)
        {
            var position = new SourcePosition(descriptor.Line, descriptor.Column, descriptor.FileName);
            var literals = new List<TypeAliasLiteralConstraint>(descriptor.Literals.Length);
            foreach (var literal in descriptor.Literals)
            {
                var kind = (Old8Lang.Syntax.LiteralKind)literal.Kind;
                object? value = kind switch
                {
                    Old8Lang.Syntax.LiteralKind.Int => int.Parse(literal.ValueText ?? "0",
                        System.Globalization.CultureInfo.InvariantCulture),
                    Old8Lang.Syntax.LiteralKind.Bool => bool.Parse(literal.ValueText ?? "false"),
                    Old8Lang.Syntax.LiteralKind.String => literal.ValueText ?? string.Empty,
                    _ => literal.ValueText
                };
                literals.Add(new TypeAliasLiteralConstraint(kind, value,
                    new SourcePosition(literal.Line, literal.Column, literal.FileName)));
            }

            LangExpression? refinement = descriptor.RefinementText is null
                ? null
                : ParseRefinement(descriptor.RefinementText, position);
            aliases.Add(new AliasInfo(descriptor.Name, descriptor.TypeParameters, descriptor.TargetType,
                literals, descriptor.BroadTypes, refinement, descriptor.IsDistinct, descriptor.BaseType,
                descriptor.Identity, position)
            {
                Key = descriptor.Key
            });
        }

        ImportAliases(aliases);
    }
}
