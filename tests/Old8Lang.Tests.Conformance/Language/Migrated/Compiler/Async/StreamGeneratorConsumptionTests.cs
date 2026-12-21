using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Async;

/// <summary>
/// T232/T233：异步生成器（<c>-&gt; stream</c> 与 <c>async { ... }</c> 绑定）被普通
/// <c>for-in</c> / <c>async for-in</c> 消费时的跨模式契约：求和结果、break 与异常路径的
/// <c>finally</c> 只执行一次，以及生成器对捕获变量的写回。
/// </summary>
public class StreamGeneratorConsumptionTests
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
    public void StreamGenerator_ConsumedByOrdinaryForIn_SumsValues()
    {
        RunAllThreeModes("""
            async func gen(n) -> stream {
                yield n
                yield n + 1
            }
            sum <- 0
            for x in gen(5) {
                sum <- sum + x
            }
            Assert.Equal(11, sum)
            """);
    }

    [Fact]
    public void StreamGenerator_BreakRunsGeneratorFinallyOnce()
    {
        RunAllThreeModes("""
            cleaned <- 0
            async func gen() -> stream {
                try {
                    yield 1
                    yield 2
                } finally {
                    cleaned <- cleaned + 1
                }
            }
            for x in gen() {
                break
            }
            Assert.Equal(1, cleaned)
            """);
    }

    [Fact]
    public void StreamGenerator_ThrownErrorRunsFinallyOnceAndPropagates()
    {
        RunAllThreeModes("""
            cleaned <- 0
            caught <- ""
            async func gen() -> stream {
                try {
                    yield 1
                    yield 2
                    throw "boom"
                } finally {
                    cleaned <- cleaned + 1
                }
            }
            try {
                for x in gen() {
                    value <- x
                }
            } catch (e) {
                caught <- e.ToStr()
            }
            Assert.Equal(1, cleaned)
            Assert.Equal("boom", caught)
            """);
    }

    [Fact]
    public void AsyncBlockVariable_ConsumedByOrdinaryAndAsyncForIn()
    {
        RunAllThreeModes("""
            first <- async {
                yield 1
                yield 2
                yield 3
            }
            sum <- 0
            for x in first {
                sum <- sum + x
            }
            Assert.Equal(6, sum)

            second <- async {
                yield 4
                yield 5
            }
            async func consume() -> int {
                acc <- 0
                async for y in second {
                    acc <- acc + y
                }
                return acc
            }
            result <- consume()
            result.Wait()
            Assert.Equal(9, result.Result)
            """);
    }

    [Fact]
    public void SyncGenerator_FinalizerWriteback_MatchesClosureSemantics()
    {
        RunAllThreeModes("""
            cleaned <- 0
            func gen() {
                try {
                    yield 1
                } finally {
                    cleaned <- cleaned + 1
                }
            }
            for x in gen() {
            }
            Assert.Equal(1, cleaned)
            """);
    }
}
