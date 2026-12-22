using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Runtime.Options;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private static bool FunctionProfilingEnabled => IlCompilerOptions.FunctionProfilingEnabled;

    private void WriteProfilingEnter(CSharpSourceWriter writer, string functionName)
    {
        if (!FunctionProfilingEnabled) return;
        writer.WriteLine(
            "global::Old8Lang.Compiler.IlFunctionProfiler.Enter(" +
            $"{CSharpLiteralEncoder.String(functionName)});");
        writer.WriteLine("try");
        writer.WriteLine("{");
        writer.Indent();
    }

    private void WriteProfilingExit(CSharpSourceWriter writer)
    {
        if (!FunctionProfilingEnabled) return;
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
