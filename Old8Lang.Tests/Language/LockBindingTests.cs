using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Language;

/// <summary>
/// lock() 的绑定级锁定契约（T10）：被锁绑定不可删除且三种模式一致；
/// 标记按绑定保存，参数遮蔽独立；块作用域退出释放标记（解释器）；
/// 包装器的读写能力按模式验证。
/// </summary>
[Collection("Sequential")]
public class LockBindingTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "lock_binding", ilInterp);
        ilAction();

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
    }

    private static void AssertLockDelRejectedInAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        var interpEx = Assert.Throws<InvalidOperationError>(() => interp.Build(code).Run(interp.Manager));
        Assert.Contains("不能删除被锁定的变量", interpEx.Message);

        // IL/VM 的 del 检查在编译期完成，抛出的不是运行期 InvalidOperationError。
        var ilInterp = new LangInterpreter();
        var ilEx = Assert.ThrowsAny<Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "lock_del_il", ilInterp));
        Assert.Contains("不能删除被锁定的变量", ilEx.Message);

        var vmInterp = new LangInterpreter();
        var vmEx = Assert.Throws<InvalidOperationError>(() =>
            new BytecodeCompiler().Compile(vmInterp.Build(code)));
        Assert.Contains("不能删除被锁定的变量", vmEx.Message);
    }

    [Fact]
    public void DelLockedBinding_RejectedInAllThreeModes()
    {
        AssertLockDelRejectedInAllThreeModes("x <- 0\nlock(x)\ndel x\nPrintLine(\"unreachable\")");
    }

    [Fact]
    public void DelGloballyLockedBindingFromFunction_RejectedInAllThreeModes()
    {
        // 函数体先于顶层语句编译，锁定标记必须在函数 del 检查前可见。
        AssertLockDelRejectedInAllThreeModes("""
            x <- 0
            lock(x)
            func f() -> int {
                x <- 1
                del x
                return 7
            }
            PrintLine(f())
            """);
    }

    [Fact]
    public void ParameterShadowing_DoesNotInheritLockMarker()
    {
        const string code = """
            x <- 0
            lock(x)
            func f(x: int) -> int {
                del x
                return 9
            }
            Assert.Equal(9, f(5))
            Assert.Equal(0, x)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void MultipleLocksAndExpressionArguments_AreAllowed()
    {
        const string code = """
            a <- 1
            b <- 2
            la <- lock(a)
            lb <- lock(b)
            la2 <- lock(a)
            exprLock <- lock(a + b)
            Assert.Equal(1, a)
            Assert.Equal(2, b)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Interpreter_WrapperSupportsReadWriteAndAtomicOperations()
    {
        const string code = """
            x <- 0
            lx <- lock(x)
            lx.Set(5)
            Assert.Equal(5, lx.Value)
            Assert.Equal(5, lx.Get())
            Assert.Equal(6, lx.Increment())
            Assert.Equal(9, lx.Add(3))
            Assert.Equal(8, lx.Decrement())
            """;

        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);
    }

    [Fact]
    public void Il_WrapperSupportsValueGetSetAndAdd()
    {
        // IL 的 Increment/Decrement 尚未接入（既有缺口，记录于 changes/Todo.md）。
        const string code = """
            x <- 0
            lx <- lock(x)
            lx.Set(5)
            v <- lx.Value
            Assert.Equal(5, v)
            g <- lx.Get()
            Assert.Equal(5, g)
            lx.Add(2)
            w <- lx.Value
            Assert.Equal(7, w)
            """;

        var ilInterp = new LangInterpreter();
        var action = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "lock_wrapper_il", ilInterp);
        action();
    }

    [Fact]
    public void Interpreter_BlockScopeExitReleasesLockMarker()
    {
        // 解释器的块作用域绑定退出即销毁，同名新绑定不再继承锁定标记。
        // IL/VM 采用按名字的函数/程序级绑定模型（块内变量退出后仍可见），
        // 同名即同一绑定，标记保留到编译单元结束，见 MODE_SUPPORT。
        const string code = """
            if (true) {
                w <- 1
                lw <- lock(w)
            }
            w <- 2
            del w
            Assert.Equal(true, true)
            """;

        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);
    }

    [Fact]
    public void Interpreter_LockMarkerIsPerInvocationScope()
    {
        const string code = """
            func f() -> int {
                y <- 1
                ly <- lock(y)
                try {
                    del y
                    return 0
                } catch (e) {
                    return 1
                }
            }
            Assert.Equal(1, f())
            Assert.Equal(1, f())
            """;

        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);
    }
}
