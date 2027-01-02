using System.Globalization;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.Execution;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private static List<string> CollectMatchCaseBindings(MatchCase matchCase)
    {
        var names = new List<string>();
        switch (matchCase.Type)
        {
            case PatternType.VariableBinding:
            case PatternType.TypeMatch:
                if (!string.IsNullOrEmpty(matchCase.BindingVariable) && matchCase.BindingVariable != "_")
                {
                    names.Add(matchCase.BindingVariable!);
                }
                break;

            case PatternType.Tuple:
                if (matchCase.TuplePattern is not null)
                {
                    foreach (var element in matchCase.TuplePattern.Elements)
                    {
                        if (!element.IsWildcard && !string.IsNullOrEmpty(element.Variable) &&
                            element.Variable != "_")
                        {
                            names.Add(element.Variable);
                        }
                    }
                }
                break;

            case PatternType.Object:
                if (matchCase.ObjectPattern is not null)
                {
                    names.AddRange(StructuralPatternRuntime.CollectBindingNames(matchCase.ObjectPattern));
                }
                break;

            case PatternType.List:
                if (matchCase.ListPattern is not null)
                {
                    names.AddRange(StructuralPatternRuntime.CollectBindingNames(matchCase.ListPattern));
                }
                break;

            case PatternType.Union:
                if (matchCase.UnionPattern is not null)
                {
                    names.AddRange(StructuralPatternRuntime.CollectBindingNames(matchCase.UnionPattern));
                }
                break;

            case PatternType.Value:
                if (matchCase.UnionPattern is not null)
                {
                    names.AddRange(StructuralPatternRuntime.CollectBindingNames(matchCase.UnionPattern));
                }
                break;

            case PatternType.Or:
                if (matchCase.OrPattern is not null)
                {
                    names.AddRange(StructuralPatternRuntime.CollectBindingNames(matchCase.OrPattern));
                }
                break;
        }

        return names;
    }

    private static string EmitTypeArgumentArray(IReadOnlyList<string> typeArguments)
    {
        if (typeArguments.Count == 0)
        {
            return "global::System.Array.Empty<string>()";
        }

        return "new string[] { " +
               string.Join(", ", typeArguments.Select(CSharpLiteralEncoder.String)) + " }";
    }

    private static string EmitStructuralLiteral(object? value)
    {
        return value switch
        {
            null => "null",
            bool boolValue => boolValue ? "true" : "false",
            long longValue => longValue.ToString(CultureInfo.InvariantCulture) + "L",
            int intValue => intValue.ToString(CultureInfo.InvariantCulture),
            double doubleValue => CSharpLiteralEncoder.Double(doubleValue),
            string stringValue => CSharpLiteralEncoder.String(stringValue),
            char charValue => CSharpLiteralEncoder.Char(charValue),
            _ => throw new CompilerException($"结构模式字面量不支持类型 {value.GetType().Name}", new SourcePosition())
        };
    }
}
