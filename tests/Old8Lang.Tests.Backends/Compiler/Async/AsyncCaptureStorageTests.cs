using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler.Async;

/// <summary>
/// G3 回归：async 状态机与嵌套闭包共享同一捕获存储（object[] 单元），
/// 闭包写回在 await 前后都对外可见，逃逸闭包持有独立实例。
/// 对应 Todo 确定性缺口 T03 / T11。
/// </summary>
[Collection("Sequential")]
public class AsyncCaptureStorageTests
{
    private static void RunAllThreeModes(string code, string fileName)
    {
        var interp = new LangInterpreter();
        interp.Build(code, fileName).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code, fileName), fileName, ilInterp);
        ilAction();

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code, fileName));
        var vm = new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile);
        vm.Execute();
    }

    [Fact]
    public void AsyncClosureWriteBack_SharedStorage_AllModes()
    {
        const string code = """
            async func inner() -> int {
                await Task.Delay(5)
                return 7
            }

            async func beforeAwait() -> int {
                v:int <- 1
                bump <- () -> { v <- 42 }
                t <- inner()
                r <- await t
                bump()
                return (v ?? 0) + r
            }

            async func afterAwait() -> int {
                v:int <- 1
                t <- inner()
                r <- await t
                bump <- () -> { v <- 40 }
                bump()
                return (v ?? 0) + r
            }

            async func layered() -> int {
                v:int <- 1
                outer <- () -> {
                    mid <- () -> { v <- v + 10 }
                    mid()
                    return v
                }
                t <- inner()
                r <- await t
                outer()
                outer()
                return (v ?? 0) + r
            }

            async func twoClosures() -> int {
                v:int <- 0
                inc <- () -> { v <- v + 1 }
                read <- () -> v
                t <- inner()
                r <- await t
                inc()
                inc()
                return (read() ?? 0) * 10 + r
            }

            r1 <- await beforeAwait()
            r2 <- await afterAwait()
            r3 <- await layered()
            r4 <- await twoClosures()
            Assert.Equal(49, r1)
            Assert.Equal(47, r2)
            Assert.Equal(28, r3)
            Assert.Equal(27, r4)
            """;

        RunAllThreeModes(code, "async_capture_storage.old8");
    }

    [Fact]
    public void AsyncClosureCapturesParamsAndEscapes_AllModes()
    {
        const string code = """
            async func inner() -> int {
                await Task.Delay(5)
                return 7
            }

            async func paramCase(n:int) -> int {
                bump <- () -> { n <- n + 1 }
                t <- inner()
                r <- await t
                bump()
                bump()
                return (n ?? 0) + r
            }

            async func makeCounter() -> function {
                v:int <- 10
                return () -> {
                    v <- v + 1
                    return v
                }
            }

            r <- await paramCase(5)
            Assert.Equal(14, r)
            c <- await makeCounter()
            Assert.Equal(11, c())
            Assert.Equal(12, c())
            """;

        RunAllThreeModes(code, "async_capture_param_escape.old8");
    }

    [Fact]
    public void ClosureInsideAsync_CapturesReadonlyLocal_AllModes()
    {
        const string code = """
            async func inner() -> int {
                await Task.Delay(5)
                return 7
            }

            async func readonlyCapture() -> int {
                base <- 40
                t <- inner()
                r <- await t
                read <- () -> base + 2
                return read() + r - 7
            }

            r <- await readonlyCapture()
            Assert.Equal(42, r)
            """;

        RunAllThreeModes(code, "async_capture_readonly.old8");
    }
}
