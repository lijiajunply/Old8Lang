using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Lowering;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private string EmitFunctionValueReference(FunctionDecl decl)
    {
        if (decl.Decorators is { Count: > 0 } && !decl.IsLocal)
        {
            return _globalPrefix + DecoratedFieldName(decl.Name);
        }

        return EmitRawFunctionValueReference(decl);
    }

    private string EmitRawFunctionValueReference(FunctionDecl decl)
    {
        if (UsesFixedEntry(decl)) return EmitFixedCallable(decl);
        var names = decl.Parameters.Select(static parameter => CSharpLiteralEncoder.String(parameter.IdName));
        var parameterTypes = decl.Parameters.Select(static parameter =>
            CSharpLiteralEncoder.String(parameter.AssumptionType ?? string.Empty));
        var hasParams = decl.Parameters.Any(static parameter => parameter.IsParams);
        var target = decl.IsLocal ? decl.CSharpName : _globalPrefix + decl.CSharpName;
        var invoker = decl.IsAsync
            ? $"new global::System.Func<global::Old8Lang.Runtime.IlSupport.IlCallArguments, object?>(__call => {target}(__call))"
            : $"new global::System.Func<global::Old8Lang.Runtime.IlSupport.IlCallArguments, object?>({target})";
        var displayName = decl.IsLambda ? "<lambda>" : decl.Name;
        var hasDefaultParams = decl.Parameters.Any(static parameter => HasRealDefaultValue(parameter));
        var isGeneric = decl.GenericParameters is { Count: > 0 };
        var isGenerator = ContainsYield(decl.Body);
        var optionalFlags = string.Join(", ", decl.Parameters.Select(parameter =>
            HasRealDefaultValue(parameter) ? "true" : "false"));
        var returnType = string.IsNullOrWhiteSpace(decl.ReturnAnnotation)
            ? "null"
            : CSharpLiteralEncoder.String(decl.ReturnAnnotation!);
        return $"new global::Old8Lang.Runtime.IlSupport.IlCallable(" +
               $"{CSharpLiteralEncoder.String(displayName)}, " +
               $"new string[] {{ {string.Join(", ", names)} }}, {(hasParams ? "true" : "false")}, {invoker}, " +
               $"{(hasDefaultParams ? "true" : "false")}, {(isGeneric ? "true" : "false")}, " +
               $"{(decl.IsAsync ? "true" : "false")}, " +
               $"new string[] {{ {string.Join(", ", parameterTypes)} }}, {returnType}, null, " +
               $"new bool[] {{ {optionalFlags} }}, {(isGenerator ? "true" : "false")})";
    }

    private void EmitThrow(CSharpSourceWriter writer, ThrowStatement statement)
    {
        if (statement.IsBare)
        {
            writer.WriteLine(
                $"throw global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.Rethrow(" +
                $"{RuntimePositionExpression(statement.Position)});");
            return;
        }

        var value = EmitExpression(statement.Expression!);
        var cause = statement.CauseExpression is null ? "null" : EmitExpression(statement.CauseExpression);
        writer.WriteLine(
            $"throw global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.Throw(" +
            $"{value}, {cause}, {(statement.HasExplicitCause ? "true" : "false")}, " +
            $"{RuntimePositionExpression(statement.Position)});");
    }
}
