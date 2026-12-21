using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.VirtualMachine.Integration;

/// <summary>
/// 批 20 的数值边界回归：
/// 1. 超出 int32 的整数字面量（如 9223372036854775807）不再是「VM 摊成整数、解释器/IL 用科学计数法」的三模式不一致；
/// 2. VM 的 <c>-2147483648 - 1</c> 与解释器一致（下溢升级为 64 位整数），不再 32 位回绕成 2147483647。
/// </summary>
/// <remarks>
/// 数值契约（与 MODE_SUPPORT 已知限制一致）：
/// <list type="bullet">
/// <item>语言没有 Int64 运行时值：超出 int32 的整数字面量按 double 承载（见 <c>LiteralSyntax.TryParseInteger</c>），
/// 因此 9223372036854775807 三模式都按 double 的最短往返格式显示为 9.223372036854776E+18；</item>
/// <item>整数算术溢出/下溢：解释器提升为 double、VM 保留 Int64（值相同、<c>TypeOf</c> 不同），
/// IL 保持 32 位 unchecked 回绕（既定差异，仅 IL 的数值输出不同）；</item>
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
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        return CaptureOutput(() => ast.Run(interpreter.Manager));
    }

    private static string RunIl(string code)
    {
        var interpreter = new LangInterpreter();
        var action = Old8Lang.Compiler.Compiler.Compile(
            interpreter.Build(code), "batch20_numeric", interpreter);
        return CaptureOutput(action);
    }

    private static string RunVm(string code)
    {
        var interpreter = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(interpreter.Build(code), "batch20_numeric");
        return CaptureOutput(() => new VM(bytecode).Execute());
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
    public void Int32AddOverflow_ValuesMatchBetweenInterpreterAndVm_VmKeepsInt64()
    {
        const string code = """
            a <- 2147483647
            PrintLine(a + 1)
            PrintLine(a + 2147483646)
            """;

        // 解释器提升为 double、VM 保留 Int64，数值一致；IL 是既定的 32 位回绕。
        var interpreterOutput = RunInterpreter(code);
        Assert.Equal("2147483648\n4294967293", interpreterOutput);
        Assert.Equal(interpreterOutput, RunVm(code));
        Assert.Equal("-2147483648\n-3", RunIl(code));

        const string vmCode = """
            a <- 2147483647
            b <- a + 1
            PrintLine(b)
            PrintLine(TypeOf(b))
            """;
        Assert.Equal("2147483648\nInt64", RunVm(vmCode));
        Assert.Equal("2147483648\nDouble", RunInterpreter(vmCode));
    }

    [Fact]
    public void Int32SubUnderflow_VmPromotesInsteadOfWrapping()
    {
        const string code = """
            m <- -2147483648
            PrintLine(m - 1)
            PrintLine(m - 2147483647)
            """;

        // 解释器与 VM 数值一致（解释器 Double / VM Int64），IL 是既定的 32 位回绕。
        var interpreterOutput = RunInterpreter(code);
        Assert.Equal("-2147483649\n-4294967295", interpreterOutput);
        Assert.Equal(interpreterOutput, RunVm(code));
        Assert.Equal("2147483647\n1", RunIl(code));

        const string vmTypeCode = """
            m <- -2147483648
            n <- m - 1
            PrintLine(n)
            PrintLine(TypeOf(n))
            """;
        Assert.Equal("-2147483649\nInt64", RunVm(vmTypeCode));
        Assert.Equal("-2147483649\nDouble", RunInterpreter(vmTypeCode));
    }

    [Fact]
    public void ComputedOverflowResults_PrintWithoutScientificNotation()
    {
        // 提升后的数值在 int64 范围（< 1e15）内应继续按普通十进制显示。
        const string code = """
            PrintLine(2147483647 * 2)
            PrintLine(1073741824 * 2)
            PrintLine(-1073741824 - 1073741825)
            """;

        var interpreterOutput = RunInterpreter(code);
        Assert.Equal("4294967294\n2147483648\n-2147483649", interpreterOutput);
        Assert.Equal(interpreterOutput, RunVm(code));
        // IL 的乘法已按语言语义提升，两处 int 乘积超出 int 范围后不再按 32 位回绕；
        // 减法仍由 CLR 按 unchecked 32 位回绕（-1073741824 - 1073741825 -> 2147483647），
        // 与另外两端的提升结果不同，属于未修复的减法缺口。
        Assert.Equal("4294967294\n2147483648\n2147483647", RunIl(code));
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
    public void PromotedOverflowResult_ComparesLikeInterpreter_InVm()
    {
        // IL 的 x 已回绕成 -2147483648，比较结果属于既定的 32 位映射差异，不参与本断言。
        const string code = """
            x <- 2147483647 + 1
            PrintLine(x == 2147483648)
            PrintLine(x > 2147483647)
            PrintLine(x.ToStr())
            """;

        var interpreterOutput = RunInterpreter(code);
        Assert.Equal("true\ntrue\n2147483648", interpreterOutput);
        Assert.Equal(interpreterOutput, RunVm(code));
        Assert.Equal("false\nfalse\n-2147483648", RunIl(code));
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
