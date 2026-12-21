using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Exceptions;

/// <summary>
/// IL 模式错误值表面：裸 catch 绑定隐含名 exception；1/0 暴露 .Message（裸文本）、
/// .ErrorCode 与 typeof(e)；被抛字符串访问 .Message 报 ATTRIBUTE_ERROR。
/// </summary>
public class IlErrorValueSurfaceTests
{
    private static void CompileAndRun(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    [Fact]
    public void BareCatch_BindsImplicitExceptionName()
    {
        CompileAndRun(@"
            try {
                x <- 1 / 0
            } catch {
                Assert.Equal(""除零错误"", exception.Message)
                Assert.Equal(""ZERO_DIVISION_ERROR"", exception.ErrorCode)
                Assert.Equal(""ZeroDivisionError"", """" + typeof(exception))
            }
            PrintLine(""done"")
        ");
    }

    [Fact]
    public void NamedCatch_DivisionByZero_ExposesLanguageErrorSurface()
    {
        CompileAndRun(@"
            try {
                x <- 1 / 0
            } catch (e) {
                Assert.Equal(""除零错误"", e.Message)
                Assert.Equal(""ZERO_DIVISION_ERROR"", e.ErrorCode)
                Assert.Equal(""ZeroDivisionError"", """" + typeof(e))
            }
            PrintLine(""done"")
        ");
    }

    [Fact]
    public void ThrownString_MessageAccess_RaisesAttributeError()
    {
        CompileAndRun(@"
            try {
                try {
                    throw ""boom""
                } catch (e) {
                    msg <- e.Message
                }
            } catch (e) {
                Assert.Equal(""ATTRIBUTE_ERROR"", e.ErrorCode)
                Assert.Equal(""类型 'String' 没有属性 'Message'"", e.Message)
            }
            PrintLine(""done"")
        ");
    }
}
