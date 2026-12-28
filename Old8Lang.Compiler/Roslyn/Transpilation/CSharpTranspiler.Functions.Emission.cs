using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private bool TryEmitTypedFunction(CSharpSourceWriter writer, FunctionDecl decl)
    {
        if (GetSignature(decl) is not { } signature) return false;
        EmitCoreFunction(writer, decl, signature);
        EmitGenericForwarder(writer, decl, signature);
        return true;
    }

    private void EmitFunctionMethod(CSharpSourceWriter writer, FunctionDecl decl)
    {
        if (TryEmitTypedFunction(writer, decl)) return;
        writer.WriteLine();
        var isAsyncGenerator = decl.IsAsync && ContainsYield(decl.Body);
        var signature = decl.IsAsync && !isAsyncGenerator
            ? $"{ModuleMemberVisibility} async global::System.Threading.Tasks.Task<object?> {decl.CSharpName}(global::Old8Lang.Runtime.IlSupport.IlCallArguments __call)"
            : $"{ModuleMemberVisibility} object? {decl.CSharpName}(global::Old8Lang.Runtime.IlSupport.IlCallArguments __call)";
        writer.WriteLine(signature);
        writer.WriteLine("{");
        writer.Indent();
        if (decl.IsAsync && !isAsyncGenerator)
            writer.WriteLine("using var __o8_inherited_scope_guard = global::Old8Lang.Execution.StructuredConcurrencyRuntime.SuppressInheritedScope();");
        var profilingName = _currentClassName is null ? decl.Name : _currentClassName + "." + decl.Name;
        WriteProfilingEnter(writer, profilingName);
        var previousAsync = _inAsyncFunction;
        _inAsyncFunction = decl.IsAsync;
        try
        {
            if (isAsyncGenerator)
                EmitAsyncGeneratorFunctionBody(writer, decl);
            else if (ContainsYield(decl.Body))
                EmitGeneratorFunctionBody(writer, decl);
            else
                EmitFunctionBody(writer, decl);
        }
        finally
        {
            _inAsyncFunction = previousAsync;
        }

        WriteProfilingExit(writer);
        writer.Dedent();
        writer.WriteLine("}");
    }

    private void EmitLocalFunction(CSharpSourceWriter writer, FunctionDecl decl)
    {
        if (TryEmitTypedFunction(writer, decl)) return;
        var isAsyncGenerator = decl.IsAsync && ContainsYield(decl.Body);
        var signature = decl.IsAsync && !isAsyncGenerator
            ? $"async global::System.Threading.Tasks.Task<object?> {decl.CSharpName}(global::Old8Lang.Runtime.IlSupport.IlCallArguments __call)"
            : $"object? {decl.CSharpName}(" + (UsesFixedEntry(decl)
                ? FixedEntryParameters(decl)
                : "global::Old8Lang.Runtime.IlSupport.IlCallArguments __call") + ")";
        writer.WriteLine(signature);
        writer.WriteLine("{");
        writer.Indent();
        if (decl.IsAsync && !isAsyncGenerator)
            writer.WriteLine("using var __o8_inherited_scope_guard = global::Old8Lang.Execution.StructuredConcurrencyRuntime.SuppressInheritedScope();");
        WriteProfilingEnter(writer, decl.Name);
        var previousAsync = _inAsyncFunction;
        var previousGenerator = _inGenerator;
        _inAsyncFunction = decl.IsAsync;
        // 生成器内声明的局部函数/块体 lambda 不是外层生成器的一部分；
        // 其自身的 return 不能按外层 yield 语义降级。
        _inGenerator = false;
        try
        {
            if (isAsyncGenerator)
                EmitAsyncGeneratorFunctionBody(writer, decl);
            else if (ContainsYield(decl.Body))
                EmitGeneratorFunctionBody(writer, decl);
            else
                EmitFunctionBody(writer, decl);
        }
        finally
        {
            _inAsyncFunction = previousAsync;
            _inGenerator = previousGenerator;
        }

        WriteProfilingExit(writer);
        writer.Dedent();
        writer.WriteLine("}");
    }
}
