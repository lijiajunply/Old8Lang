using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler.Collections;

/// <summary>
/// T15/T17 回归：for-in 枚举器所有权与生成器清理/恢复，三模式行为一致。
/// </summary>
[Collection("Sequential")]
public class GeneratorDisposalTests
{
    private const string CleanupMatrixCode = """
        // T15：for-in 提前退出（break/return/throw）与正常耗尽都执行生成器 finally
        cleanups <- {}
        func gen() {
            try {
                yield 1
                yield 2
            } finally {
                cleanups.Add("c")
            }
        }

        // 1. 正常耗尽：清理一次，元素全部消费
        total <- 0
        for v in gen() {
            total <- total + v
        }
        Assert.Equal(3, total)
        Assert.Equal(1, cleanups.Count())

        // 2. break：提前退出也清理
        for v in gen() {
            break
        }
        Assert.Equal(2, cleanups.Count())

        // 3. return：函数返回前清理
        func takeFirst() -> int {
            for v in gen() {
                return v
            }
            return 0
        }
        Assert.Equal(1, takeFirst())
        Assert.Equal(3, cleanups.Count())

        // 4. throw：异常传播前清理，用户 catch 正常接管
        caught <- 0
        try {
            for v in gen() {
                throw "boom"
            }
        } catch (e) {
            caught <- 1
        }
        Assert.Equal(1, caught)
        Assert.Equal(4, cleanups.Count())

        // 5. 推进异常：生成器体内抛错时清理一次且不重复
        func bad() {
            try {
                yield 1
                throw "inner"
            } finally {
                cleanups.Add("bad")
            }
        }
        caught2 <- 0
        try {
            for v in bad() {
            }
        } catch (e) {
            caught2 <- 1
        }
        Assert.Equal(1, caught2)
        Assert.Equal(5, cleanups.Count())

        // 6. continue 不终结枚举，正常耗尽后清理一次
        seen <- 0
        for v in gen() {
            if v == 1 {
                continue
            }
            seen <- seen + 1
        }
        Assert.Equal(1, seen)
        Assert.Equal(6, cleanups.Count())

        // 7. 嵌套生成器按逆序清理
        func inner() {
            try {
                yield 1
                yield 2
            } finally {
                cleanups.Add("inner")
            }
        }
        func outer() {
            try {
                for v in inner() {
                    yield v
                }
            } finally {
                cleanups.Add("outer")
            }
        }
        for v in outer() {
            break
        }
        Assert.Equal(8, cleanups.Count())
        Assert.Equal("inner", cleanups[6])
        Assert.Equal("outer", cleanups[7])

        // 8. 清理异常在 break 路径抛给调用方
        func genBadCleanup() {
            try {
                yield 1
            } finally {
                throw "cleanup-error"
            }
        }
        caught3 <- ""
        try {
            for v in genBadCleanup() {
                break
            }
        } catch (e) {
            caught3 <- e.ToStr()
        }
        Assert.Equal("cleanup-error", caught3)
        """;

    private const string ResumeCode = """
        // T17：生成器函数体内的 for-in 跨 yield 恢复，枚举器与循环状态不丢失
        func src() {
            for i in [1, 2, 3, 4, 5] {
                yield i
            }
        }

        total <- 0
        count <- 0
        for v in src() {
            total <- total + v
            count <- count + 1
        }
        Assert.Equal(15, total)
        Assert.Equal(5, count)

        // 提前 break 后重新创建生成器仍可完整迭代
        first <- 0
        for v in src() {
            first <- v
            break
        }
        Assert.Equal(1, first)

        count2 <- 0
        for v in src() {
            count2 <- count2 + 1
        }
        Assert.Equal(5, count2)
        """;

    private const string AsyncCleanupCode = """
        // T15：异步生成器 async for 提前退出与正常耗尽都执行 finally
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

        async func consumeFull() -> int {
            total <- 0
            async for v in produce() {
                total <- total + v
            }
            return total
        }
        Assert.Equal(3, await consumeFull())
        Assert.Equal(2, cleanups.Count())
        """;

    private static void RunAllThreeModes(string code)
    {
        // 1. 解释器模式
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        // 2. IL 编译模式
        var ilInterp = new LangInterpreter();
        var ilAst = ilInterp.Build(code);
        Old8Lang.Compiler.Compiler.IlVerificationEnabled = false;
        try
        {
            var ilAction = Old8Lang.Compiler.Compiler.Compile(ilAst, "generator_disposal", ilInterp);
            ilAction();
        }
        finally
        {
            Old8Lang.Compiler.Compiler.IlVerificationEnabled = true;
        }

        // 3. 虚拟机模式
        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        var vm = new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile);
        vm.Execute();
    }

    [Fact]
    public void ForIn_GeneratorCleanup_RunsOnAllExitPaths_AcrossThreeModes()
    {
        RunAllThreeModes(CleanupMatrixCode);
    }

    [Fact]
    public void ForIn_GeneratorBodyForIn_ResumesAcrossYield_AcrossThreeModes()
    {
        RunAllThreeModes(ResumeCode);
    }

    [Fact]
    public void AsyncForIn_GeneratorCleanup_RunsOnEarlyExit_AcrossThreeModes()
    {
        RunAllThreeModes(AsyncCleanupCode);
    }
}
