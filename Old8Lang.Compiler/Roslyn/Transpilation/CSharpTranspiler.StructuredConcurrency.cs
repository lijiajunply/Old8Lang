using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void EmitAsyncScope(CSharpSourceWriter writer, AsyncScopeStatement statement)
    {
        if (!_inAsyncFunction)
            throw new CompilerException("async scope 只能在异步函数内使用", statement.Position);

        var id = _localCounter++;
        var handleName = $"__async_scope_{id}";
        var errorName = $"__async_scope_error_{id}";
        var completedName = $"__async_scope_completed_{id}";
        writer.WriteLine(
            $"var {handleName} = global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.BeginScope();");
        writer.WriteLine($"global::System.Exception? {errorName} = null;");
        writer.WriteLine($"bool {completedName} = false;");
        writer.WriteLine("try");
        writer.WriteLine("{");
        writer.Indent();
        EmitBlock(writer, statement.Block);
        writer.WriteLine($"{completedName} = true;");
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine("catch (global::System.Exception __asyncScopeError)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"{errorName} = __asyncScopeError;");
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine("finally");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("try");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine(
            $"await global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.CompleteAsync(" +
            $"{handleName}, {errorName}, {completedName}, {PositionExpression(statement.Position)});");
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine("finally");
        writer.WriteLine("{");
        writer.Indent();
        // 异步收口方法内对 AsyncLocal 的恢复不会流回调用方，必须在本方法内同步恢复外层作用域。
        writer.WriteLine($"global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.EndScope({handleName});");
        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");
    }
}
