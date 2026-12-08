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
    public void AllModes_WrapperSupportsAllMembers()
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
            Assert.Equal(9, lx.Update((n) -> n + 1))
            Assert.Equal(9, lx.Value)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Update_NonFunction_ThrowsTypeErrorInAllModes()
    {
        const string code = """
            lx <- lock(1)
            lx.Update(42)
            PrintLine("unreachable")
            """;

        var interp = new LangInterpreter();
        Assert.Throws<TypeError>(() => interp.Build(code).Run(interp.Manager));

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "lock_update_type_il", ilInterp);
        Assert.Throws<TypeError>(ilAction);

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        Assert.Throws<TypeError>(() => new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile).Execute());
    }

    [Fact]
    public void IncrementDecrement_OnNonInt_ThrowsTypeErrorInAllModes()
    {
        const string incrementCode = """
            lx <- lock("abc")
            lx.Increment()
            """;
        const string decrementCode = """
            lx <- lock("abc")
            lx.Decrement()
            """;

        foreach (var code in new[] { incrementCode, decrementCode })
        {
            var interp = new LangInterpreter();
            Assert.Throws<TypeError>(() => interp.Build(code).Run(interp.Manager));

            var ilInterp = new LangInterpreter();
            var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "lock_int_type_il", ilInterp);
            Assert.Throws<TypeError>(ilAction);

            var vmInterp = new LangInterpreter();
            var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
            Assert.Throws<TypeError>(() => new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile).Execute());
        }
    }

    [Fact]
    public void WrongArity_IlRejectsAtCompileTime_InterpreterAndVmThrowAtRuntime()
    {
        const string code = """
            lx <- lock(1)
            lx.Increment(1)
            """;

        var interp = new LangInterpreter();
        Assert.Throws<AttributeError>(() => interp.Build(code).Run(interp.Manager));

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        Assert.Throws<MethodNotFoundError>(() => new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile).Execute());

        // IL 对未支持的成员签名沿用编译期拒绝契约，脚本不会执行。
        var ilInterp = new LangInterpreter();
        var ilEx = Assert.Throws<InvalidOperationError>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "lock_arity_il", ilInterp));
        Assert.Contains("锁定变量不支持方法", ilEx.Message);
    }

    [Fact]
    public void AfterCallbackException_LockRemainsUsableInAllModes()
    {
        const string code = """
            func fail(x) {
                throw "boom"
            }
            lx <- lock(5)
            try {
                lx.Update(fail)
            } catch (e) {
                Assert.Equal(true, true)
            }
            Assert.Equal(5, lx.Get())
            lx.Set(7)
            Assert.Equal(7, lx.Value)
            Assert.Equal(8, lx.Increment())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void LockedVariable_ConcurrentIncrements_AreAtomic()
    {
        var locked = Old8Lang.AST.Expression.Value.LockedVariableLangValue.CreateForIl(0, "counter");
        const int threadCount = 8;
        const int iterations = 2000;

        var workers = Enumerable.Range(0, threadCount)
            .Select(_ => new Thread(() =>
            {
                for (var i = 0; i < iterations; i++)
                {
                    locked.IncrementCore();
                }
            }))
            .ToArray();

        foreach (var worker in workers) worker.Start();
        foreach (var worker in workers) worker.Join();

        Assert.Equal(threadCount * iterations, (int)locked.GetIlValue()!);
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
