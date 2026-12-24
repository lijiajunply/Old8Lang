
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Expressions;

/// <summary>
/// 无类型标注的整数乘法溢出语义的三模式回归。
/// </summary>
/// <remarks>
/// 解释器与虚拟机在 <c>int × int</c> 乘积超出 int 范围时提升为更宽的数值（解释器为 double，
/// 虚拟机为 Int64）；IL 按 2026-12-23 裁定抛 <c>OVERFLOW_ERROR</c>，既不回绕也不提升。
/// 未溢出的乘积三端都保持 int。
/// </remarks>
[Collection("Console output isolation")]
public class IntegerMultiplicationOverflowCrossModeTests
{
    /// <summary>
    /// 依次在解释器、IL、虚拟机中执行同一段代码，捕获各自的输出并断言逐字一致。
    /// </summary>
    private static string RunAllThreeModes(string code) =>
        MigratedConformanceBridge.VerifyAllModesAgree(code, "test");

    /// <summary>解释器与虚拟机提升后的输出一致；IL 在溢出处报错，之前的输出保留。</summary>
    private static void AssertPromotesExceptIlOverflow(string code, string promoted, string ilOutputBeforeError)
    {
        Assert.Equal(promoted, Normalize(MigratedConformanceBridge.Interpreter(code)));
        Assert.Equal(promoted, Normalize(MigratedConformanceBridge.Vm(code)));
        var (output, error) = MigratedConformanceBridge.RunOutcome(ExecutionMode.Il, code);
        Assert.IsType<Error.OverflowError>(error);
        Assert.Equal(ilOutputBeforeError, Normalize(output));
    }

    private static string Normalize(string output) => output.ReplaceLineEndings("\n");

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
    public void IntLiteralProduct_OverflowingInt32_PromotesExceptInIl()
    {
        const string code = """
            PrintLine(65536 * 65536)
            PrintLine(2147483647 * 2)
            PrintLine(2147483647 * 3)
            PrintLine(-2147483647 * 3)
            """;

        AssertPromotesExceptIlOverflow(code, "4294967296\n4294967294\n6442450941\n-6442450941\n", "");
    }

    [Fact]
    public void UntypedVariableProduct_KeepsIntUntilBoundary()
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

        // 46340 * 46340 = 2147395600 仍可放进 int；46341 * 46341 = 2147488281 超出 int.MaxValue。
        AssertPromotesExceptIlOverflow(code,
            "2147395600\ntrue\n2147488281\nfalse\n2147488282\n4294976562\n", "2147395600\ntrue\n");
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

        // accB * 1000000 是两个 int 相乘且超出范围：IL 报错，要得到结果须写成 double 字面量。
        AssertPromotesExceptIlOverflow(code, "62252062252499000\n", "");
        Assert.Equal("62252062252499000\n",
            RunAllThreeModes(code.Replace("accB * 1000000 ", "accB * 1000000.0 ", StringComparison.Ordinal)));
    }

    [Fact]
    public void TypedCallAndIndex_ConsumePromotedProductWithoutIlStackMismatch()
    {
        const string code = """
            func twice(x:int):int {
                return x * 2
            }

            func combine(x:int, y:int):int {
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
                func init(v:int) { this.v <- v }
                func _mul(other:Box):Box { return Box(this.v * other.v) }
            }

            func twice(x:int):int { return x * 2 }

            a <- Box(10)
            b <- Box(3)
            PrintLine((a * b).v)
            PrintLine(twice(a.v * 2))
            """;

        var output = RunAllThreeModes(code);

        Assert.Equal("30\n40\n", output);
    }
}
