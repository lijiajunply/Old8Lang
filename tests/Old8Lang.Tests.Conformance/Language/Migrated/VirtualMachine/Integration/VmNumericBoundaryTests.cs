
namespace Old8Lang.Tests.Conformance.Language.Migrated.VirtualMachine.Integration;

/// <summary>
/// 批 20 的数值边界回归：
/// 1. 超出 int32 的整数字面量（如 9223372036854775807）不再是「VM 摊成整数、解释器/IL 用科学计数法」的三模式不一致；
/// 2. <c>int</c> 算术溢出/下溢在三模式与字节码往返均报 <c>OVERFLOW_ERROR</c>，不回绕也不提升。
/// </summary>
/// <remarks>
/// 数值契约（与 MODE_SUPPORT 已知限制一致）：
/// <list type="bullet">
/// <item>语言没有 Int64 运行时值：超出 int32 的整数字面量按 double 承载（见 <c>LiteralSyntax.TryParseInteger</c>），
/// 因此 9223372036854775807 三模式都按 double 的最短往返格式显示为 9.223372036854776E+18；</item>
/// <item>整数算术溢出/下溢：三模式均按 C4 抛 OVERFLOW_ERROR（不回绕也不提升）；</item>
/// <item>double 显示三模式统一为 InvariantCulture 最短往返格式：整数值不带小数点，
/// 超大/超小值用科学计数法（1E+20 / 1E-09），不再出现 VM 的 <c>F0</c> 专用格式。</item>
/// </list>
/// </remarks>
public class VmNumericBoundaryTests
{
    private static string Normalize(StringWriter writer) =>
        writer.ToString().Trim().Replace("\r\n", "\n");

    private static string CaptureOutput(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return Normalize(writer);
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunInterpreter(string code)
    {
        return MigratedConformanceBridge.Interpreter(code).Trim();
    }

    private static string RunIl(string code)
    {
        return MigratedConformanceBridge.Il(code).Trim();
    }

    private static string RunVm(string code)
    {
        return MigratedConformanceBridge.Vm(code).Trim();
    }

    private static void AssertAllModesOverflow(string code, int line)
    {
        foreach (var mode in (ExecutionMode[])[ExecutionMode.Interpreter, ExecutionMode.Il, ExecutionMode.Vm])
        {
            var error = Assert.Throws<Error.OverflowError>(() =>
                MigratedConformanceBridge.ThrowingRun(mode, code));
            Assert.Equal(line, error.Position.Line);
        }
    }

    private static void AssertThreeModesAgree(string code)
    {
        var interpreterOutput = RunInterpreter(code);
        Assert.Equal(interpreterOutput, RunIl(code));
        Assert.Equal(interpreterOutput, RunVm(code));
    }

    // ===== 1. int64 字面量显示 =====

    [Fact]
    public void Int64MaxLiteral_DisplaysIdenticallyInAllModes()
    {
        const string code = """
            big <- 9223372036854775807
            PrintLine(big)
            PrintLine(big.ToStr())
            PrintLine([big])
            PrintLine(TypeOf(big))
            """;

        AssertThreeModesAgree(code);
        Assert.Equal("9.223372036854776E+18\n9.223372036854776E+18\n[9.223372036854776E+18]\nDouble",
            RunInterpreter(code));
    }

    [Fact]
    public void LiteralsBeyondInt32_StayDouble_AndMatchAcrossModes()
    {
        // 2147483647 仍在 int 内；2147483648 / -2147483649 / 9223372036854775808 越界后按 double 承载。
        const string code = """
            a <- 2147483647
            b <- 2147483648
            c <- -2147483649
            d <- 9223372036854775808
            e <- -9223372036854775808
            PrintLine(a.ToStr() + "|" + TypeOf(a))
            PrintLine(b.ToStr() + "|" + TypeOf(b))
            PrintLine(c.ToStr() + "|" + TypeOf(c))
            PrintLine(d.ToStr() + "|" + TypeOf(d))
            PrintLine(e.ToStr() + "|" + TypeOf(e))
            """;

        AssertThreeModesAgree(code);
        Assert.Equal(
            "2147483647|Int\n2147483648|Double\n-2147483649|Double\n9.223372036854776E+18|Double\n-9.223372036854776E+18|Double",
            RunInterpreter(code));
    }

    // ===== 2. 整数算术上溢 / 下溢 =====

    [Fact]
    public void Int32AddOverflow_AllModesThrowOverflow()
    {
        const string code = """
            a <- 2147483647
            PrintLine(a + 1)
            PrintLine(a + 2147483646)
            """;
        AssertAllModesOverflow(code, line: 2);

        const string assignCode = """
            a <- 2147483647
            b <- a + 1
            PrintLine(b)
            PrintLine(TypeOf(b))
            """;
        AssertAllModesOverflow(assignCode, line: 2);
    }

    [Fact]
    public void Int32SubUnderflow_AllModesThrowOverflow()
    {
        const string code = """
            m <- -2147483648
            PrintLine(m - 1)
            PrintLine(m - 2147483647)
            """;
        AssertAllModesOverflow(code, line: 2);

        const string assignCode = """
            m <- -2147483648
            n <- m - 1
            PrintLine(n)
            PrintLine(TypeOf(n))
            """;
        AssertAllModesOverflow(assignCode, line: 2);
    }

    [Fact]
    public void ComputedOverflowResults_AllModesThrowOverflow()
    {
        const string code = """
            PrintLine(2147483647 * 2)
            PrintLine(1073741824 * 2)
            PrintLine(-1073741824 - 1073741825)
            """;
        AssertAllModesOverflow(code, line: 1);
        AssertAllModesOverflow("PrintLine(-1073741824 - 1073741825)", line: 1);
    }

    // ===== 3. 边界比较 =====

    [Fact]
    public void Int32BoundaryComparisons_MatchAcrossModes()
    {
        const string code = """
            PrintLine(2147483647 > 2147483646)
            PrintLine(-2147483648 < 2147483647)
            PrintLine(2147483647 == 2147483647)
            PrintLine(-2147483648 == -2147483648)
            PrintLine(2147483647 == 2147483648)
            """;

        AssertThreeModesAgree(code);
        Assert.Equal("true\ntrue\ntrue\ntrue\nfalse", RunInterpreter(code));
    }

    [Fact]
    public void OverflowResult_DoesNotProduceComparableBinding()
    {
        const string code = """
            x <- 2147483647 + 1
            PrintLine(x == 2147483648)
            PrintLine(x > 2147483647)
            PrintLine(x.ToStr())
            """;
        AssertAllModesOverflow(code, line: 1);
    }

    // ===== 4. double 显示口径统一 =====

    [Fact]
    public void DoubleDisplay_UsesShortestRoundTrip_LikeInterpreter()
    {
        const string code = """
            PrintLine(1.0)
            PrintLine(0.1 + 0.2)
            PrintLine(0.000000001)
            PrintLine(100000000000000000000.0)
            PrintLine(100000000000000.0)
            PrintLine([1.0, 0.000000001])
            """;

        AssertThreeModesAgree(code);
        Assert.Equal("1\n0.30000000000000004\n1E-09\n1E+20\n100000000000000\n[1, 1E-09]",
            RunInterpreter(code));
    }
}
