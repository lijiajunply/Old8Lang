using System.Runtime.CompilerServices;
using Old8Lang.Compiler;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Compiler.Roslyn.Infrastructure;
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

    [Fact]
    [Trait("Category", "PerformanceSmoke")]
    public void ThousandCompiledModules_AreCollected()
    {
        RoslynCompilationCache.ClearMemoryCache();
        var weakReferences = CompileMany(1000);
        for (var i = 0; i < 10 && weakReferences.Any(static reference => reference.IsAlive); i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }

        var alive = weakReferences.Count(static reference => reference.IsAlive);
        Assert.True(alive <= 10, $"1000 次动态编译卸载后仍有 {alive} 个加载上下文存活");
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

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference> CompileMany(int count)
    {
        const string code = """
            class Box {
                public value:int <- 0
                func init(v:int) { this.value <- v }
                func add(x:int) -> int { return this.value + x }
            }
            func makeAdder(n:int) -> function {
                return (x:int) -> x + n
            }
            async func work(x:int) -> int {
                return x + 1
            }
            b <- Box(1)
            f <- makeAdder(2)
            r <- f(3) + b.add(4)
            try { throw "boom" } catch { }
            """;
        var weakReferences = new List<WeakReference>(count);
        for (var index = 0; index < count; index++)
        {
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code, "collectible_many.old8");
            var (action, loadContext) = RoslynIlCompiler.CompileInMemoryCollectible(
                ast,
                "collectible_many.old8",
                interpreter,
                new CompilationOptions(Engine: IlEngineKind.RoslynCSharp,
                    UseCache: true, UseDiskCache: false),
                debugMap: null);
            action();
            weakReferences.Add(loadContext);
        }

        return weakReferences;
    }
}
