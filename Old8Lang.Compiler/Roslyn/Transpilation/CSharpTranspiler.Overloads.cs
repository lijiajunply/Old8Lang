using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private const string OverloadResolver = "global::Old8Lang.Runtime.IlSupport.IlOverloadResolver";
    private const string OverloadCandidateType = "global::Old8Lang.Runtime.IlSupport.IlOverloadCandidate";

    private static string? OverloadParameterType(string? annotation, IReadOnlyList<string>? genericParameters)
    {
        var normalized = NormalizeAnnotation(Old8Lang.TypeSystem.TypeAliasRuntime.ExpandAnnotation(annotation));
        if (normalized is null) return null;
        if (normalized.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized["const ".Length..].Trim();
        }

        if (normalized is "" or "any" or "object" or "dynamic") return null;
        if (genericParameters is { Count: > 0 } && genericParameters.Any(parameter =>
                ContainsTypeToken(normalized, parameter)))
        {
            return null;
        }

        return normalized;
    }

    private static bool ContainsTypeToken(string annotation, string token)
    {
        var index = 0;
        while (index <= annotation.Length - token.Length)
        {
            var found = annotation.IndexOf(token, index, StringComparison.Ordinal);
            if (found < 0) return false;
            var before = found == 0 || !IsIdentifierChar(annotation[found - 1]);
            var afterIndex = found + token.Length;
            var after = afterIndex >= annotation.Length || !IsIdentifierChar(annotation[afterIndex]);
            if (before && after) return true;
            index = found + 1;
        }

        return false;
    }

    private static bool IsIdentifierChar(char value) => char.IsLetterOrDigit(value) || value == '_';

    private static string EmitOverloadCandidate(
        IReadOnlyList<LangId> parameters,
        IReadOnlyList<string>? genericParameters,
        string invoker)
    {
        var names = string.Join(", ", parameters.Select(parameter => CSharpLiteralEncoder.String(parameter.IdName)));
        var types = string.Join(", ", parameters.Select(parameter =>
        {
            var type = OverloadParameterType(parameter.AssumptionType, genericParameters);
            return type is null ? "null" : CSharpLiteralEncoder.String(type);
        }));
        var optional = string.Join(", ", parameters.Select(parameter =>
            HasRealDefaultValue(parameter) ? "true" : "false"));
        var hasParams = parameters.Any(static parameter => parameter.IsParams);
        var isGeneric = genericParameters is { Count: > 0 };
        return $"new {OverloadCandidateType}(" +
               $"new string[] {{ {names} }}, new string?[] {{ {types} }}, " +
               $"new bool[] {{ {optional} }}, {(hasParams ? "true" : "false")}, " +
               $"{(isGeneric ? "true" : "false")}, {invoker})";
    }

    private string EmitOverloadResolverCall(
        string name,
        SourcePosition position,
        IEnumerable<string> candidates,
        string callArgumentsExpression)
    {
        return $"{OverloadResolver}.Invoke({CSharpLiteralEncoder.String(name)}, " +
               $"{PositionExpression(position)}, " +
               $"new {OverloadCandidateType}[] {{ {string.Join(", ", candidates)} }}, " +
               $"{callArgumentsExpression})";
    }

    private string EmitMethodOverloadCall(
        string name,
        SourcePosition position,
        IReadOnlyList<FunctionDecl> methods,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        Func<FunctionDecl, string> targetSelector)
    {
        var candidates = methods.Select(function => EmitOverloadCandidate(
            function.Parameters, function.GenericParameters,
            $"__call => {targetSelector(function)}(__call)"));
        return "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
               EmitOverloadResolverCall(name, position, candidates,
                   EmitCallArguments(arguments, namedArguments, position)) + ")";
    }

    private string EmitMethodOverloadCall(
        string name,
        SourcePosition position,
        IReadOnlyList<ClassMethodDecl> methods,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        Func<ClassMethodDecl, string> targetSelector)
    {
        var candidates = methods.Select(method => EmitOverloadCandidate(
            method.Syntax.Parameters,
            method.Syntax.GenericParameters?.Select(static parameter => parameter.Name).ToArray(),
            $"__call => {targetSelector(method)}(__call)"));
        return "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
               EmitOverloadResolverCall(name, position, candidates,
                   EmitCallArguments(arguments, namedArguments, position)) + ")";
    }

    private string EmitOverloadedFunctionValue(string name, IReadOnlyList<FunctionDecl> functions)
    {
        var candidates = functions.Select(function => EmitOverloadCandidate(
            function.Parameters, function.GenericParameters,
            $"__call => {_globalPrefix}{function.CSharpName}(__call)"));
        var parameters = functions[0].Parameters;
        var names = string.Join(", ", parameters.Select(parameter => CSharpLiteralEncoder.String(parameter.IdName)));
        var hasParams = parameters.Any(static parameter => parameter.IsParams);
        var hasDefaults = parameters.Any(static parameter => HasRealDefaultValue(parameter));
        var isGeneric = functions.Any(static function => function.GenericParameters is { Count: > 0 });
        var parameterTypes = parameters.Select(static parameter =>
            CSharpLiteralEncoder.String(parameter.AssumptionType ?? string.Empty));
        var isGenerator = functions.Any(function => ContainsYield(function.Body));
        var optionalFlags = string.Join(", ", parameters.Select(parameter =>
            HasRealDefaultValue(parameter) ? "true" : "false"));
        var returnType = string.IsNullOrWhiteSpace(functions[0].ReturnAnnotation)
            ? "null"
            : CSharpLiteralEncoder.String(functions[0].ReturnAnnotation!);
        return $"new global::Old8Lang.Runtime.IlSupport.IlCallable(" +
               $"{CSharpLiteralEncoder.String(name)}, new string[] {{ {names} }}, " +
               $"{(hasParams ? "true" : "false")}, " +
               $"__call => {EmitOverloadResolverCall(name, default, candidates, "__call")}, " +
               $"{(hasDefaults ? "true" : "false")}, {(isGeneric ? "true" : "false")}, false, " +
               $"new string[] {{ {string.Join(", ", parameterTypes)} }}, {returnType}, null, " +
               $"new bool[] {{ {optionalFlags} }}, {(isGenerator ? "true" : "false")})";
    }

    private string EmitClassMethodOverloadInvocation(
        string name,
        SourcePosition position,
        IReadOnlyList<ClassMethodDecl> methods,
        string receiverPrefix,
        string callArgumentsExpression)
    {
        var candidates = methods.Select(method => EmitOverloadCandidate(
            method.Syntax.Parameters,
            method.Syntax.GenericParameters?.Select(static parameter => parameter.Name).ToArray(),
            $"__call => {receiverPrefix}{method.CSharpMethodName}(__call)"));
        return EmitOverloadResolverCall(name, position, candidates, callArgumentsExpression);
    }
}
