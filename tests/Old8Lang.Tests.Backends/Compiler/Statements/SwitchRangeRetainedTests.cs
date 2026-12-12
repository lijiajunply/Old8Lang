using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler.Statements;

/// <summary>
/// switch case 范围字面量：-f/-il 与 -vm 均命中 1（VM 侧回归见 VMCollectionAndPatternRegressionTests）。
/// </summary>
[Collection("Sequential")]
public class SwitchRangeRetainedTests
{
    [Fact]
    public void Switch_WithRangeLiteral_MatchesAnIncludedValue()
    {
        const string code = """
            value <- 2
            result <- 0
            switch value {
                case [1~3] { result <- 1 }
                default { result <- 2 }
            }
            Assert.Equal(1, result)
            """;
        var interpreter = new LangInterpreter();
        var action = Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "test", interpreter);
        action();
    }
}
