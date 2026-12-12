using Old8Lang.AST.Expression;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.Interpreter.Statements;

/// <summary>
/// try/catch 中的 break/continue 保留：IL 会丢失循环计数更新，属已知跨模式差异（changes/Todo.md）。
/// </summary>
[Collection("Sequential")]
public class JumpStatementRetainedTests
{
    [Fact]
    public void BreakContinue_WithErrorHandling_HandlesBreakInTryCatch()
    {
        // Arrange
        var code = @"
            count <- 0
            sum <- 0

            for i in [1~10] {
                try {
                    if i == 7 {
                        break
                    }

                    if i == 3 {
                        continue
                    }

                    sum <- sum + i
                    count <- count + 1

                } catch {
                    // Handle any exceptions
                }
            }

            result <- ""count: "" + count.ToStr() + "", sum: "" + sum.ToStr()
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("count: 5, sum: 18", ((StringLangValue)result).Value); // 1+2+4+5+6 = 18 (skip 3, break at 7)
    }
}
