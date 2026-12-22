using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler.Roslyn.Infrastructure;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private string EmitWithExpression(WithExpression expression)
    {
        var names = string.Join(", ", expression.Updates.Select(update =>
            CSharpLiteralEncoder.String(update.Name)));
        var values = string.Join(", ", expression.Updates.Select(update =>
            EmitExpression(update.Value)));
        return $"global::Old8Lang.Runtime.IlSupport.IlRecordIntrinsics.With(" +
               $"{EmitExpression(expression.Target)}, " +
               $"new string[] {{ {names} }}, new object?[] {{ {values} }}, " +
               $"{PositionExpression(expression.Position)})";
    }
}
