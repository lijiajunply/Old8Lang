using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Expressions;

/// <summary>
/// 无类型标注的整数乘法溢出语义的三模式回归。
/// </summary>
/// <remarks>
/// 解释器与虚拟机在 <c>int × int</c> 乘积超出 int 范围时提升为更宽的数值（解释器为 double，
/// 虚拟机为 Int64），IL 之前发裸 <c>mul</c> 让 CLR 按 32 位 unchecked 回绕，
/// 与另外两端输出不一致。修复后 IL 走 <c>IlDynamicArithmetic.Multiply</c>，
/// 乘积仍按语言语义提升；未溢出的乘积保持 int。
/// </remarks>
[Collection("Console output isolation")]
public class IntegerMultiplicationOverflowCrossModeTests
{
    /// <summary>
    /// 依次在解释器、IL、虚拟机中执行同一段代码，捕获各自的输出并断言逐字一致。
    /// </summary>
    private static string RunAllThreeModes(string code)
    {
        var interpreterOutput = CaptureOutput(() =>
        {
            var interpreter = new LangInterpreter();
            interpreter.Build(code).Run(interpreter.Manager);
        });

        // 编译信息由编译器直接写到 TestOutput.Out，放在捕获区间之外，只比较执行阶段的输出。
        var ilInterpreter = new LangInterpreter();
        var ilEntry = Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter);
        var ilOutput = CaptureOutput(ilEntry);

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        var vmOutput = CaptureOutput(() => new VM(bytecode).Execute());

        Assert.Equal(interpreterOutput, ilOutput);
        Assert.Equal(interpreterOutput, vmOutput);
        return interpreterOutput;
    }

    private static string CaptureOutput(Action action)
    {
        var previous = TestOutput.Out;
        using var output = new StringWriter();
        try
        {
            TestOutput.SetOut(output);
            action();
        }
        finally
        {
            TestOutput.SetOut(previous);
        }

        return output.ToString().ReplaceLineEndings("\n");
    }

    [Fact]
    public void IntLiteralProduct_OverflowingInt32_PromotesToWiderNumberAcrossAllModes()
    {
        const string code = """
            PrintLine(65536 * 65536)
            PrintLine(2147483647 * 2)
            PrintLine(2147483647 * 3)
            PrintLine(-2147483647 * 3)
            """;

        var output = RunAllThreeModes(code);

        Assert.Equal("4294967296\n4294967294\n6442450941\n-6442450941\n", output);
    }

    [Fact]
    public void UntypedVariableProduct_KeepsIntUntilBoundaryThenPromotes()
    {
        const string code = """
            a <- 46340
            fits <- a * a
            PrintLine(fits)
            PrintLine((fits is int).ToStr())

            b <- 46341
            overflowed <- b * b
            PrintLine(overflowed)
            PrintLine((overflowed is int).ToStr())
            PrintLine(overflowed + 1)
            PrintLine(overflowed * 2)
            """;

        // 46340 * 46340 = 2147395600 仍可放进 int（不回绕、不提升）；
        // 46341 * 46341 = 2147488281 超出 int.MaxValue，必须提升而不是回绕成负数。
        var output = RunAllThreeModes(code);

        Assert.Equal("2147395600\ntrue\n2147488281\nfalse\n2147488282\n4294976562\n", output);
    }

    [Fact]
    public void MixedDoubleAndOverflowingIntProduct_MatchesBenchmarkShape()
    {
        const string code = """
            accA <- 62252
            accB <- 62252
            accC <- 499000
            PrintLine(accA * 1000000000000 + accB * 1000000 + accC)
            """;

        // 对应 benchmarks 中 accA * 1000000000000 + accB * 1000000 + accC 的合并结果：
        // 修复前 -il 输出 62252002122956856（accB * 1000000 在 32 位内回绕），
        // -f/-vm 输出 62252062252499000。
        var output = RunAllThreeModes(code);

        Assert.Equal("62252062252499000\n", output);
    }

    [Fact]
    public void TypedCallAndIndex_ConsumePromotedProductWithoutIlStackMismatch()
    {
        const string code = """
            func twice(x:int) -> int {
                return x * 2
            }

            func combine(x:int, y:int) -> int {
                return x * y + 1
            }

            PrintLine(twice(21))
            PrintLine(combine(7, 6))

            values <- [1, 2, 3, 4]
            i <- 1
            PrintLine(values[(i + 1) * 1])
            """;

        var output = RunAllThreeModes(code);

        Assert.Equal("42\n43\n3\n", output);
    }

    [Fact]
    public void PromotedProductArgument_IsConvertedToTypedParameterAcrossAllModes()
    {
        // int×int 的静态类型提升为 object 后，传给 int 形参（构造函数 / 普通函数）必须拆箱，
        // 否则 IL 会发出栈类型不匹配的调用（Common Language Runtime detected an invalid program）。
        const string code = """
            class Box {
                public v:int <- 0
                func init(v:int) -> void { this.v <- v }
                func _mul(other:Box) -> Box { return Box(this.v * other.v) }
            }

            func twice(x:int) -> int { return x * 2 }

            a <- Box(10)
            b <- Box(3)
            PrintLine((a * b).v)
            PrintLine(twice(a.v * 2))
            """;

        var output = RunAllThreeModes(code);

        Assert.Equal("30\n40\n", output);
    }
}
