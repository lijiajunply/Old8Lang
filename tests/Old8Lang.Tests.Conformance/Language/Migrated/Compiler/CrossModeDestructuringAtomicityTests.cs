using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 批次 20：集合解构失败必须原子（校验失败前不写任何目标）且 IL 中的错误可被语言
/// try/catch 捕获。锁定以下跨模式契约：
/// <list type="bullet">
/// <item>嵌套元组解构的嵌套分支在写回前预校验，失败时外层与内层目标都保留原值；</item>
/// <item>定长数组/元组/剩余解构元素不足时三模式同为 INVALID_OPERATION_ERROR 且消息一致；</item>
/// <item>新增校验不影响成功路径的解包结果。</item>
/// </list>
/// </summary>
public class CrossModeDestructuringAtomicityTests
{
    private static string Capture(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Trim().Replace("\r\n", "\n");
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "cross_destructuring", interpreter)();
        });

        // IL 编译成功时会先打印一行横幅，跨模式比较 stdout 时去掉它。
        const string compileBanner = "[编译信息] 编译成功";
        return output.StartsWith(compileBanner, StringComparison.Ordinal)
            ? output[compileBanner.Length..].TrimStart('\n')
            : output;
    }

    private static string RunVm(string code) => Capture(() =>
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    });

    private static void AssertAllModesOutput(string expected, string code)
    {
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    private static Old8Exception RunInterpreterError(string code)
    {
        var interpreter = new LangInterpreter();
        return Assert.ThrowsAny<Old8Exception>(() => interpreter.Build(code).Run(interpreter.Manager));
    }

    private static Old8Exception RunIlError(string code)
    {
        var interpreter = new LangInterpreter();
        return Assert.ThrowsAny<Old8Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "cross_destructuring", interpreter)());
    }

    private static Old8Exception RunVmError(string code)
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        return Assert.ThrowsAny<Old8Exception>(() => new VM(bytecode).Execute());
    }

    private static void AssertAllModesThrow(string code, string expectedErrorCode, string expectedMessage)
    {
        foreach (var error in new[] { RunInterpreterError(code), RunIlError(code), RunVmError(code) })
        {
            Assert.Equal(expectedErrorCode, error.ErrorCode);
            Assert.Equal(expectedMessage, error.OriginalMessage);
        }
    }

    [Fact]
    public void NestedTupleDestructuring_ShortNestedBranch_LeavesEveryTargetUnchanged()
    {
        // 嵌套分支 (b, c) 的元素不足：此前 IL/VM 会先把外层 a 写成 7，解释器保持原子。
        AssertAllModesOutput("1|1|2|3", """
            a <- 1
            b <- 2
            c <- 3
            caught <- 0
            if true {
                try { (a, (b, c)) <- (7, (8,)) } catch (e) { caught <- 1 }
            }
            PrintLine(caught.ToStr() + "|" + a.ToStr() + "|" + b.ToStr() + "|" + c.ToStr())
            """);
    }

    [Fact]
    public void NestedTupleDestructuring_NonIndexableNestedBranch_LeavesEveryTargetUnchanged()
    {
        // 嵌套位置拿到的是单元素列表而非元组/序列：类型校验也必须先于任何写入。
        AssertAllModesOutput("1|1|2|3", """
            a <- 1
            b <- 2
            c <- 3
            caught <- 0
            if true {
                try { (a, (b, c)) <- (7, [8]) } catch (e) { caught <- 1 }
            }
            PrintLine(caught.ToStr() + "|" + a.ToStr() + "|" + b.ToStr() + "|" + c.ToStr())
            """);
    }

    [Fact]
    public void DeepNestedTupleDestructuring_ShortLeaf_LeavesEveryTargetUnchanged()
    {
        // 两层嵌套的叶子失败：外层 a 与中层的 b 都不能被写入。
        AssertAllModesOutput("1|1|2|3|4", """
            a <- 1
            b <- 2
            c <- 3
            d <- 4
            caught <- 0
            if true {
                try { (a, (b, (c, d))) <- (5, (6, (7,))) } catch (e) { caught <- 1 }
            }
            PrintLine(caught.ToStr() + "|" + a.ToStr() + "|" + b.ToStr() + "|" + c.ToStr() + "|" + d.ToStr())
            """);
    }

    [Fact]
    public void NestedTupleDestructuring_SuccessPathStillUnpacks()
    {
        AssertAllModesOutput("5|6|7|8", """
            a <- 0
            b <- 0
            c <- 0
            d <- 0
            if true {
                (a, (b, (c, d))) <- (5, (6, (7, 8)))
            }
            PrintLine(a.ToStr() + "|" + b.ToStr() + "|" + c.ToStr() + "|" + d.ToStr())
            """);
    }

    [Fact]
    public void FixedArrayDestructuring_ShortSource_ErrorCodeAndMessageMatchAcrossModes()
    {
        AssertAllModesThrow("""
            a <- 1
            b <- 2
            c <- 3
            [a, b, c] <- [1, 2]
            """,
            "INVALID_OPERATION_ERROR",
            "数组解构赋值元素不足：需要 3 个，实际 2 个");
    }

    [Fact]
    public void FixedArrayDestructuring_ShortSource_LeavesEveryTargetUnchanged()
    {
        AssertAllModesOutput("1|1|2|3", """
            a <- 1
            b <- 2
            c <- 3
            caught <- 0
            try { [a, b, c] <- [1, 2] } catch (e) { caught <- 1 }
            PrintLine(caught.ToStr() + "|" + a.ToStr() + "|" + b.ToStr() + "|" + c.ToStr())
            """);
    }

    [Fact]
    public void RestDestructuring_ShortSource_ErrorCodeAndMessageMatchAcrossModes()
    {
        AssertAllModesThrow("""
            n <- 9
            a <- 1
            b <- 2
            t <- 0
            [n, a, b, ..t] <- [9]
            """,
            "INVALID_OPERATION_ERROR",
            "数组解构赋值元素不足：需要至少 3 个，实际 1 个");
    }

    [Fact]
    public void RestDestructuring_ShortSource_LeavesEveryTargetUnchanged()
    {
        AssertAllModesOutput("1|9|1|2|0", """
            n <- 9
            a <- 1
            b <- 2
            t <- 0
            caught <- 0
            try { [n, a, b, ..t] <- [9] } catch (e) { caught <- 1 }
            PrintLine(caught.ToStr() + "|" + n.ToStr() + "|" + a.ToStr() + "|" + b.ToStr() + "|" + t.ToStr())
            """);
    }

    [Fact]
    public void RestDestructuring_EmptyRest_SuccessPathStillUnpacks()
    {
        AssertAllModesOutput("1|2|[]|3|4|5|[]", """
            a <- 0
            b <- 0
            t <- 0
            c <- 0
            d <- 0
            rest <- 0
            [a, b, ..t] <- [1, 2]
            (c, d) <- (3, 4)
            [h, ..rest] <- [5]
            PrintLine(a.ToStr() + "|" + b.ToStr() + "|" + t.ToStr() + "|" + c.ToStr() + "|" + d.ToStr() + "|" + h.ToStr() + "|" + rest.ToStr())
            """);
    }

    [Fact]
    public void TupleDestructuring_ShortTuple_ErrorCodeAndMessageMatchAcrossModes()
    {
        AssertAllModesThrow("""
            a <- 1
            b <- 2
            c <- 3
            (a, b, c) <- (1, 2)
            """,
            "INVALID_OPERATION_ERROR",
            "元组解构赋值索引 2 超出范围");
    }
}
