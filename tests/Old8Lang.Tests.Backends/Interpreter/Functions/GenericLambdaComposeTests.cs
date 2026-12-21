using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Interpreter.Functions;

/// <summary>
/// 泛型函数返回参数化 lambda 的解释模式回归测试（T176）：
/// 返回的 lambda 参数注解里的类型参数必须在闭包创建时固化为实际类型。
/// </summary>
public class GenericLambdaComposeTests
{
    [Fact]
    public void GenericFunctionReturningParameterizedLambda_Callable()
    {
        // Arrange
        var code = """
            func add5(x:int) -> int { return x + 5 }
            func multiply2(x:int) -> int { return x * 2 }
            func compose<T,U,V>(f:function, g:function) -> function {
                return (x:T) -> f(g(x))
            }
            func wrap(s:string) -> string { return "[" + s + "]" }
            func bang(s:string) -> string { return s + "!" }

            intComposed <- compose<int,int,int>(multiply2, add5)
            stringComposed <- compose<string,string,string>(bang, wrap)
            intResult <- intComposed(10)
            stringResult <- stringComposed("ok")
            // 两处实例化互不串味：回到 int 实例仍按 int 校验
            intResultAgain <- intComposed(3)
            """;
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        Assert.Equal(30, ((IntLangValue)interpreter.Manager.GetValue(new LangId("intResult"))!).Value);
        Assert.Equal("[ok]!", ((StringLangValue)interpreter.Manager.GetValue(new LangId("stringResult"))!).Value);
        Assert.Equal(16, ((IntLangValue)interpreter.Manager.GetValue(new LangId("intResultAgain"))!).Value);
    }

    [Fact]
    public void NestedLambda_CapturesOuterGenericParameter()
    {
        // Arrange
        var code = """
            func makeAdder<T>(amount:T) -> function {
                return (x:T) -> {
                    inner <- (y:T) -> y
                    return x + inner(amount)
                }
            }
            adder <- makeAdder<int>(100)
            result <- adder(5)
            """;
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        Assert.Equal(105, ((IntLangValue)interpreter.Manager.GetValue(new LangId("result"))!).Value);
    }
}
