using Old8Lang.Error;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Diagnostics;

/// <summary>
/// 语法错误的报告质量 - 消息、位置与修复建议
/// </summary>
[Collection("Sequential")]
public class SyntaxErrorReportingTests
{
    [Fact]
    public void SyntaxError_DetectedCorrectly()
    {
        // 使用明显的语法错误：缺少左括号
        var code = @"func test()
    a <- 123
    b <- 456
    c <- a + b
    return c
}
";

        var exception = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Contains("语法错误", exception.Message);
    }

    [Fact]
    public void ErrorPosition_Accurate()
    {
        // 使用明显的语法错误：缺少左括号
        var code = """
                   func test()
                       a <- 123
                       b <- 456
                       c <- a + b
                       return c
                   }

                   """;

        var exception = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));

        Assert.Equal(6, exception.Position.Line);
    }

    [Fact]
    public void ErrorSuggestion_Useful()
    {
        // 使用明显的语法错误：缺少左括号
        var code = @"func test()
    a <- 123
    b <- 456
    c <- a + b
    return c
}
";

        var exception = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));

        Assert.NotNull(exception.Suggestion);
        Assert.NotEmpty(exception.Suggestion);
    }
}
