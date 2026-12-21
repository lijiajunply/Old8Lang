using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 批次 22：带类型标注目标的解构必须按语言赋值规则校验类型。锁定以下跨模式契约：
/// <list type="bullet">
/// <item>定长数组/元组/剩余/嵌套元组解构写入前校验目标注解，不匹配时三模式同为
/// <c>TYPE_ERROR</c>，可被 try/catch 捕获，不冒出宿主异常；</item>
/// <item>校验先于任何写入，失败时所有目标保留原值；</item>
/// <item>匹配的成功路径不受新增校验影响。</item>
/// </list>
/// </summary>
public class TypedDestructuringTypeCheckCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "typed_destructuring", interpreter)();
        });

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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "typed_destructuring", interpreter)());
    }

    private static Old8Exception RunVmError(string code)
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        return Assert.ThrowsAny<Old8Exception>(() => new VM(bytecode).Execute());
    }

    private static void AssertAllModesTypeError(string code, string variableName)
    {
        foreach (var error in new[] { RunInterpreterError(code), RunIlError(code), RunVmError(code) })
        {
            Assert.Equal("TYPE_ERROR", error.ErrorCode);
            // 消息措辞允许各后端不同，但必须点名目标变量与实际类型，且不泄漏宿主类型名。
            Assert.Contains(variableName, error.OriginalMessage);
            Assert.Contains("string", error.OriginalMessage);
            Assert.DoesNotContain("StringLangValue", error.OriginalMessage);
            Assert.DoesNotContain("InvalidCastException", error.OriginalMessage);
            Assert.DoesNotContain("InvalidOperationException", error.OriginalMessage);
        }
    }

    [Fact]
    public void FixedArrayDestructuring_TypedTargetMismatch_IsCatchableTypeError()
    {
        // 未通过校验前不得写入任何目标：a/b 保留原值。
        AssertAllModesOutput("1|0|0", """
            a:int <- 0
            b:int <- 0
            caught <- 0
            try { [a, b] <- ["x", "y"] } catch (e) { caught <- 1 }
            PrintLine(caught.ToStr() + "|" + a.ToStr() + "|" + b.ToStr())
            """);
    }

    [Fact]
    public void FixedArrayDestructuring_TypedTargetMismatch_AllModesThrowTypeError()
    {
        AssertAllModesTypeError("""
            a:int <- 0
            [a, b] <- ["x", "y"]
            """, "a");
    }

    [Fact]
    public void TupleDestructuring_TypedTargetMismatch_AllModesThrowTypeError()
    {
        // 修复前 IL 在编译期直接抛宿主 InvalidOperationException。
        AssertAllModesTypeError("""
            a:int <- 0
            (a, b) <- ("x", "y")
            """, "a");
    }

    [Fact]
    public void TupleDestructuring_TypedTargetMismatch_LeavesTargetsUnchanged()
    {
        AssertAllModesOutput("1|0|0", """
            a:int <- 0
            b:int <- 0
            caught <- 0
            try { (a, b) <- ("x", "y") } catch (e) { caught <- 1 }
            PrintLine(caught.ToStr() + "|" + a.ToStr() + "|" + b.ToStr())
            """);
    }

    [Fact]
    public void NestedTupleDestructuring_TypedTargetMismatch_AllModesThrowTypeError()
    {
        // 修复前 IL 在内层目标把 object 拆箱进 int 槽位，抛宿主 InvalidCastException。
        AssertAllModesTypeError("""
            a:int <- 0
            (a, (b, c)) <- ("x", (2, 3))
            """, "a");
    }

    [Fact]
    public void NestedTupleDestructuring_TypedTargetMismatch_LeavesEveryTargetUnchanged()
    {
        AssertAllModesOutput("1|0|0|0", """
            a:int <- 0
            b:int <- 0
            c:int <- 0
            caught <- 0
            try { (a, (b, c)) <- ("x", (2, 3)) } catch (e) { caught <- 1 }
            PrintLine(caught.ToStr() + "|" + a.ToStr() + "|" + b.ToStr() + "|" + c.ToStr())
            """);
    }

    [Fact]
    public void RestDestructuring_TypedTargetMismatch_AllModesThrowTypeError()
    {
        AssertAllModesTypeError("""
            a:int <- 0
            [a, ..rest] <- ["x", "y"]
            """, "a");
    }

    [Fact]
    public void RestDestructuring_TypedTargetMismatch_LeavesTargetsUnchanged()
    {
        AssertAllModesOutput("1|0|[]", """
            a:int <- 0
            rest <- []
            caught <- 0
            try { [a, ..rest] <- ["x", "y"] } catch (e) { caught <- 1 }
            PrintLine(caught.ToStr() + "|" + a.ToStr() + "|" + rest.ToStr())
            """);
    }

    [Fact]
    public void TypedDestructuring_MatchingValues_StillUnpacksInAllModes()
    {
        AssertAllModesOutput("1|2|3|4", """
            a:int <- 0
            b:double <- 0.0
            [a] <- [1]
            (b, c) <- (2.0, 3)
            rest <- []
            [d, ..rest] <- [4, 5]
            PrintLine(a.ToStr() + "|" + b.ToStr() + "|" + c.ToStr() + "|" + d.ToStr())
            """);
    }
}
