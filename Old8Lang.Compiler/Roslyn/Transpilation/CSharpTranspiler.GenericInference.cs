using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void ValidateGenericCallInference(FunctionDecl decl, IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments, SourcePosition position)
    {
        var genericParameters = decl.GenericParameters!;
        var genericNames = genericParameters.ToHashSet(StringComparer.Ordinal);
        var constraints = new List<(string Pattern, ITypeInfo ActualType)>();
        var unknownEvidence = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < decl.Parameters.Count; index++)
        {
            var parameter = decl.Parameters[index];
            if (string.IsNullOrWhiteSpace(parameter.AssumptionType)) continue;
            LangExpression? argument = index < arguments.Count
                ? arguments[index]
                : namedArguments.FirstOrDefault(named => named.Name == parameter.IdName)?.Value;
            if (argument is null) continue;

            var referenced = genericParameters
                .Where(name => ContainsGenericTypeToken(parameter.AssumptionType!, name))
                .ToList();
            if (referenced.Count == 0) continue;

            var argumentType = InferKnownArgumentType(argument);
            var isFunctionParameter = IsFunctionTypeAnnotation(parameter.AssumptionType!);
            if (argumentType is null)
            {
                // 只有形参注解本身就是类型参数（T / T?）时才保留运行期推断证据，
                // 嵌套形状（list<T>、function<T, U>）缺少实参类型时与共享推断一样保守拒绝。
                if (IsSimpleGenericParameterAnnotation(parameter.AssumptionType!, genericNames))
                    unknownEvidence.UnionWith(referenced);
                continue;
            }

            // 宽泛的函数/object/number 或箭头函数注解沿用运行期推断，不据此制造冲突。
            var usableType = argumentType is not ("object" or "number" or "function" or "any" or "dynamic") &&
                             !genericNames.Contains(argumentType) &&
                             !argumentType.Contains('|') && !argumentType.Contains('&') &&
                             !(isFunctionParameter && parameter.AssumptionType!.Contains("->", StringComparison.Ordinal));
            if (!usableType)
            {
                unknownEvidence.UnionWith(referenced);
                continue;
            }

            constraints.Add((parameter.AssumptionType!, new PrimitiveTypeInfo(argumentType)));
        }

        var inference = new GenericTypeInference(
            new TypeAnnotationManager(new Old8Lang.Interpreter.VariateManager()));
        var mapping = constraints.Count == 0
            ? new Dictionary<string, ITypeInfo>(StringComparer.Ordinal)
            : inference.InferTypeArgumentsFromPatterns(constraints);
        if (mapping is null)
        {
            throw new TypeError(position, "一致的泛型实参", "无法推断",
                $"无法推断泛型函数 '{decl.Name}' 的类型实参");
        }

        if (decl.GenericParameterDecls is { Count: > 0 } declarations)
        {
            foreach (var parameter in declarations)
            {
                if (parameter.DefaultType is not null && !mapping.ContainsKey(parameter.Name))
                    mapping[parameter.Name] = new PrimitiveTypeInfo(parameter.DefaultType);
            }
        }

        var inferred = genericNames.Where(name =>
            mapping.ContainsKey(name) || unknownEvidence.Contains(name)).ToHashSet(StringComparer.Ordinal);
        if (genericNames.All(inferred.Contains)) return;
        throw new TypeError(position, "可推断的泛型实参", "无法推断",
            $"无法推断泛型函数 '{decl.Name}' 的类型实参");
    }

    private static bool IsSimpleGenericParameterAnnotation(string annotation,
        IReadOnlySet<string> genericNames)
    {
        var text = annotation.Trim();
        if (text.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            text = text[6..].Trim();
        if (text.EndsWith('?')) text = text[..^1].Trim();
        return genericNames.Contains(text);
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
