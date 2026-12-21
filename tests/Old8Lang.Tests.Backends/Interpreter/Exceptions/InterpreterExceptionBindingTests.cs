using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Interpreter.Exceptions;

/// <summary>
/// 解释器的 catch 绑定语义：「保留被抛出的值」。
/// <c>throw expr</c> 让 catch 拿到 <c>expr</c> 本身（null/字符串/列表/字典保持原类型与可索引性）；
/// 运行时语言错误绑定错误值，暴露裸消息 <c>.Message</c>、<c>.ErrorCode</c> 与具体 <c>typeof</c>；
/// 裸 <c>catch</c> 把同一个值绑定到隐式名 <c>exception</c>。
/// </summary>
public class InterpreterExceptionBindingTests
{
    private static LangValueType RunAndGet(string code, string variableName)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        var result = interpreter.Manager.GetValue(new LangId(variableName));
        Assert.NotNull(result);
        return result;
    }

    private static string RunAndGetString(string code, string variableName)
    {
        var result = RunAndGet(code, variableName);
        var stringResult = Assert.IsType<StringLangValue>(result);
        return stringResult.Value;
    }

    [Fact]
    public void Throw_Null_BindsNullValue()
    {
        var code = @"
            try {
                throw null
            } catch (e) {
                result <- ""Exception is null: "" + (e == null).ToStr()
            }
        ";

        Assert.Equal("Exception is null: true", RunAndGetString(code, "result"));
    }

    [Fact]
    public void CatchWithoutParameter_BindsLegacyExceptionName()
    {
        var code = @"
            try {
                throw ""legacy""
            } catch {
                result <- ""caught: "" + exception.ToStr()
            }
        ";

        Assert.Equal("caught: legacy", RunAndGetString(code, "result"));
    }

    [Fact]
    public void Throw_List_StaysIndexable()
    {
        var code = @"
            try {
                throw [1, 2, 3]
            } catch (e) {
                result <- e.ToStr() + ""|"" + e[1].ToStr()
            }
        ";

        Assert.Equal("[1, 2, 3]|2", RunAndGetString(code, "result"));
    }

    [Fact]
    public void Throw_Dictionary_StaysIndexable()
    {
        var code = @"
            try {
                throw {""a"": 1}
            } catch (e) {
                result <- e.ToStr() + ""|"" + e[""a""].ToStr()
            }
        ";

        Assert.Equal("{\"a\": 1}|1", RunAndGetString(code, "result"));
    }

    [Fact]
    public void Throw_String_StaysString_AndMessageIsAttributeError()
    {
        var code = @"
            try {
                throw ""boom""
            } catch (e) {
                try {
                    msg <- e.Message
                    message_error <- ""no error""
                } catch (inner) {
                    message_error <- ""ATTRIBUTE_ERROR:"" + inner.ErrorCode
                }
                result <- e.ToStr() + ""|"" + message_error + ""|"" + typeof(e)
            }
        ";

        Assert.Equal("boom|ATTRIBUTE_ERROR:ATTRIBUTE_ERROR|String", RunAndGetString(code, "result"));
    }

    [Fact]
    public void RuntimeError_MessageIsBare_ErrorCodeAndTypeOfAreSpecific()
    {
        var code = @"
            try {
                x <- 1 / 0
            } catch (e) {
                result <- e.Message + ""|"" + e.ErrorCode + ""|"" + e.ToStr() + ""|"" + typeof(e)
            }
        ";

        Assert.Equal("除零错误|ZERO_DIVISION_ERROR|除零错误|ZeroDivisionError",
            RunAndGetString(code, "result"));
    }

    [Fact]
    public void UnnamedCatch_BindsRuntimeErrorValue()
    {
        var code = @"
            try {
                x <- 1 / 0
            } catch {
                result <- exception.Message + ""|"" + typeof(exception)
            }
        ";

        Assert.Equal("除零错误|ZeroDivisionError", RunAndGetString(code, "result"));
    }

    [Fact]
    public void Rethrow_ThrownValue_KeepsOuterInnerChain()
    {
        var code = @"
            try {
                try {
                    throw ""inner""
                } catch (e) {
                    throw ""outer:"" + e
                }
            } catch (e) {
                result <- e
            }
        ";

        Assert.Equal("outer:inner", RunAndGetString(code, "result"));
    }

    [Fact]
    public void Rethrow_RuntimeError_KeepsErrorType()
    {
        var code = @"
            try {
                try {
                    x <- 1 / 0
                } catch (e) {
                    throw e
                }
            } catch (e2) {
                result <- e2.ErrorCode + ""|"" + typeof(e2)
            }
        ";

        Assert.Equal("ZERO_DIVISION_ERROR|ZeroDivisionError", RunAndGetString(code, "result"));
    }

    [Fact]
    public void ErrorPropagation_AssignmentError_PropagatesFromAssignment()
    {
        var code = @"
            func assign_value(value) -> string {
                try {
                    items <- [1, 2, 3]
                    // 越界赋值应抛出可捕获的赋值错误
                    if value == ""invalid"" {
                        items[99] <- value
                    } else {
                        items[0] <- 42
                    }
                    return ""Assignment successful: "" + items[0].ToStr()
                } catch (e) {
                    return ""Assignment failed: "" + e
                }
            }

            result1 <- assign_value(42)
            result2 <- assign_value(""invalid"")
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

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

        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        var result = interpreter.Manager.GetValue(new LangId("final_result"));
        Assert.NotNull(result);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("Outer caught", ((StringLangValue)result).Value);
    }
}
