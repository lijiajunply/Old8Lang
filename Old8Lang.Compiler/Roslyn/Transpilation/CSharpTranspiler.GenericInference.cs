using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void ValidateGenericCallInference(FunctionDecl decl, IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments, SourcePosition position)
    {
        var genericParameters = decl.GenericParameters!;
        var bound = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < decl.Parameters.Count; index++)
        {
            var parameter = decl.Parameters[index];
            if (string.IsNullOrWhiteSpace(parameter.AssumptionType)) continue;
            LangExpression? argument = index < arguments.Count
                ? arguments[index]
                : namedArguments.FirstOrDefault(named => named.Name == parameter.IdName)?.Value;
            if (argument is null) continue;
            var argumentType = InferKnownArgumentType(argument);
            var isFunctionParameter = IsFunctionTypeAnnotation(parameter.AssumptionType!);
            if (argumentType is null && isFunctionParameter) continue;
            foreach (var genericName in genericParameters)
            {
                if (ContainsGenericTypeToken(parameter.AssumptionType!, genericName))
                {
                    bound.Add(genericName);
                }
            }
        }

        if (genericParameters.All(bound.Contains)) return;
        throw new TypeError(position, "可推断的泛型实参", "无法推断",
            $"无法推断泛型函数 '{decl.Name}' 的类型实参");
    }

    private string? InferKnownArgumentType(LangExpression expression)
    {
        switch (expression)
        {
            case ScalarLiteralExpression literal:
                return literal.Kind switch
                {
                    LiteralKind.Int => "int",
                    LiteralKind.Double => "double",
                    LiteralKind.Bool => "bool",
                    LiteralKind.String or LiteralKind.RawString => "string",
                    LiteralKind.Char => "char",
                    _ => "object"
                };
            case LambdaExpression:
                return "function";
            case LangId id:
                if (FindLocal(id.IdName) is { } local)
                {
                    return string.IsNullOrWhiteSpace(local.AnnotationText) ? null : local.AnnotationText;
                }

                if (_topLevelAnnotations.TryGetValue(id.IdName, out var annotation) &&
                    !string.IsNullOrWhiteSpace(annotation))
                {
                    return annotation;
                }

                if (_plan.TopLevel.TryGetValue(id.IdName, out var slot) && slot.CSharpType != "object?")
                {
                    return slot.CSharpType;
                }

                if (_topLevelClassTypes.TryGetValue(id.IdName, out var className)) return className;
                return null;
            case CallExpression call:
                return KnownReturnAnnotation(call.Id.IdName);
            case FunctionCallExpression { FunctionExpression: LangId functionId }:
                return KnownReturnAnnotation(functionId.IdName);
            case Operation operation:
                return operation.Opera switch
                {
                    Old8Lang.LangParser.LangTokenType.Plus or Old8Lang.LangParser.LangTokenType.Minus
                        or Old8Lang.LangParser.LangTokenType.Star or Old8Lang.LangParser.LangTokenType.Slash => "number",
                    _ => null
                };
            default:
                return null;
        }
    }

    private static bool IsFunctionTypeAnnotation(string annotation) =>
        annotation.Contains("function", StringComparison.OrdinalIgnoreCase) ||
        annotation.Contains("->", StringComparison.Ordinal);

    private string? KnownReturnAnnotation(string name)
    {
        var functions = FindFunctions(name);
        if (functions.Count == 0) return null;
        return string.IsNullOrWhiteSpace(functions[0].ReturnAnnotation) ? "object" : functions[0].ReturnAnnotation;
    }

    private static bool ContainsGenericTypeToken(string annotation, string token)
    {
        for (var index = 0; index < annotation.Length; index++)
        {
            if (!char.IsLetter(annotation[index]) && annotation[index] != '_') continue;
            var start = index;
            while (index < annotation.Length && (char.IsLetterOrDigit(annotation[index]) || annotation[index] == '_'))
            {
                index++;
            }

            if (string.Equals(annotation[start..index], token, StringComparison.Ordinal)) return true;
        }

        return false;
    }
}
