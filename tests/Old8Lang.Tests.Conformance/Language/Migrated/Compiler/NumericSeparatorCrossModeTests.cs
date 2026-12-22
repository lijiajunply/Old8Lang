using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// T32：数字分隔符在三种执行模式下的词法/字面量一致性。
/// </summary>
public class NumericSeparatorCrossModeTests
{
    private static string CaptureOutput(string code, string mode)
    {
        return MigratedConformanceBridge.RunModeByName(code, mode).Trim();
    }

    [Fact]
    public void NumericSeparators_EvaluateSameAsPlainLiterals_AllModes()
    {
        const string code = """
            PrintLine("int:" + 999_999_999.ToStr() + ":" + 999999999.ToStr())
            PrintLine("neg:" + (-1_000).ToStr())
            PrintLine("fraction:" + 1_000.5_0.ToStr())
            PrintLine("exponent:" + 1_0e1_0.ToStr())
            """;

        const string expected = """
            int:999999999:999999999
            neg:-1000
            fraction:1000.5
            exponent:100000000000
            """;
        foreach (var mode in new[] { "interpreter", "il", "vm" })
        {
            Assert.Equal(expected, CaptureOutput(code, mode));
        }
    }

    [Theory]
    [InlineData("x <- 123_")]
    [InlineData("x <- 123__4")]
    [InlineData("x <- 1_.5")]
    [InlineData("x <- 1._5")]
    [InlineData("x <- 1e_5")]
    [InlineData("x <- 1e+_5")]
    public void InvalidNumericSeparator_IsRejectedBySyntaxCheck_AllModes(string code)
    {
        foreach (var mode in new[] { "interpreter", "il", "vm" })
        {
            var error = Assert.ThrowsAny<Old8Exception>(() => CaptureOutput(code, mode));
            Assert.Equal("SYNTAX_ERROR", error.ErrorCode);
            Assert.Contains("数字分隔符", error.Message);
        }
    }
}
