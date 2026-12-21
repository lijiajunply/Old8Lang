using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Async;

/// <summary>
/// 生成器提前退出清理的三模式契约：惰性推导式与 <c>async for</c> 的消费者
/// 提前 break 时必须释放上游生成器，生成器的语言 <c>finally</c> 恰好执行一次；
/// 正常消费完成或异常退出同样只执行一次。
/// </summary>
public class GeneratorEarlyExitCleanupTests
{
    private static void RunAllThreeModes(string code)
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);

        var ilInterpreter = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)();

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        using var ms = new MemoryStream();
        using (var writer = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            bytecode.WriteTo(writer);
        ms.Position = 0;
        using var reader = new BinaryReader(ms);
        new VM(BytecodeFile.ReadFrom(reader)).Execute();
    }

    [Fact]
    public void LazyComprehension_ConsumerBreak_DisposesSourceGenerator()
    {
        RunAllThreeModes("""
            trace <- {}
            func src() {
                try {
                    yield 1
                    yield 2
                    yield 3
                } finally {
                    trace.Add("fin")
                }
            }
            seq <- (x for x in src())
            for v in seq {
                if v == 2 {
                    break
                }
            }
            Assert.Equal(1, trace.Count())
            """);
    }

    [Fact]
    public void LazyComprehension_FullConsumption_AndException_RunFinallyOnce()
    {
        RunAllThreeModes("""
            trace <- {}
            func src() {
                try {
                    yield 1
                    yield 2
                } finally {
                    trace.Add("fin")
                }
            }
            collected <- ToList((x for x in src()))
            Assert.Equal(2, collected.Length)
            Assert.Equal(1, trace.Count())

            trace2 <- {}
            func src2() {
                try {
                    yield 1
                    yield 2
                } finally {
                    trace2.Add("fin")
                }
            }
            try {
                for v in (x for x in src2()) {
                    throw "boom"
                }
            } catch (e) {
            }
            Assert.Equal(1, trace2.Count())
            """);
    }

    [Fact]
    public void AsyncFor_BreakOverAsyncGenerator_RunsFinallyOnce()
    {
        RunAllThreeModes("""
            cleanups <- {}
            async func produce() {
                try {
                    yield 1
                    yield 2
                } finally {
                    cleanups.Add("c")
                }
            }
            async func consumeBreak() -> int {
                async for v in produce() {
                    break
                }
                return 0
            }
            await consumeBreak()
            Assert.Equal(1, cleanups.Count())
            """);
    }

    [Fact]
    public void AsyncFor_BreakOverSyncGenerator_RunsFinallyOnce()
    {
        RunAllThreeModes("""
            cleanups <- {}
            func produce() {
                try {
                    yield 1
                    yield 2
                } finally {
                    cleanups.Add("c")
                }
            }
            async func consumeBreak() -> int {
                async for v in produce() {
                    break
                }
                return 0
            }
            await consumeBreak()
            Assert.Equal(1, cleanups.Count())
            """);
    }

    [Fact]
    public void AsyncFor_BreakOverSyncGenerator_DoesNotLeakBreakFlagToOuterLoop()
    {
        RunAllThreeModes("""
            func produce() {
                yield 1
                yield 2
            }
            async func run() -> int {
                total <- 0
                for i in {1, 2, 3} {
                    async for v in produce() {
                        break
                    }
                    total <- total + 1
                }
                return total
            }
            total <- await run()
            Assert.Equal(3, total)
            """);
    }

    [Fact]
    public void AsyncFor_FullConsumptionOverSyncGenerator_RunsFinallyOnce()
    {
        RunAllThreeModes("""
            cleanups <- {}
            func produce() {
                try {
                    yield 1
                    yield 2
                } finally {
                    cleanups.Add("c")
                }
            }
            async func consumeAll() -> int {
                total <- 0
                async for v in produce() {
                    total <- total + v
                }
                return total
            }
            total <- await consumeAll()
            Assert.Equal(3, total)
            Assert.Equal(1, cleanups.Count())
            """);
    }

    [Fact]
    public void AsyncFor_SyncGeneratorInsideAsyncGenerator_ConsumesAllValues()
    {
        RunAllThreeModes("""
            cleanups <- {}
            func produce() {
                try {
                    yield 10
                    yield 20
                    yield 30
                } finally {
                    cleanups.Add("c")
                }
            }
            async func outer() {
                total <- 0
                async for v in produce() {
                    total <- total + v
                }
                yield total
            }
            async func main() -> int {
                last <- 0
                async for x in outer() {
                    last <- x
                }
                return last
            }
            last <- await main()
            Assert.Equal(60, last)
            Assert.Equal(1, cleanups.Count())
            """);
    }
}
