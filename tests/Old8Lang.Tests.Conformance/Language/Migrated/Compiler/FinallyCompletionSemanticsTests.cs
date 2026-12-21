using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// finally 完成状态语义（G8/T19/T20）：finally 内 return/break/continue 在正常完成时生效；
/// 异常展开期间只结束 finally 体，不覆盖正在传播的异常。三种模式一致。
/// </summary>
public class FinallyCompletionSemanticsTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(
            ilInterp.Build(code), "finally_completion_semantics", ilInterp);
        ilAction();

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        var vm = new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile);
        vm.Execute();
    }

    private static void RunInterpreterAndVm(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        var vm = new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile);
        vm.Execute();
    }

    private static void AssertIlCompileRejected(string code)
    {
        var ilInterp = new LangInterpreter();
        var program = ilInterp.Build(code);
        Assert.Throws<CompilerException>(() =>
            Old8Lang.Compiler.Compiler.Compile(program, "finally_il_rejection", ilInterp));
    }

    [Fact]
    public void FinallyReturn_OverridesPendingReturn_AcrossAllThreeModes()
    {
        const string code = """
            func f1() -> int {
                try { return 1 } finally { return 2 }
            }

            func g1() -> int {
                a <- f1()
                b <- f1()
                return a + b
            }

            Assert.Equal(2, f1())
            Assert.Equal(4, g1())
            // 重复调用：完成状态不跨调用残留
            Assert.Equal(2, f1())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void FinallyCompletion_AppliesWhenTryCompletesNormally_AcrossAllThreeModes()
    {
        const string code = """
            func normalFinish() -> int {
                try {
                    x <- 1
                } finally {
                    return 2
                }
                return 999
            }
            Assert.Equal(2, normalFinish())

            func breakFromFinally() -> int {
                i <- 0
                while i < 3 {
                    i <- i + 1
                    try {
                    } finally {
                        break
                    }
                    PrintLine("unreachable-after-break")
                }
                return i
            }
            Assert.Equal(1, breakFromFinally())

            func continueFromFinally() -> int {
                i <- 0
                while i < 3 {
                    i <- i + 1
                    try {
                    } finally {
                        continue
                    }
                    PrintLine("unreachable-after-continue")
                }
                return i
            }
            Assert.Equal(3, continueFromFinally())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void PendingReturn_WinsOverFinallyBreakAndContinue_AcrossAllThreeModes()
    {
        const string code = """
            func returnThenBreak() -> int {
                i <- 0
                while i < 3 {
                    i <- i + 1
                    try { return 1 } finally { break }
                }
                return 999
            }
            Assert.Equal(1, returnThenBreak())

            func returnThenContinue() -> int {
                i <- 0
                while i < 3 {
                    i <- i + 1
                    try { return 1 } finally { continue }
                }
                return 999
            }
            Assert.Equal(1, returnThenContinue())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void ExceptionInFlight_IgnoresFinallyCompletion_AndCatchRunsToCompletion()
    {
        // T20：catch 中含多条语句时也必须全部执行，try 之后语句不受 finally 完成标志影响。
        const string code = """
            after <- 0
            func excThenReturn() -> int {
                try {
                    throw "orig"
                } finally {
                    if (true) { return 2 }
                    after <- 1
                }
                return 999
            }

            caught <- false
            message <- ""
            tailRan <- false
            try {
                v <- excThenReturn()
            } catch (e) {
                caught <- true
                message <- e.ToStr()
                tailRan <- true
            }
            Assert.True(caught)
            Assert.Equal("orig", message)
            Assert.True(tailRan)
            Assert.Equal(0, after)

            func excThenBreak() -> int {
                i <- 0
                while i < 3 {
                    i <- i + 1
                    try { throw "x" } finally { break }
                }
                return 999
            }

            caughtBreak <- false
            try {
                v <- excThenBreak()
            } catch (e) {
                caughtBreak <- true
            }
            Assert.True(caughtBreak)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void NestedFinally_InnerCompletionOverridesOuterPendingReturn()
    {
        const string code = """
            hits <- 0
            func nestedReturn() -> int {
                try {
                    return 1
                } finally {
                    try {
                        return 5
                    } finally {
                        hits <- hits + 1
                    }
                }
            }
            Assert.Equal(5, nestedReturn())
            Assert.Equal(1, hits)

            func innerFinallyReturn() -> int {
                try { return 1 } finally {
                    try {
                    } finally {
                        return 7
                    }
                }
                return 999
            }
            Assert.Equal(7, innerFinallyReturn())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void AsyncAndGeneratorFinallyReturn_RemainIlRejections()
    {
        // 已知限制：状态机路径的 finally 内 return 在 IL 仍按编译错误处理，
        // 解释器与 VM 允许；见 Docs/MODE_SUPPORT.md「已知限制」。
        const string generatorCode = """
            func src() {
                try {
                    yield 1
                    yield 2
                } finally {
                    return
                }
            }
            total <- 0
            for v in src() {
                total <- total + v
            }
            Assert.Equal(3, total)
            """;

        RunInterpreterAndVm(generatorCode);
        AssertIlCompileRejected(generatorCode);

        const string asyncCode = """
            async func f() -> int {
                try {
                    return 1
                } finally {
                    return 2
                }
            }
            r <- await f()
            Assert.Equal(2, r)
            """;

        RunInterpreterAndVm(asyncCode);
        AssertIlCompileRejected(asyncCode);
    }
}
