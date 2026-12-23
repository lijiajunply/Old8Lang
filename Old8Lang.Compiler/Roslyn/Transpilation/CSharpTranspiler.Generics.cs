using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private const string GenericIntrinsics = "global::Old8Lang.Runtime.IlSupport.IlGenericIntrinsics";

    private static string EmitGenericConstraintArray(IReadOnlyList<GenericParameter>? parameters)
    {
        if (parameters is not { Count: > 0 })
        {
            return "global::System.Array.Empty<string>()";
        }

        var values = parameters.Select(parameter =>
        {
            var constraints = parameter.StructuredConstraints is { Count: > 0 }
                ? parameter.StructuredConstraints.Select(static constraint => constraint.ToString())
                : parameter.Constraints ?? [];
            return CSharpLiteralEncoder.String(string.Join('|', constraints));
        });
        return $"new string[] {{ {string.Join(", ", values)} }}";
    }

    private static string EmitGenericTypeArray(IReadOnlyList<string>? typeArguments)
    {
        if (typeArguments is not { Count: > 0 })
        {
            return "global::System.Array.Empty<string>()";
        }

        return $"new string[] {{ {string.Join(", ", typeArguments.Select(CSharpLiteralEncoder.String))} }}";
    }

    private static string EmitGenericParameterNameArray(IReadOnlyList<string>? parameters)
    {
        if (parameters is not { Count: > 0 })
        {
            return "global::System.Array.Empty<string>()";
        }

        return $"new string[] {{ {string.Join(", ", parameters.Select(CSharpLiteralEncoder.String))} }}";
    }

    private static string? GenericParameterAnnotation(string? annotation)
    {
        var normalized = NormalizeAnnotation(annotation);
        if (normalized is null) return null;
        if (normalized.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized["const ".Length..].Trim();
        }

        return normalized is "" or "any" or "object" or "dynamic" ? null : normalized;
    }

    private string EmitGenericValidateCall(
        string name,
        IReadOnlyList<LangId> parameters,
        IReadOnlyList<GenericParameter>? genericParameterDecls,
        IReadOnlyList<string>? genericNames,
        IReadOnlyList<string>? typeArguments,
        string callExpression,
        SourcePosition position,
        string? inferredTarget = null,
        string? returnAnnotation = null)
    {
        var parameterNames = string.Join(", ", parameters.Select(parameter =>
            CSharpLiteralEncoder.String(parameter.IdName)));
        var parameterTypes = string.Join(", ", parameters.Select(parameter =>
        {
            var annotation = GenericParameterAnnotation(parameter.AssumptionType);
            return annotation is null ? "null" : CSharpLiteralEncoder.String(annotation);
        }));
        var optional = string.Join(", ", parameters.Select(parameter =>
            HasRealDefaultValue(parameter) ? "true" : "false"));
        var hasParams = parameters.Any(static parameter => parameter.IsParams);
        var genericNamesArray = EmitGenericParameterNameArray(genericNames);
        var constraints = EmitGenericConstraintArray(genericParameterDecls);
        var method = inferredTarget is null ? "ValidateCall" : "InvokeInferred";
        var extra = inferredTarget is null ? "" : $", {CSharpLiteralEncoder.String(returnAnnotation ?? "")}, {inferredTarget}";
        if (inferredTarget is not null)
            typeArguments = [.. genericParameterDecls!.Select(static p => p.DefaultType ?? "")];
        return $"{GenericIntrinsics}.{method}(" +
               $"{CSharpLiteralEncoder.String(name)}, {genericNamesArray}, " +
               $"{EmitGenericTypeArray(typeArguments)}, {constraints}, " +
               $"new string[] {{ {parameterNames} }}, new string?[] {{ {parameterTypes} }}, " +
               $"new bool[] {{ {optional} }}, {(hasParams ? "true" : "false")}, " +
               $"{callExpression}, {_managerExpression}, {PositionExpression(position)}{extra})";
    }

    private string EmitInferredGenericCall(FunctionDecl function, string target,
        IReadOnlyList<LangExpression> arguments, IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position)
    {
        var inferred = EmitGenericValidateCall(function.Name, function.Parameters, function.GenericParameterDecls,
            function.GenericParameters, null, EmitCallArguments(arguments, namedArguments, position), position,
            target, function.ReturnAnnotation);
        return function.IsAsync && !ContainsYield(function.Body)
            ? $"global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult({inferred})"
            : inferred;
    }

    private string EmitValidatedGenericCall(
        FunctionDecl decl,
        string target,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        IReadOnlyList<string> typeArguments)
    {
        var validated = EmitGenericValidateCall(decl.Name, decl.Parameters, decl.GenericParameterDecls,
            decl.GenericParameters, typeArguments, EmitCallArguments(arguments, namedArguments, position), position);
        var call = $"{target}({validated})";
        var isAsyncCall = decl.IsAsync && !ContainsYield(decl.Body);
        if (string.IsNullOrWhiteSpace(decl.ReturnAnnotation))
        {
            return isAsyncCall
                ? $"global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult({call})"
                : call;
        }

        var completed = $"{GenericIntrinsics}.CompleteResult(" +
                        $"{CSharpLiteralEncoder.String(decl.Name)}, " +
                        $"{CSharpLiteralEncoder.String(decl.ReturnAnnotation!)}, {call}, " +
                        $"{EmitGenericParameterNameArray(decl.GenericParameters)}, " +
                        $"{EmitGenericTypeArray(typeArguments)}, {PositionExpression(position)})";
        return isAsyncCall
            ? $"global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult({completed})"
            : completed;
    }

    private string EmitGenericConstructorCall(
        ClassDecl decl,
        string target,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        IReadOnlyList<string> typeArguments,
        SourcePosition position,
        bool skipRequiredValidation,
        IReadOnlyList<ObjectInitializerMember>? initializers)
    {
        var initMethods = CollectClassMethods(decl, "init", false);
        var init = initMethods.FirstOrDefault(method => method.Syntax.Parameters.Count == arguments.Count)
                   ?? initMethods.FirstOrDefault();
        var parameters = init?.Syntax.Parameters ?? [];
        var genericParameters = decl.Node.Syntax.GenericParameters;
        var genericNames = genericParameters?.Select(static parameter => parameter.Name).ToArray();
        var callExpression = EmitCallArguments(arguments, namedArguments, position);
        var validated = EmitGenericValidateCall(decl.Name, parameters, genericParameters, genericNames,
            typeArguments, callExpression, position);
        var call = $"{target}({validated}{(skipRequiredValidation ? ", true" : string.Empty)})";
        return EmitObjectInitializer(call, initializers, position);
    }

    private string WrapClassTypeArguments(ClassDecl decl, IReadOnlyList<string>? typeArguments, string expression)
    {
        var genericParameters = decl.Node.Syntax.GenericParameters;
        if (genericParameters is not { Count: > 0 }) return expression;
        if (typeArguments is { Count: > 0 })
        {
            var constraints = EmitGenericConstraintArray(genericParameters);
            return $"{GenericIntrinsics}.WithTypeArguments(" +
                   $"{CSharpLiteralEncoder.String(decl.Name)}, {EmitGenericParameterNameArray([.. genericParameters.Select(static parameter => parameter.Name)])}, " +
                   $"{EmitGenericTypeArray(typeArguments)}, {constraints}, " +
                   $"{_managerExpression}, {PositionExpression(decl.Node.Syntax.Position)}, () => {expression})";
        }

        if (!genericParameters.Any(static parameter => parameter.HasConstraints)) return expression;
        var objectConstraints = EmitGenericConstraintArray(genericParameters);
        return $"{GenericIntrinsics}.WithDefaultObjectSpecialization(" +
               $"{CSharpLiteralEncoder.String(decl.Name)}, " +
               $"{EmitGenericParameterNameArray([.. genericParameters.Select(static parameter => parameter.Name)])}, " +
               $"{objectConstraints}, {_managerExpression}, " +
               $"{PositionExpression(decl.Node.Syntax.Position)}, () => {expression})";
    }

    private ClassDecl? ResolveClassForUnionPattern(string typeName)
    {
        if (_imports.Classes.TryGetValue(typeName, out var symbol))
        {
            var imported = _classOrder.FirstOrDefault(candidate =>
                string.Equals(candidate.ModulePrefix, symbol.ModulePrefix, StringComparison.Ordinal) &&
                string.Equals(candidate.Name, symbol.Name, StringComparison.Ordinal));
            if (imported is not null) return imported;
        }

        if (_classes.TryGetValue(typeName, out var local) && !local.IsExternal)
        {
            return local;
        }

        var dot = typeName.LastIndexOf('.');
        if (dot > 0)
        {
            var prefix = typeName[..dot];
            var name = typeName[(dot + 1)..];
            if (_imports.ModuleAliases.TryGetValue(prefix, out var moduleRef))
            {
                var imported = _classOrder.FirstOrDefault(candidate =>
                    string.Equals(candidate.ModulePrefix, moduleRef.ModulePrefix, StringComparison.Ordinal) &&
                    string.Equals(candidate.Name, name, StringComparison.Ordinal));
                if (imported is not null) return imported;
            }
        }

        return null;
    }

    private string? EmitUnionPatternIdentity(string typeName)
    {
        var decl = ResolveClassForUnionPattern(typeName);
        if (decl is null) return null;
        return $"global::Old8Lang.Execution.UnionRuntime.CreateDeclarationIdentity(" +
               $"{PositionExpression(decl.Node.Syntax.Position)}, {CSharpLiteralEncoder.String(decl.Name)}).ToString()!";
    }
}
