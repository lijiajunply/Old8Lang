using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private string DecoratedFieldName(string name) =>
        CSharpIdentifierEscaper.Escape(_modulePrefix + "__decor_" + name);

    private void WriteDecoratedFunctionFields(CSharpSourceWriter writer)
    {
        var any = false;
        foreach (var decl in AllTopLevelFunctions())
        {
            if (decl.Decorators is not { Count: > 0 }) continue;
            writer.WriteLine($"private global::Old8Lang.Runtime.IlSupport.IlCallable {DecoratedFieldName(decl.Name)};");
            any = true;
        }

        if (any) writer.WriteLine();
    }

    private void EmitDecoratedFunctionInitializers(CSharpSourceWriter writer)
    {
        foreach (var decl in AllTopLevelFunctions())
        {
            if (decl.Decorators is not { Count: > 0 }) continue;
            var builtinDecorators = global::Old8Lang.Runtime.Testing.TestDecoratorRegistry.SplitBuiltinDecorators(
                decl.Decorators, out var remainingDecorators);
            var tmp = "__decor_tmp_" + _localCounter++;
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine($"global::Old8Lang.Runtime.IlSupport.IlCallable {tmp} = {EmitRawFunctionValueReference(decl)};");
            for (var i = (remainingDecorators?.Count ?? 0) - 1; i >= 0; i--)
            {
                var decorator = remainingDecorators![i];
                var decoratorVar = "__decor_fn_" + _localCounter++;
                var decoratorId = new LangId(decorator.Name, position: decorator.Position);
                if (FindLocal(decorator.Name) is null && !_plan.TopLevel.ContainsKey(decorator.Name) &&
                    !_imports.Variables.ContainsKey(decorator.Name) && FindFunction(decorator.Name) is null &&
                    !_imports.Functions.ContainsKey(decorator.Name) &&
                    !_imports.StandardMembers.ContainsKey(decorator.Name))
                {
                    throw new Old8Lang.Error.NameError(decorator.Position, decorator.Name);
                }

                writer.WriteLine($"object? {decoratorVar} = {EmitIdentifier(decoratorId)};");
                if (decorator.Arguments is { Count: > 0 })
                {
                    var args = string.Join(", ", decorator.Arguments.Select(EmitExpression));
                    writer.WriteLine(
                        $"{decoratorVar} = global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.InvokeCallable(" +
                        $"{decoratorVar}, new object?[] {{ {args} }}, " +
                        $"global::System.Array.Empty<global::System.Collections.Generic.KeyValuePair<string, object?>>(), " +
                        $"{PositionExpression(decorator.Position)});");
                }

                writer.WriteLine(
                    $"{tmp} = global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireCallable(" +
                    $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.InvokeCallable(" +
                    $"{decoratorVar}, new object?[] {{ {tmp} }}, " +
                    $"global::System.Array.Empty<global::System.Collections.Generic.KeyValuePair<string, object?>>(), " +
                    $"{PositionExpression(decorator.Position)}), {PositionExpression(decorator.Position)}, " +
                    $"{CSharpLiteralEncoder.String(decorator.Name)});");
                writer.WriteLine(
                    $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateDecoratorSignature(" +
                    $"{tmp}, {decl.Parameters.Count}, {CSharpLiteralEncoder.String(decorator.Name)}, " +
                    $"{PositionExpression(decorator.Position)});");
            }

            foreach (var kind in builtinDecorators)
            {
                writer.WriteLine(
                    $"global::Old8Lang.Runtime.Testing.TestDecoratorRegistry.RegisterIl(" +
                    $"global::Old8Lang.Runtime.Testing.TestDecoratorKind.{kind}, " +
                    $"{CSharpLiteralEncoder.String(decl.Name)}, {tmp});");
            }

            writer.WriteLine($"{DecoratedFieldName(decl.Name)} = {tmp};");
            writer.Dedent();
            writer.WriteLine("}");
        }
    }

}
