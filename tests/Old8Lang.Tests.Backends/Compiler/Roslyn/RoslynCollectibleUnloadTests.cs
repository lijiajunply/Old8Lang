using System.Runtime.CompilerServices;
using Old8Lang.Compiler;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Tests.Backends.Compiler.Roslyn;

public class RoslynCollectibleUnloadTests
{
    [Fact]
    public void CompiledModule_LoadContextIsCollectible()
    {
        var weak = CompileAndRelease();
        for (var i = 0; i < 8 && weak.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Assert.False(weak.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CompileAndRelease()
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build("a <- 1 + 2\nPrintLine(a)", "collectible.old8");
        var (action, loadContext) = RoslynIlCompiler.CompileInMemoryCollectible(
            ast,
            "collectible.old8",
            interpreter,
            new CompilationOptions(Engine: IlEngineKind.RoslynCSharp),
            debugMap: null);
        action();
        return loadContext;
    }
}
