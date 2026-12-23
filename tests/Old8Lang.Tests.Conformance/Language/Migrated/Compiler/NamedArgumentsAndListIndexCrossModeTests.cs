using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 命名实参/默认值/params 与列表字符串下标赋值的跨模式契约。
/// </summary>
public class NamedArgumentsAndListIndexCrossModeTests
{
    private static string RunAllThreeModes(string code)
    {
        return MigratedConformanceBridge.VerifyAllModesAgree(code);
    }

    [Fact]
    public void NamedArguments_DefaultsAndParams_ProduceIdenticalOutputInAllModes()
    {
        var output = RunAllThreeModes("""
            func h(a <- 7, b <- 8):int { return a * 100 + b }
            func g(params xs: array<int>):int { return Len(xs) }
            func m(a <- 1, b <- 2, c <- 3):int { return a * 100 + b * 10 + c }
            PrintLine("h_b=" + h(b: 3).ToStr())
            PrintLine("h_1=" + h(1).ToStr())
            PrintLine("h_0=" + h().ToStr())
            PrintLine("g_0=" + g().ToStr())
            PrintLine("g_3=" + g(1, 2, 3).ToStr())
            PrintLine("m_c=" + m(c: 9).ToStr())
            PrintLine("m_ac=" + m(a: 4, c: 6).ToStr())
            """);
        Assert.Equal("h_b=703\nh_1=108\nh_0=708\ng_0=0\ng_3=3\nm_c=129\nm_ac=426\n", output);
    }

    [Fact]
    public void EmptyListStringKeyAssignment_IsCatchableTypeErrorWithIdenticalMessage()
    {
        var output = RunAllThreeModes("""
            x <- {}
            try {
                x["k"] <- 1
                PrintLine("no-error")
            } catch e {
                PrintLine("caught")
                PrintLine(e)
            }
            PrintLine("done")
            """);
        Assert.Equal("caught\n类型不匹配: 期望 IntValue，但得到 StringLangValue\ndone\n", output);
    }

    [Fact]
    public void DuplicateNamedArgument_RuntimeModesReportSameMessage()
    {
        const string code = """
            func f(a <- 1, b <- 2):int { return a + b }
            f(a: 1, a: 2, b: 3)
            """;

        var interpreterError = MigratedConformanceBridge.AssertThrowsUnwrapped<ArgumentError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code));

        var vmError = MigratedConformanceBridge.AssertThrowsUnwrapped<ArgumentError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code));

        // 错误消息带有时间戳与请求 ID，只比较语义部分。
        Assert.Contains("命名参数 'a' 重复指定", interpreterError.Message);
        Assert.Contains("命名参数 'a' 重复指定", vmError.Message);
    }
}
