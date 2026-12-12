using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Interpreter.Exceptions;

/// <summary>
/// 解释器特有的异常绑定语义：throw null、裸 catch 的隐式 exception 绑定、
/// typeof 错误类型名与分支作用域变量存在性；这些行为与 IL/VM 不一致，不能进跨模式契约。
/// </summary>
public class InterpreterExceptionBindingTests
{
    [Fact]
    public void Throw_WithNullException_ThrowsNullValue()
    {
        // Arrange
        var code = @"
            try {
                throw null
            } catch {
                result <- ""Exception is null: "" + (exception == null).ToStr()
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);

        // 字符串拼接应该产生 StringLangValue
        if (result is ErrorLangValue errorValue)
        {
            Assert.Equal("Exception is null: false", errorValue.FriendlyMessage);
        }
        else
        {
            var stringResult = result as StringLangValue;
            Assert.NotNull(stringResult);
            Assert.Equal("Exception is null: false", stringResult.Value);
        }
    }

    [Fact]
    public void CatchWithoutParameter_BindsLegacyExceptionName()
    {
        // Arrange
        var code = @"
            try {
                throw ""legacy""
            } catch {
                result <- ""caught: "" + exception.ToStr()
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("caught: legacy", ((StringLangValue)result).Value);
    }

    [Fact]
    public void ErrorPropagation_AssignmentError_PropagatesFromAssignment()
    {
        // Arrange
        var code = @"
            func assign_value(value) -> string {
                try {
                    // 尝试类型不匹配的赋值
                    if value == ""invalid"" {
                        int_var <- ""string_value""  // 这应该导致类型错误
                    } else {
                        int_var <- 42
                    }
                    return ""Assignment successful: "" + int_var.ToStr()
                } catch (e) {
                    return ""Assignment failed: "" + e
                }
            }

            result1 <- assign_value(42)
            result2 <- assign_value(""invalid"")
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result1 = interpreter.Manager.GetValue(new LangId("result1"));
        var result2 = interpreter.Manager.GetValue(new LangId("result2"));

        Assert.NotNull(result1);
        Assert.NotNull(result2);
        Assert.IsType<StringLangValue>(result1);
        Assert.IsType<StringLangValue>(result2);

        Assert.Contains("successful", Assert.IsAssignableFrom<StringLangValue>(result1).Value);
        Assert.Contains("failed", Assert.IsAssignableFrom<StringLangValue>(result2).Value);
    }

    [Fact]
    public void NestedException_BubbleUp_OuterCatchesInner()
    {
        // Arrange
        var code = @"            outer_result <- """"

            try {
                try {
                    // 内层不处理异常，让它冒泡
                    result <- 1 / 0
                } catch (e1) {
                    // 检查异常类型，如果不是我们想要的类型就重新抛出
                    if typeof(e1) != ""ZeroDivisionError"" {
                        outer_result <- ""Should not reach here""
                    } else {
                        throw e1; // 重新抛出除零错误
                    }
                }
            } catch (e2) {
                outer_result <- ""Outer caught""
            }

            final_result <- outer_result
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("final_result"));
        Assert.NotNull(result);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("Outer caught", ((StringLangValue)result).Value);
    }
}
