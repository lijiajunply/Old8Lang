using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 异步函数体内块作用域的跨模式回归（批次 50）。
/// 缺陷背景：IL 的异步状态机把「分支内首次赋值」的变量直接提升为函数级字段，
/// <c>if</c> 分支里的 <c>result &lt;- ...</c> 在分支结束后仍可读，与 <c>-f</c>/<c>-vm</c>
/// 的块作用域（分支后 NAME_ERROR）以及同步函数 IL 的编译期拒绝都不一致。
/// </summary>
public class AsyncBlockScopeCrossModeTests
{
    private static string Capture(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Replace("\r\n", "\n");
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunInterpreter(string code) => Capture(() =>
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
    });

    private static string RunIl(string code)
    {
        var output = Capture(() =>
        {
            var interpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "async_block_scope", interpreter)();
        });

        const string compileBanner = "[编译信息] 编译成功";
        var bannerIndex = output.IndexOf(compileBanner, StringComparison.Ordinal);
        return bannerIndex < 0
            ? output
            : output[(bannerIndex + compileBanner.Length)..].TrimStart('\n', '\r', ' ');
    }

    private static string RunVm(string code) => Capture(() =>
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    });

    private static void AssertAllModes(string code, string expected)
    {
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    /// <summary>
    /// 分支内首次赋值的变量在分支之后不可见：解释器/VM 运行期 NAME_ERROR，
    /// IL 与同步函数一致在编译期拒绝（错误表面不同，但都不得把变量泄漏到函数作用域）。
    /// </summary>
    private static void AssertNameInvisibleAfterAsyncBranch(string code, string leakedName)
    {
        var interpError = Assert.ThrowsAny<Old8Exception>(() =>
        {
            var interpreter = new LangInterpreter();
            interpreter.Build(code).Run(interpreter.Manager);
        });
        Assert.Contains(leakedName, interpError.Message);

        var ilError = Assert.ThrowsAny<Exception>(() =>
        {
            var interpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "async_block_scope", interpreter);
        });
        Assert.Contains(leakedName, ilError.Message);

        var vmError = Assert.ThrowsAny<Old8Exception>(() =>
        {
            var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
            new VM(bytecode).Execute();
        });
        Assert.Contains(leakedName, vmError.Message);
    }

    [Fact]
    public void BranchDeclaredVariable_IsNotVisibleAfterBranch_InAsyncFunction()
    {
        const string code = """
            async func choose(useFast: bool) -> string {
                if useFast {
                    result <- "fast"
                } else {
                    result <- "slow"
                }
                return "cond[" + result + "]"
            }
            PrintLine(await choose(true))
            PrintLine(await choose(false))
            """;

        AssertNameInvisibleAfterAsyncBranch(code, "result");
    }

    [Fact]
    public void NestedBranchDeclaredVariable_IsNotVisibleAfterBranch_InAsyncFunction()
    {
        const string code = """
            async func nested() -> string {
                if true {
                    if true {
                        deep <- "inner"
                    }
                }
                return deep
            }
            PrintLine(await nested())
            """;

        AssertNameInvisibleAfterAsyncBranch(code, "deep");
    }

    [Fact]
    public void WhileBodyDeclaredVariable_IsNotVisibleAfterLoop_InAsyncFunction()
    {
        const string code = """
            async func f() -> string {
                i <- 0
                while i < 2 {
                    inner <- i
                    i <- i + 1
                }
                return "inner:" + inner.ToStr()
            }
            PrintLine(await f())
            """;

        AssertNameInvisibleAfterAsyncBranch(code, "inner");
    }

    [Fact]
    public void FunctionLevelVariable_WrittenInBranch_RemainsVisible()
    {
        // 对进入分支前已有绑定的赋值是写穿，不是块内新声明：三模式都要看到分支写入的值。
        const string code = """
            async func pick(flag: bool) -> string {
                msg <- "idle"
                if flag {
                    msg <- "fast"
                    Sleep(5)
                } else {
                    msg <- "slow"
                }
                return msg
            }
            PrintLine(await pick(true))
            PrintLine(await pick(false))
            """;

        AssertAllModes(code, "fast\nslow\n");
    }

    [Fact]
    public void BodyLocalVariable_UsableInsideAsyncBodyAcrossAwait()
    {
        const string code = """
            async func run() -> string {
                picked <- "none"
                if true {
                    local <- "L"
                    Sleep(5)
                    picked <- "v:" + local
                }
                return picked
            }
            PrintLine(await run())
            """;

        AssertAllModes(code, "v:L\n");
    }

    [Fact]
    public void RedeclaredAfterBlock_UsesFreshFunctionLevelBinding()
    {
        // 块结束后再以同名声明函数级变量：块内旧变量已不可见，新绑定从声明处开始生效。
        const string code = """
            async func f() -> string {
                if true {
                    x <- "block"
                    PrintLine("in-block:" + x)
                }
                x <- "func"
                return x
            }
            PrintLine(await f())
            """;

        AssertAllModes(code, "in-block:block\nfunc\n");
    }
}
