using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private string EmitReturnValue(ReturnStatement statement)
    {
        if (_typedLowering) return EmitLoweredReturnValue(statement);
        var value = EmitExpression(statement.Expression!);
        var annotation = RuntimeAnnotation(_currentReturnAnnotation);
        if (string.IsNullOrWhiteSpace(annotation)) return value;
        var trimmed = annotation.Trim();
        if (trimmed is "void" or "any" or "object" or "function" or "null") return value;
        return $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ConvertReturnValue(" +
               $"{value}, {CSharpLiteralEncoder.String(trimmed)}, " +
               $"{PositionExpression(statement.Position)})";
    }

    private void EmitReturn(CSharpSourceWriter writer, ReturnStatement statement)
    {
        if (_inFinally)
        {
            var value = statement.Expression is null
                ? "null"
                : EmitReturnValue(statement);
            var signal = $"global::Old8Lang.Runtime.IlSupport.IlControlSignalException.Return({value})";
            if (_finallyExceptionGuard is null)
            {
                writer.WriteLine($"throw {signal};");
            }
            else if (_finallyDoneLabel is not null)
            {
                writer.WriteLine($"if (!{_finallyExceptionGuard}) throw {signal};");
                writer.WriteLine($"goto {_finallyDoneLabel};");
            }
            else
            {
                writer.WriteLine($"if (!{_finallyExceptionGuard}) throw {signal};");
            }

            return;
        }

        if (_pendingFinallySignal is not null)
        {
            var pendingValue = statement.Expression is null ? "null" : EmitReturnValue(statement);
            writer.WriteLine(
                $"throw global::Old8Lang.Runtime.IlSupport.IlControlSignalException.Return({pendingValue});");
            return;
        }

        if (_inGenerator)
        {
            if (statement.Expression is not null)
            {
                writer.WriteLine($"_ = {EmitExpression(statement.Expression)};");
            }

            writer.WriteLine("yield break;");
            return;
        }

        if (statement.Expression is null && _coreReturn.IsNative)
        {
            _returnProven = false;
            writer.WriteLine($"return {DefaultLiteral(_coreReturn.ClrText.TrimEnd('?'))};");
            return;
        }

        if (statement.Expression is null)
        {
            writer.WriteLine("return global::Old8Lang.AST.Expression.Intermediates.VoidLangValue.Instance;");
            return;
        }

        writer.WriteLine($"return {EmitReturnValue(statement)};");
    }

}
