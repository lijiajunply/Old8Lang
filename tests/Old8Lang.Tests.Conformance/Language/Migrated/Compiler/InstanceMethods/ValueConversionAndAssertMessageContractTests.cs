
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.InstanceMethods;

/// <summary>
/// 值转换与断言消息的跨模式契约（Todo：IL 布尔 <c>.ToInt()</c> 返回垃圾值、断言消息引号格式不一）。
/// </summary>
/// <remarks>
/// IL 的 <c>.ToInt()</c> 原先按接收者静态类型直接返回 <c>IntLangValue</c>，调用方却按
/// <c>int</c> 读取，布尔接收者得到与 0/1 无关的值。现与 <c>.ToBool()/.ToDouble()</c>
/// 同口径：先包装语言值，helper 返回原生 <c>int</c>。
/// 断言失败消息统一按语言显示口径渲染（字符串带引号），三模式文案一致。
/// </remarks>
public class ValueConversionAndAssertMessageContractTests
{
    private const string ToIntCode = """
        s <- "hi"
        PrintLine((s == "hi").ToInt())
        PrintLine((s == "x").ToInt())
        PrintLine(true.ToInt())
        PrintLine(false.ToInt())
        PrintLine(2.9.ToInt())
        """;

    private const string ToIntExpected = "1\n0\n1\n0\n3\n";

    private const string AssertMessageCode = """
        try {
            Assert.Equal("x", "y")
        } catch (e) {
            PrintLine(e.Message)
        }

        """;

    private const string AssertMessageExpected = "断言失败: 期望值 '\"x\"' 但实际为 '\"y\"'";

    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private static string RunIl(string code)
    {
        return MigratedConformanceBridge.Il(code);
    }

    private static string RunVm(string code)
    {
        return MigratedConformanceBridge.Vm(code);
    }

    [Fact]
    public void BoolAndNumericToInt_AllModes()
    {
        Assert.Equal(ToIntExpected, MigratedConformanceBridge.Interpreter(ToIntCode));
        Assert.Equal(ToIntExpected, RunIl(ToIntCode));
        Assert.Equal(ToIntExpected, RunVm(ToIntCode));
    }

    [Fact]
    public void AssertFailureMessage_QuotesStringsInAllModes()
    {
        var interpreted = MigratedConformanceBridge.Interpreter(AssertMessageCode);
        Assert.Contains(AssertMessageExpected, interpreted);

        Assert.Contains(AssertMessageExpected, RunIl(AssertMessageCode));
        Assert.Contains(AssertMessageExpected, RunVm(AssertMessageCode));
    }
}
