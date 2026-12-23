using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Runtime.Options;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    // 开关是进程级可变状态；一次转译内必须取同一值，否则 try 与 finally 会不成对。
    private readonly bool _functionProfilingEnabled = IlCompilerOptions.FunctionProfilingEnabled;

    private void WriteProfilingEnter(CSharpSourceWriter writer, string functionName)
    {
        if (!_functionProfilingEnabled) return;
        writer.WriteLine(
            "global::Old8Lang.Compiler.IlFunctionProfiler.Enter(" +
            $"{CSharpLiteralEncoder.String(functionName)});");
        writer.WriteLine("try");
        writer.WriteLine("{");
        writer.Indent();
    }

    private void WriteProfilingExit(CSharpSourceWriter writer)
    {
        if (!_functionProfilingEnabled) return;
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine("finally");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("global::Old8Lang.Compiler.IlFunctionProfiler.Exit();");
        writer.Dedent();
        writer.WriteLine("}");
    }
}
